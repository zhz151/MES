using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using MES.Core.Constants;
using MES.Core.Interfaces.Scheduling;
using MES.Services.Extensions;
using MES.Services.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.Batch;

/// <summary>
/// 生产记录服务实现
/// </summary>
public class ProductionRecordService : IProductionRecordService
{
    private readonly AppDbContext _context;
    private readonly ILogger<ProductionRecordService> _logger;
    private readonly IStandardWorkDayService _standardWorkDayService;
    private readonly IConfigParameterService _configService;
    private readonly IWorkOrderExecutionService _workOrderExecutionService;
    private readonly IFixedLengthWorkOrderService _fixedLengthWorkOrderService;
    private readonly ISectionNameDisplayService _sectionNameDisplay;
    private readonly IProcessDefinitionService _processDefService;
    private readonly IWorkOrderListSummaryRefreshService? _listSummaryService;
    private readonly IMemoryCache _cache;
    private readonly IOperatorNameValidator _operatorNameValidator;
    private readonly IAttachmentStorage _storage;
    private readonly IBatchPlanScheduleService? _batchPlanScheduleService;
    private readonly IOperationLogService? _operationLogService;

    /// <summary>
    /// 变形三工段：同一批次同一生产模式允许存在多条记录；
    /// 其它工段仍受唯一约束（同批次+同生产模式+同工段仅一条）。
    /// </summary>
    private static readonly HashSet<string> DeformationSections = ProductionRecordSectionRules.DeformationSections;


    /// <summary>投料预损系数配置类目（批次上下文；仅定尺族批次使用）</summary>
    private const string PreLossRatioCategory = "BatchPreLossRatio";

    private sealed record SectionOutsourceInfo(
        int Id,
        int ProductionBatchId,
        int ProcessGroupId,
        string SectionName,
        int SequenceNumber,
        string ProcessName,
        int EndProcessGroupId,
        string EndSectionName,
        string? OutsourceVendor,
        DateTime SendOutDate,
        int RecoveryCount,
        decimal RecoveryWeight,
        bool IsInternal,
        DateTime? MaxRecoveryDate,
        SectionOutsourceStatus Status);

    public ProductionRecordService(
        AppDbContext context,
        ILogger<ProductionRecordService> logger,
        IStandardWorkDayService standardWorkDayService,
        IConfigParameterService configService,
        IWorkOrderExecutionService workOrderExecutionService,
        IFixedLengthWorkOrderService fixedLengthWorkOrderService,
        ISectionNameDisplayService sectionNameDisplay,
        IProcessDefinitionService processDefService,
        IMemoryCache cache,
        IOperatorNameValidator operatorNameValidator,
        IAttachmentStorage storage,
        IWorkOrderListSummaryRefreshService? listSummaryService = null,
        IBatchPlanScheduleService? batchPlanScheduleService = null,
        IOperationLogService? operationLogService = null)
    {
        _context = context;
        _logger = logger;
        _standardWorkDayService = standardWorkDayService;
        _configService = configService;
        _workOrderExecutionService = workOrderExecutionService;
        _fixedLengthWorkOrderService = fixedLengthWorkOrderService;
        _sectionNameDisplay = sectionNameDisplay;
        _processDefService = processDefService;
        _cache = cache;
        _operatorNameValidator = operatorNameValidator;
        _storage = storage;
        _listSummaryService = listSummaryService;
        _batchPlanScheduleService = batchPlanScheduleService;
        _operationLogService = operationLogService;
    }

    /// <summary>写操作日志（失败不影响业务，仅记警告）</summary>
    private async Task LogOperationAsync(int entityId, string operationType, string? detail, string? entityNo)
    {
        if (_operationLogService == null) return;
        try
        {
            await _operationLogService.AddLogAsync("ProductionRecord", entityId, operationType, detail, entityNo);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "写操作日志失败（ProductionRecord, {OperationType}, {EntityId}）", operationType, entityId);
        }
    }

    /// <summary>
    /// 定尺长度校验纯函数（预取集合版，供批量创建复用避免循环内 N+1 查询）。
    /// <para>
    /// 2026-12-07：口径改为「只认工单」——定尺长度必须属于该批次工单的定尺长度集合，
    /// 订单定尺长度不再作为放行依据（原 B/C 档 + 强制提交已移除）。
    /// 工单无定尺明细 → 硬阻断；「非工单」批次无可比对源 → 不阻断。
    /// </para>
    /// <para>
    /// 预成切不参与长度校验（预成切只是断切分段，不是正式成品长度）。
    /// </para>
    /// </summary>
    private static string? ValidateFinishedCutLength(
        string workOrderNo, decimal? finishedCutLength, bool isPreCut,
        HashSet<decimal> workOrderLengths)
    {
        if (finishedCutLength == null || finishedCutLength <= 0) return null;
        // 预成切：不做定尺长度归属校验
        if (isPreCut) return null;

        // 无真实工单（空 / 「非工单」）→ 无可比对源，不阻断
        if (string.IsNullOrWhiteSpace(workOrderNo)
            || string.Equals(workOrderNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.OrdinalIgnoreCase))
            return null;

        var lengthText = finishedCutLength.Value.ToString("G29");

        // 工单无定尺明细 → 硬阻断
        if (workOrderLengths.Count == 0)
            return $"工单({workOrderNo})无定尺长度明细，不允许提交定尺长度({lengthText}mm)";

        // 必须属于该工单的定尺长度
        if (!workOrderLengths.Contains(finishedCutLength.Value))
            return $"成品切割长度({lengthText}mm)不符合工单({workOrderNo})的定尺长度";

        return null;
    }

    /// <summary>
    /// 预成切一致性校验：预成切本质是"成品切割"行为，必须是「定尺」工段，且必须填写成品长度。
    /// 返回 null 表示通过，否则返回错误信息（不含行号前缀，由调用方补充）。
    /// </summary>
    private static string? ValidatePreCut(bool isPreCut, string? sectionName, decimal? finishedCutLength)
    {
        if (!isPreCut) return null;
        if (sectionName != SectionKeys.CutToLength)
            return "预成切必须是「定尺」工段";
        if (finishedCutLength == null || finishedCutLength <= 0)
            return "预成切必须填写成品长度";
        return null;
    }

    /// <summary>
    /// 定尺切割明细校验与归一（逐长度行：预成切一致性 + 定尺长度归属工单 + 行内长度唯一）。
    /// 非「定尺」工段传明细直接拒绝；空集合 = 非定尺记录。
    /// 2026-12-07：定尺长度只认工单集合（见 <see cref="ValidateFinishedCutLength"/>）。
    /// 2026-11-06：口径说明（非行为变更）——硬阻断只在本次提交「带了明细」时成立（见下方空集合早退）。
    /// 所以允许先建父记录、再到列表页子表弹窗补录明细，该场景不在此处拦截。
    /// </summary>
    private static List<ProductionRecordCutLine> ValidateAndNormalizeCutLines(
        string sectionName, List<SaveProductionRecordCutLineRequest>? lines,
        string workOrderNo, HashSet<decimal> workOrderLengths)
    {
        var result = new List<ProductionRecordCutLine>();
        // 未带明细 = 不校验（定尺父记录允许明细为空，明细由列表页子表弹窗后续补录）
        if (lines == null || lines.Count == 0) return result;
        if (sectionName != SectionKeys.CutToLength)
            throw new BusinessException("仅「定尺」工段可填写定尺切割明细");

        var seenLengths = new HashSet<decimal>();
        var rowNo = 0;
        foreach (var line in lines)
        {
            rowNo++;
            if (line.FinishedCutLength <= 0)
                throw new BusinessException($"第{rowNo}行：成品切割长度必须大于 0");
            if (!seenLengths.Add(line.FinishedCutLength))
                throw new BusinessException($"第{rowNo}行：成品切割长度({line.FinishedCutLength.ToString("G29")}mm)重复");
            // 父记录支数 = 各行切后支数求和，留空会被 ?? 0 静默清零 → 有明细行时每行必填且 > 0
            if (line.PostCutQuantity is null or <= 0)
                throw new BusinessException($"第{rowNo}行：切后支数必须大于 0");

            var isPreCut = line.IsPreCut == true;
            var preCutError = ValidatePreCut(isPreCut, sectionName, line.FinishedCutLength);
            if (preCutError != null)
                throw new BusinessException($"第{rowNo}行：{preCutError}");
            var lengthError = ValidateFinishedCutLength(
                workOrderNo, line.FinishedCutLength, isPreCut, workOrderLengths);
            if (lengthError != null)
                throw new BusinessException($"第{rowNo}行：{lengthError}");

            result.Add(new ProductionRecordCutLine
            {
                FinishedCutLength = line.FinishedCutLength,
                PostCutQuantity = line.PostCutQuantity,
                IsPreCut = isPreCut,
                SortOrder = line.SortOrder > 0 ? line.SortOrder : rowNo,
                Remark = line.Remark
            });
        }
        return result;
    }

    /// <summary>把定尺明细挂到父记录，并写入生产模式/制造规格/生产批号快照。</summary>
    private static void AddCutLines(
        ProductionRecord entity, List<ProductionRecordCutLine> lines, ProductionBatch batch)
    {
        foreach (var line in lines)
        {
            ApplyCutLineSnapshot(line, entity, batch);
            entity.CutLines.Add(line);
        }
    }

    /// <summary>
    /// 定尺明细快照取值：生产模式/规格取自父记录快照，生产批号取自批次，
    /// 均为写入时快照，不随配置或批次后续变更而改变；工单号/订单号不落库，查询时实时 join 批次。
    /// </summary>
    private static void ApplyCutLineSnapshot(
        ProductionRecordCutLine line, ProductionRecord entity, ProductionBatch? batch)
    {
        line.ProcessGroupId = entity.ProcessGroupId;
        line.ProcessName = entity.ProcessName;
        line.ManufacturingSpec = entity.ManufacturingSpec;
        if (batch != null)
        {
            line.ProductionBatchNo = batch.ProductionBatchNo;
        }
    }

    private static ProductionRecordCutLineDto ToCutLineDto(ProductionRecordCutLine c) => new()
    {
        Id = c.Id,
        FinishedCutLength = c.FinishedCutLength,
        PostCutQuantity = c.PostCutQuantity,
        IsPreCut = c.IsPreCut,
        SortOrder = c.SortOrder,
        Remark = c.Remark,
        ProcessGroupId = c.ProcessGroupId,
        ProcessName = c.ProcessName,
        ManufacturingSpec = c.ManufacturingSpec
    };

    /// <summary>
    /// 生产记录父 DTO 的统一出口：创建返回 / 整条更新 / 定尺子表更新三处共用。
    /// 原先三处各写一份且字段集不同（更新路径缺批号/工单号/订单号/附件数/完工信息），
    /// 前端拿到同一实体「创建有、更新后变空」。新增字段只需改这里。
    /// <paramref name="batch"/> 由调用方传入可省一次导航加载；未传时读 entity.ProductionBatch。
    /// </summary>
    private static ProductionRecordDto ToRecordDto(
        ProductionRecord entity, ProductionBatch? batch = null, int? attachmentCount = null)
    {
        var b = batch ?? entity.ProductionBatch;
        return new ProductionRecordDto
        {
            Id = entity.Id,
            ProductionBatchId = entity.ProductionBatchId,
            ProcessGroupId = entity.ProcessGroupId,
            ProcessName = entity.ProcessName,
            ManufacturingSpec = entity.ManufacturingSpec,
            SectionName = entity.SectionName,
            SequenceNumber = entity.SequenceNumber,
            ExecDate = entity.ExecDate,
            EquipmentName = entity.EquipmentName,
            Operator = entity.Operator,
            Shift = EnumHelper.TryParse<ShiftType>(entity.Shift),
            Quantity = entity.Quantity,
            Weight = entity.Weight,
            ProductStatus = entity.ProductStatus,
            UncutRemainderRemark = entity.UncutRemainderRemark,
            CutLines = entity.CutLines
                .OrderBy(c => c.SortOrder)
                .Select(ToCutLineDto)
                .ToList(),
            // 更新路径未 Include 附件导航（避免把附件一并标记为待更新），改由调用方传计数
            AttachmentCount = attachmentCount ?? entity.Attachments.Count,
            TagNo = entity.TagNo,
            PlantGrade = entity.PlantGrade,
            Remark = entity.Remark,
            CompletedDate = entity.CompletedDate,
            CompletedOperator = entity.CompletedOperator,
            CompletedShift = EnumHelper.TryParse<ShiftType>(entity.CompletedShift),
            CompletedRemark = entity.CompletedRemark,
            CompletedDataSource = entity.CompletedDataSource,
            DataSource = entity.DataSource,
            ProductionBatchNo = entity.ProductionBatchNo ?? b?.ProductionBatchNo,
            WorkOrderNo = b?.WorkOrderNo,
            SalesOrderNo = b?.SalesOrderNo,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime
        };
    }

    private async Task TryRefreshExecutionSummaryAsync(int batchId)
    {
        try
        {
            var workOrderNo = await _context.ProductionBatches
                .AsNoTracking()
                .Where(b => b.Id == batchId)
                .Select(b => b.WorkOrderNo)
                .FirstOrDefaultAsync();
            if (!string.IsNullOrEmpty(workOrderNo))
                await _workOrderExecutionService.RefreshByWorkOrderNosAsync(new List<string> { workOrderNo });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "工单执行摘要刷新失败（不影响主流程）: BatchId={BatchId}", batchId);
        }

        // 批次计划薄表刷新（G13 生产计划 + G11 关联冷轧排程快照；生产记录/委外/批次写路径共用此入口）
        await TryRefreshBatchPlanAsync(batchId);
    }

    private async Task TryRefreshBatchPlanAsync(int batchId)
    {
        if (_batchPlanScheduleService == null) return;
        try
        {
            await _batchPlanScheduleService.RefreshBatchAsync(batchId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "批次计划刷新失败（不影响主流程）: BatchId={BatchId}", batchId);
        }
    }

    private async Task TryRefreshExecutionSummaryByBatchIdsAsync(IEnumerable<int> batchIds)
    {
        IReadOnlyCollection<int> idList = batchIds as IReadOnlyCollection<int> ?? batchIds.ToList();
        try
        {
            var workOrderNos = await _context.ProductionBatches
                .AsNoTracking()
                .Where(b => idList.Contains(b.Id))
                .Select(b => b.WorkOrderNo)
                .Distinct()
                .Where(wo => wo != null)
                .ToListAsync();
            if (workOrderNos.Count > 0)
                await _workOrderExecutionService.RefreshByWorkOrderNosAsync(workOrderNos!);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "工单执行摘要批量刷新失败（不影响主流程）");
        }

        // 批次计划薄表批量刷新（G13 + G11）
        if (_batchPlanScheduleService != null && idList.Count > 0)
        {
            try
            {
                await _batchPlanScheduleService.RefreshBatchesAsync(idList);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "批次计划批量刷新失败（不影响主流程）");
            }
        }
    }

    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        var cacheKey = $"ProductionRecordService:ConfigMap:{category}";
        var map = await _cache.GetOrCreateAsync(cacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            return await _configService.GetConfigMapAsync(category);
        });
        return map?.GetValueOrDefault(key, defaultValue) ?? defaultValue;
    }

    // ========== 内部生产记录 ==========

    /// <summary>
    /// 单个批次内的生产记录（固定按 序号→执行日期 升序）。
    /// 2026-11-06：原签名收 QueryParams 但只用了分页、忽略 Keyword/SortBy/Filters（契约与实际不符），
    /// 改为显式分页参数；跨批次带搜索/排序/筛选的场景请用 GetAllProductionRecordsAsync。
    /// </summary>
    public async Task<PagedResult<ProductionRecordDto>> GetProductionRecordsAsync(
        int batchId, int pageIndex, int pageSize)
    {
        if (pageIndex < 1) pageIndex = 1;
        if (pageSize < 1) pageSize = 20;

        var queryable = _context.ProductionRecords
            .AsNoTracking()
            .Where(r => r.ProductionBatchId == batchId);

        var totalCount = await queryable.CountAsync();

        var items = (await queryable
            .OrderBy(r => r.SequenceNumber)
            .ThenBy(r => r.ExecDate)
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .Select(r => new
            {
                r.Id,
                r.ProductionBatchId,
                r.ProcessGroupId,
                r.ProcessName,
                r.ManufacturingSpec,
                r.SectionName,
                r.SequenceNumber,
                r.ExecDate,
                r.EquipmentName,
                r.Operator,
                r.Shift,
                r.Quantity,
                r.Weight,
                r.ProductStatus,
                r.UncutRemainderRemark,
                CutLines = r.CutLines
                    .OrderBy(c => c.SortOrder)
                    .Select(c => new ProductionRecordCutLineDto
                    {
                        Id = c.Id,
                        FinishedCutLength = c.FinishedCutLength,
                        PostCutQuantity = c.PostCutQuantity,
                        IsPreCut = c.IsPreCut,
                        SortOrder = c.SortOrder,
                        Remark = c.Remark,
                        ProcessGroupId = c.ProcessGroupId,
                        ProcessName = c.ProcessName,
                        ManufacturingSpec = c.ManufacturingSpec
                    })
                    .ToList(),
                r.TagNo,
                r.PlantGrade,
                r.Remark,
                r.CompletedDate,
                r.CompletedOperator,
                r.CompletedShift,
                r.CompletedRemark,
                r.CompletedDataSource,
                r.DataSource,
                ProductionBatchNo = r.ProductionBatchNo,
                WorkOrderNo = r.ProductionBatch.WorkOrderNo,
                SalesOrderNo = r.ProductionBatch.SalesOrderNo,
                AttachmentCount = r.Attachments.Count,
                r.CreatedTime,
                r.UpdatedTime
            })
            .ToListAsync())
            .Select(r => new ProductionRecordDto
            {
                Id = r.Id,
                ProductionBatchId = r.ProductionBatchId,
                ProcessGroupId = r.ProcessGroupId,
                ProcessName = r.ProcessName,
                ManufacturingSpec = r.ManufacturingSpec,
                SectionName = r.SectionName,
                SequenceNumber = r.SequenceNumber,
                ExecDate = r.ExecDate,
                EquipmentName = r.EquipmentName,
                Operator = r.Operator,
                Shift = EnumHelper.TryParse<ShiftType>(r.Shift),
                Quantity = r.Quantity,
                Weight = r.Weight,
                ProductStatus = r.ProductStatus,
                UncutRemainderRemark = r.UncutRemainderRemark,
                CutLines = r.CutLines,
                AttachmentCount = r.AttachmentCount,
                TagNo = r.TagNo,
                PlantGrade = r.PlantGrade,
                Remark = r.Remark,
                CompletedDate = r.CompletedDate,
                CompletedOperator = r.CompletedOperator,
                CompletedShift = EnumHelper.TryParse<ShiftType>(r.CompletedShift),
                CompletedRemark = r.CompletedRemark,
                CompletedDataSource = r.CompletedDataSource,
                DataSource = r.DataSource,
                ProductionBatchNo = r.ProductionBatchNo,
                WorkOrderNo = r.WorkOrderNo,
                SalesOrderNo = r.SalesOrderNo,
                CreatedTime = r.CreatedTime,
                UpdatedTime = r.UpdatedTime
            })
            .ToList();

        return new PagedResult<ProductionRecordDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = pageIndex,
            PageSize = pageSize
        };
    }

    public async Task<ProductionRecordDto> CreateProductionRecordAsync(CreateProductionRecordRequest request)
    {
        // 2026-11-06：单条创建（扫码报工主入口）原先只做 5 类校验（批次/生产模式归属/操作人实名/
        // 变形 1.1 倍/定尺明细），缺少批量路径的 7 类校验（非变形工段重量上限、简单工段重复、
        // 变形三工段三项去重、前置工段、工段存在于生产模式、定尺同模式唯一、去油酸洗与委外互斥）。
        // 现统一走批量实现：规则只维护一份，两条入口行为一致。
        // SequenceNumber 置 0：扫码场景的序号不是用户输入，服务端会按生产模式解析成工段步骤号
        //（传入值本就不参与落库，置 0 仅表达「不是我方给的序号」）。
        request.SequenceNumber = 0;

        var results = await CreateProductionRecordsCoreAsync(
            new List<CreateProductionRecordRequest> { request }, withRowPrefix: false);
        return results[0];
    }

    public Task<List<ProductionRecordDto>> BatchCreateProductionRecordsAsync(List<CreateProductionRecordRequest> requests)
        => CreateProductionRecordsCoreAsync(requests, withRowPrefix: true);

    /// <summary>
    /// 生产记录创建统一实现（单条 / 批量共用同一套业务校验与落库流程，规则只维护这一份）。
    /// 2026-11-06：单条创建（扫码报工主入口）原只做 5 类校验，与批量路径不对等；
    /// 改为两条入口都走本方法，避免校验逻辑被复制成两份、只维护一份。
    /// <paramref name="withRowPrefix"/> = true 时错误文案带「第N行：」前缀（批量提交用），
    /// false 时用纯文案（单条提交用）。
    /// </summary>
    private async Task<List<ProductionRecordDto>> CreateProductionRecordsCoreAsync(
        List<CreateProductionRecordRequest> requests, bool withRowPrefix)
    {
        if (requests.Count == 0)
            return new List<ProductionRecordDto>();

        var sectionPrereqMap = await _processDefService.GetSectionPrerequisiteMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();

        // 预加载所有涉及的批次
        var batchNos = requests.Select(r => r.ProductionBatchNo).Distinct().ToList();
        var batchLookup = await _context.ProductionBatches
            .Where(b => batchNos.Contains(b.ProductionBatchNo))
            .ToDictionaryAsync(b => b.ProductionBatchNo);
        foreach (var bn in batchNos)
        {
            if (!batchLookup.ContainsKey(bn))
                throw new BusinessException($"批次不存在: {bn}");
        }

        // 预加载所有涉及批次的生产模式（用于 ProcessGroupId + SequenceNumber 解析）
        var allBatchIds = batchLookup.Values.Select(b => b.Id).ToList();
        var processGroups = await _context.ProcessGroups
            .Where(pg => allBatchIds.Contains(pg.ProductionBatchId))
            .ToListAsync();
        var pgByBatch = processGroups.GroupBy(pg => pg.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var entities = new List<ProductionRecord>();
        var requestErrors = new List<string>();
        // 报错文案取配置表显示名（含不在 SectionKeys 内的自定义工段）
        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();

        // 操作人强制实名：预加载启用员工快照，逐行校验
        var activeEmployees = await _operatorNameValidator.LoadActiveAsync();

        // 批量提交（一次含多条记录，可能跨批次）的报错行首定位：第N行（生产批号/工段），
        // 让用户不必回到原表逐行数；单条提交保持纯文案（行号与批号在单条场景是噪音）
        string BuildRowPrefix(int index)
        {
            if (!withRowPrefix) return string.Empty;
            var r = requests[index];
            return $"第{index + 1}行（{r.ProductionBatchNo}／{SectionDisplayText(r.SectionName, sectionNameMap)}）：";
        }

        // 预查询：各批次所有已有的生产记录（用于重复/互斥/前置工段校验）
        var allExistingRecords = await _context.ProductionRecords
            .Where(r => allBatchIds.Contains(r.ProductionBatchId))
            .ToListAsync();
        var recordsByBatch = allExistingRecords
            .GroupBy(r => r.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 预查询：各批次已存在的变形三工段记录（冷轧/冷拔/其它变形，包含生产记录 + 委外记录）
        // ⚠️ EF 路径不能直接 Contains(静态 HashSet)，用局部数组翻译为 IN
        var prerequisiteSectionNames = new[]
        {
            SectionKeys.ColdRolling, SectionKeys.ColdDraw, SectionKeys.OtherDeformation
        };
        var existingDeformation = await _context.ProductionRecords
            .Where(r => allBatchIds.Contains(r.ProductionBatchId) && prerequisiteSectionNames.Contains(r.SectionName))
            .Select(r => new { r.ProductionBatchId, r.ProcessGroupId, r.SectionName })
            .ToListAsync();

        var deformationRecordExists = new HashSet<(int BatchId, int PgId, string SectionName)>(
            existingDeformation.Select(r => (r.ProductionBatchId, r.ProcessGroupId, r.SectionName)));

        // 委外记录前置判定：须按「区间覆盖到的全部工段」计入，不能只看起始工段。
        // 例：冷轧 → 固溶 的多工段委外，回收登记在固溶，但「冷轧」作为区间起始本就已委外完成；
        // 跨生产模式时（如 LG60/冷轧 → 冷拔/酸洗）截止模式内的变形工段可能位于区间中途，
        // 仅按 SectionName（起始）判定会漏认，导致后续内部再录该模式工段时被误拦。
        var prereqSet = new HashSet<string>(prerequisiteSectionNames, StringComparer.OrdinalIgnoreCase);
        var outsources = await _context.SectionOutsources
            .Where(o => allBatchIds.Contains(o.ProductionBatchId))
            .Select(o => new
            {
                o.ProductionBatchId, o.ProcessGroupId, o.SectionName,
                o.EndProcessGroupId, o.EndSectionName,
                o.IsInternal, o.OutsourceVendor
            })
            .ToListAsync();
        var globalSeqMaps = pgByBatch.ToDictionary(
            kv => kv.Key, kv => kv.Value.BuildGlobalSectionSequenceMap());
        foreach (var o in outsources)
        {
            var expanded = false;
            if (o.EndProcessGroupId > 0 && !string.IsNullOrWhiteSpace(o.EndSectionName)
                && globalSeqMaps.TryGetValue(o.ProductionBatchId, out var seqMap))
            {
                var range = seqMap.EnumerateSectionRange(
                    o.ProcessGroupId, o.SectionName, o.EndProcessGroupId, o.EndSectionName);
                if (range.Count > 0)
                {
                    foreach (var (pgId, sectionKey) in range)
                    {
                        if (prereqSet.Contains(sectionKey))
                            deformationRecordExists.Add((o.ProductionBatchId, pgId, sectionKey));
                    }
                    expanded = true;
                }
            }
            // 兜底：区间展开失败（起止不在批次映射内）时按起始工段计入，保持旧行为
            if (!expanded && prereqSet.Contains(o.SectionName))
                deformationRecordExists.Add((o.ProductionBatchId, o.ProcessGroupId, o.SectionName));
        }

        // 外协委外（IsInternal=false）覆盖集合：同一「批次+生产模式+工段」已有外协加工时，
        // 禁止再登记本厂生产记录（厂内虚拟发外 IsInternal=true 只作位置标记，允许并存）。
        // 与上面前置判定共用同一份区间展开口径，区间内任意工段均计入。
        var externalOutsourceVendorByKey = new Dictionary<(int BatchId, int PgId, string SectionKey), string>();
        void AddExternalCoverage(int batchId, int pgId, string sectionName, string? vendor)
        {
            var key = (batchId, pgId, SectionKeys.ToKey(sectionName) ?? sectionName);
            externalOutsourceVendorByKey.TryAdd(key, vendor ?? "");
        }
        foreach (var o in outsources.Where(o => !o.IsInternal))
        {
            var expanded = false;
            if (o.EndProcessGroupId > 0 && !string.IsNullOrWhiteSpace(o.EndSectionName)
                && globalSeqMaps.TryGetValue(o.ProductionBatchId, out var seqMap))
            {
                var range = seqMap.EnumerateSectionRange(
                    o.ProcessGroupId, o.SectionName, o.EndProcessGroupId, o.EndSectionName);
                if (range.Count > 0)
                {
                    foreach (var (pgId, sectionKey) in range)
                        AddExternalCoverage(o.ProductionBatchId, pgId, sectionKey, o.OutsourceVendor);
                    expanded = true;
                }
            }
            if (!expanded)
                AddExternalCoverage(o.ProductionBatchId, o.ProcessGroupId, o.SectionName, o.OutsourceVendor);
        }

        // 第一遍：业务规则验证
        for (int i = 0; i < requests.Count; i++)
        {
            var rowPrefix = BuildRowPrefix(i);
            var request = requests[i];
            var batch = batchLookup[request.ProductionBatchNo];
            var batchId = batch.Id;

            // 1) 制造规格不能为空
            if (string.IsNullOrWhiteSpace(request.ManufacturingSpec))
                requestErrors.Add($"{rowPrefix}制造规格不能为空");

            // 2) 加工重量不能大于批次现有效原料重量
            //    （变形三工段不逐行限制单条重量，改按同生产模式合计 ≤ 有效投料重量 × 1.1 校验）
            if (!DeformationSections.Contains(request.SectionName)
                && request.Weight.HasValue && request.Weight > 0 && request.Weight > (batch.CurrentValidWeight ?? batch.InputWeight))
                requestErrors.Add($"{rowPrefix}加工重量({request.Weight})不能大于有效原料重量({batch.CurrentValidWeight ?? batch.InputWeight})");

            // 3) 「执行序号跳跃」规则已于 2026-11-06 废弃：序号恒按生产模式配置的工段步骤号落库（见构建实体阶段），
            //    前端传入值不参与落库，也不存在「人为跳号」可言；SequenceJump 配置类目已随迁移整类删除
        }

        // 收集本次提交中的变形三工段记录（用于前置工段验证）
        var pendingDeformation = new HashSet<(int BatchId, int PgId, string SectionName)>();
        foreach (var request in requests)
        {
            if (!DeformationSections.Contains(request.SectionName))
                continue;

            var batch = batchLookup[request.ProductionBatchNo];
            var batchId = batch.Id;
            var pgId = request.ProcessGroupId;
            if (pgId == null || pgId == 0)
            {
                var matchedPg = pgByBatch.GetValueOrDefault(batchId)?
                    .FirstOrDefault(pg => pg.ProcessName == request.ProcessName && pg.ManufacturingSpec == request.ManufacturingSpec);
                pgId = matchedPg?.Id;
            }
            if (pgId > 0)
                pendingDeformation.Add((batchId, pgId.Value, request.SectionName));
        }

        // 第二遍：前置工段验证 — 冷轧类必须先录「冷轧」、拉机（冷拔）类必须先录「冷拔」、
        // 其它变形类（弯管/打波/打翅等）必须先录「其它变形」
        for (int i = 0; i < requests.Count; i++)
        {
            var rowPrefix = BuildRowPrefix(i);
            var request = requests[i];
            var batch = batchLookup[request.ProductionBatchNo];
            var batchId = batch.Id;

            // 解析该记录所属的 ProcessGroupId
            var pgId = request.ProcessGroupId;
            if (pgId == null || pgId == 0)
            {
                var matchedPg = pgByBatch.GetValueOrDefault(batchId)?
                    .FirstOrDefault(pg => pg.ProcessName == request.ProcessName && pg.ManufacturingSpec == request.ManufacturingSpec);
                pgId = matchedPg?.Id;
            }
            if (pgId == null || pgId == 0)
                continue;

            // 查生产模式（字典同时登记 ProcessKey 与 ProcessName，兼容两种存量写法）
            var pg = processGroups.FirstOrDefault(p => p.Id == pgId.Value);
            if (pg == null) continue;
            var pgKey = ProcessKeys.ToKey(pg.ProcessName) ?? pg.ProcessName;
            if (!sectionPrereqMap.TryGetValue(pg.ProcessName, out var requiredSection)
                && !sectionPrereqMap.TryGetValue(pgKey, out requiredSection))
                continue;

            // 本次记录的就是前置工段自身 → 放行
            if (request.SectionName == requiredSection)
                continue;

            // 该生产模式中是否已有前置工段（已有 + 本次提交）
            var hasPrerequisite = deformationRecordExists.Contains((batchId, pgId.Value, requiredSection))
                || pendingDeformation.Contains((batchId, pgId.Value, requiredSection));

            if (!hasPrerequisite)
            {
                var pgDisplay = processNameMap.TryGetValue(pgKey, out var pn) ? pn : ProcessKeys.ToChinese(pg.ProcessName);
                requestErrors.Add($"{rowPrefix}生产模式「{pgDisplay}」必须首先记录「{SectionDisplayText(requiredSection, sectionNameMap)}」工段，才能记录「{SectionDisplayText(request.SectionName, sectionNameMap)}」");
            }
        }

        // 3.5) 工段类型守卫（2026-12-14 P0）：生产记录只收「1生产 / 2生产备用」类工段；
        //      检验项（3检验/4检验备用）在「检验记录」登记，包装入库（5包装入库）在对应模块登记。
        for (int i = 0; i < requests.Count; i++)
        {
            var sectionKey = SectionKeys.ToKey(requests[i].SectionName) ?? requests[i].SectionName;
            if (!SectionCategoryHelper.IsProductionSection(sectionKey, null))
                requestErrors.Add($"{BuildRowPrefix(i)}工段「{SectionDisplayText(requests[i].SectionName, sectionNameMap)}」不属于生产工段（1生产/2生产备用），请在对应模块登记，不能作为生产记录提交");
        }

        // 4) 验证工段存在于生产模式中（非0值）
        for (int i = 0; i < requests.Count; i++)
        {
            var rowPrefix = BuildRowPrefix(i);
            var request = requests[i];
            var batch = batchLookup[request.ProductionBatchNo];
            var batchId = batch.Id;

            var pgId = request.ProcessGroupId;
            if (pgId == null || pgId == 0)
            {
                var matchedPg = pgByBatch.GetValueOrDefault(batchId)?
                    .FirstOrDefault(pg => pg.ProcessName == request.ProcessName && pg.ManufacturingSpec == request.ManufacturingSpec);
                pgId = matchedPg?.Id;
            }
            if (pgId == null || pgId == 0)
            {
                requestErrors.Add($"{rowPrefix}未找到匹配的生产模式，无法提交");
                continue;
            }

            var pg = processGroups.FirstOrDefault(pg => pg.Id == pgId.Value);
            if (pg != null)
            {
                var sections = GetSectionsFromProcessGroup(pg);
                if (!sections.Any(s => SectionKeys.ToKey(s.SectionName) == request.SectionName))
                    requestErrors.Add($"{rowPrefix}工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」不存在于生产模式「{ProcessDisplayText(pg.ProcessName, processNameMap)}」中，无法提交");
            }
        }

        // 5) 生产模式顺序校验（2026-12-14 用户拍板，模式级）：
        // 批次内按 SequenceNumber 排序，当前生产模式之前的每一道模式都必须「已执行」——
        // 证据三源并集：生产记录 / 检验记录（含过程检验）/ 委外区间覆盖；
        // 本次同时提交的靠前模式视为已执行（pending）。
        // 不要求整模式完工，只要求该模式已开始，用于禁止「跳过中间生产模式直接报后续模式」。
        var pendingPgIds = new HashSet<(int BatchId, int PgId)>();
        for (int i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            var batchId = batchLookup[request.ProductionBatchNo].Id;
            var resolvedPgId = request.ProcessGroupId;
            if (resolvedPgId == null || resolvedPgId == 0)
            {
                resolvedPgId = pgByBatch.GetValueOrDefault(batchId)?
                    .FirstOrDefault(pg => pg.ProcessName == request.ProcessName && pg.ManufacturingSpec == request.ManufacturingSpec)?.Id;
            }
            if (resolvedPgId > 0)
                pendingPgIds.Add((batchId, resolvedPgId!.Value));
        }

        var inspectionPgIdsByBatch = (await _context.QualityInspectionRecords
                .Where(r => allBatchIds.Contains(r.ProductionBatchId) && r.ProcessGroupId != null)
                .Select(r => new { r.ProductionBatchId, ProcessGroupId = r.ProcessGroupId!.Value })
                .ToListAsync())
            .GroupBy(x => x.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.ProcessGroupId).ToHashSet());

        // 委外区间覆盖到的生产模式（与前置工段判定同口径：区间展开 + 兜底起始模式）
        var outsourcedPgIdsByBatch = new Dictionary<int, HashSet<int>>();
        foreach (var o in outsources)
        {
            if (!outsourcedPgIdsByBatch.TryGetValue(o.ProductionBatchId, out var coveredPgIds))
                outsourcedPgIdsByBatch[o.ProductionBatchId] = coveredPgIds = new HashSet<int>();
            var expanded = false;
            if (globalSeqMaps.TryGetValue(o.ProductionBatchId, out var seqMap)
                && o.EndProcessGroupId > 0 && !string.IsNullOrWhiteSpace(o.EndSectionName))
            {
                var range = seqMap.EnumerateSectionRange(
                    o.ProcessGroupId, o.SectionName, o.EndProcessGroupId, o.EndSectionName);
                if (range.Count > 0)
                {
                    foreach (var (coveredPgId, _) in range)
                        coveredPgIds.Add(coveredPgId);
                    expanded = true;
                }
            }
            if (!expanded)
                coveredPgIds.Add(o.ProcessGroupId);
        }

        for (int i = 0; i < requests.Count; i++)
        {
            var rowPrefix = BuildRowPrefix(i);
            var request = requests[i];
            var batchId = batchLookup[request.ProductionBatchNo].Id;

            var pgId = request.ProcessGroupId;
            if (pgId == null || pgId == 0)
            {
                pgId = pgByBatch.GetValueOrDefault(batchId)?
                    .FirstOrDefault(pg => pg.ProcessName == request.ProcessName && pg.ManufacturingSpec == request.ManufacturingSpec)?.Id;
            }
            if (pgId == null || pgId == 0)
                continue;

            var batchGroups = pgByBatch.GetValueOrDefault(batchId);
            var currentGroup = batchGroups?.FirstOrDefault(pg => pg.Id == pgId.Value);
            if (currentGroup == null)
                continue;
            // 只把「严格更小序号」视为前序：并列号（异常存量）按同一道处理，不互相前置
            var priorGroups = batchGroups!
                .Where(pg => pg.SequenceNumber < currentGroup.SequenceNumber)
                .OrderBy(pg => pg.SequenceNumber).ThenBy(pg => pg.Id)
                .ToList();
            if (priorGroups.Count == 0)
                continue;

            var executedPgIds = new HashSet<int>();
            if (recordsByBatch.TryGetValue(batchId, out var batchRecords))
                executedPgIds.UnionWith(batchRecords.Select(r => r.ProcessGroupId));
            if (inspectionPgIdsByBatch.TryGetValue(batchId, out var inspectionPgIds))
                executedPgIds.UnionWith(inspectionPgIds);
            if (outsourcedPgIdsByBatch.TryGetValue(batchId, out var coveredPgIds))
                executedPgIds.UnionWith(coveredPgIds);
            executedPgIds.UnionWith(pendingPgIds.Where(p => p.BatchId == batchId).Select(p => p.PgId));

            var missingModes = priorGroups
                .Where(pg => !executedPgIds.Contains(pg.Id))
                .Select(pg =>
                {
                    var pgKey = ProcessKeys.ToKey(pg.ProcessName) ?? pg.ProcessName;
                    var name = processNameMap.TryGetValue(pgKey, out var pn)
                        ? pn
                        : ProcessKeys.ToChinese(pg.ProcessName);
                    return $"第{pg.SequenceNumber}道「{name}」";
                })
                .ToList();
            if (missingModes.Count > 0)
                requestErrors.Add($"{rowPrefix}生产模式{string.Join("、", missingModes)}尚未执行，不能提交生产记录；请先完成该模式报工、过程检验或委外登记");
        }

        // 预查询：各批次各生产模式的变形工段（冷轧/冷拔/其它变形）总生产重量
        //（用于「合计 ≤ 有效投料重量 × 1.1」验证，含自产 + 外协委外发出；厂内虚拟发外只作位置标记，不参与基数）
        var deformationSectionNames = DeformationSections.ToList();
        var deformationWeightByKey = allExistingRecords
            .Where(r => DeformationSections.Contains(r.SectionName) && r.Weight.HasValue)
            .GroupBy(r => new { r.ProductionBatchId, r.ProcessGroupId })
            .ToDictionary(g => (g.Key.ProductionBatchId, g.Key.ProcessGroupId), g => g.Sum(r => r.Weight!.Value));
        // 外协委外发出重量预取：扁平投影后内存聚合（避免 GroupBy 无聚合的不可翻译形态）
        var outsourcedDeformationRecords = await _context.SectionOutsources
            .Where(o => allBatchIds.Contains(o.ProductionBatchId) && deformationSectionNames.Contains(o.SectionName)
                        && o.SendWeight.HasValue && !o.IsInternal)
            .Select(o => new { o.ProductionBatchId, o.ProcessGroupId, o.SendWeight })
            .ToListAsync();
        foreach (var o in outsourcedDeformationRecords)
        {
            var key = (o.ProductionBatchId, o.ProcessGroupId);
            var w = o.SendWeight!.Value;
            if (deformationWeightByKey.TryGetValue(key, out var cur))
                deformationWeightByKey[key] = cur + w;
            else
                deformationWeightByKey[key] = w;
        }

        // 预查询：各批次各生产模式的定尺总重量（用于定尺总加工重量验证，同批次+同生产模式聚合，含预成切）
        var cutWeightByKey = allExistingRecords
            .Where(r => r.SectionName == SectionKeys.CutToLength && r.Weight.HasValue)
            .GroupBy(r => new { r.ProductionBatchId, r.ProcessGroupId })
            .ToDictionary(g => (g.Key.ProductionBatchId, g.Key.ProcessGroupId), g => g.Sum(r => r.Weight!.Value));

        // 唯一性白名单统一由 ProductionRecordSectionRules 维护（2026-12-14）；
        // 检验项 / 包装入库已在上方工段类型守卫拦截，不会进入本表。
        var simpleDuplicateSections = ProductionRecordSectionRules.SimpleUniqueSections;
        // 预取：各批次所属工单号的定尺长度集合（成品切割长度校验用，避免循环内 N+1 查询）
        var fixedLengthSets = new Dictionary<string, HashSet<decimal>>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in batchLookup.Values)
        {
            if (string.IsNullOrWhiteSpace(b.WorkOrderNo)) continue;
            var key = b.WorkOrderNo.Trim();
            if (fixedLengthSets.ContainsKey(key)) continue;
            fixedLengthSets[key] = await _fixedLengthWorkOrderService
                .GetLengthsByWorkOrderNoAsync(b.WorkOrderNo);
        }

        // 5) 重复记录校验（pendingKeys 模式：同时防范 DB 重复和行间重复）
        var pendingSimpleKeys = new HashSet<(int batchId, int pgId, string section)>();
        var pendingDeformationKeys = new HashSet<(int batchId, int pgId, string section, DateTime date, string equipment, string op)>();
        // 变形三工段本次提交累计重量（同批次+同生产模式聚合，防行间多条累加超过上限倍率）
        var pendingDeformationWeightByKey = new Dictionary<(int batchId, int pgId), decimal>();
        // 变形三工段合计重量上限倍率（配置 ProductionThreshold/DeformationWeightMaxRatio，默认 1.1）
        var deformationWeightMaxRatio = await GetConfigAsync("ProductionThreshold", "DeformationWeightMaxRatio", 1.1m);
        // 定尺本次提交累计重量（同批次+同生产模式聚合，用于定尺总加工重量验证，防行间多条累加超限）
        var pendingCutWeightByKey = new Dictionary<(int batchId, int pgId), decimal>();
        for (int i = 0; i < requests.Count; i++)
        {
            var rowPrefix = BuildRowPrefix(i);
            var request = requests[i];
            var batch = batchLookup[request.ProductionBatchNo];
            var batchId = batch.Id;

            // 操作人必填 + 强制实名（2026-12-14 P0）：空值直接拒绝，未命中启用员工表收集进 requestErrors
            if (string.IsNullOrWhiteSpace(request.Operator))
                requestErrors.Add($"{rowPrefix}操作人不能为空");
            else
            {
                var opUnmatched = OperatorNameHelper.FindUnmatched(activeEmployees, request.Operator);
                if (opUnmatched.Count > 0)
                    requestErrors.Add($"{rowPrefix}操作人「{string.Join("、", opUnmatched)}」不在启用员工表中，请选择有效操作人");
            }

            // 解析 ProcessGroupId（2026-11-03：去掉静默兜底/静默跳过）
            var pgId = request.ProcessGroupId;
            if (pgId.HasValue && pgId.Value > 0)
            {
                var belongsToBatch = pgByBatch.GetValueOrDefault(batchId)?.Any(pg => pg.Id == pgId.Value) == true;
                if (!belongsToBatch)
                {
                    requestErrors.Add($"{rowPrefix}生产模式(Id={pgId})不属于批次 {request.ProductionBatchNo}");
                    continue;
                }
            }
            else
            {
                var candidates = pgByBatch.GetValueOrDefault(batchId)?
                    .Where(pg => pg.ProcessName == request.ProcessName && pg.ManufacturingSpec == request.ManufacturingSpec)
                    .ToList() ?? new List<ProcessGroup>();

                if (candidates.Count == 0)
                {
                    requestErrors.Add($"{rowPrefix}未找到匹配的生产模式（{request.ProcessName}／{request.ManufacturingSpec}），请先确认批次已配置该生产模式");
                    continue;
                }
                if (candidates.Count > 1)
                {
                    requestErrors.Add($"{rowPrefix}存在多个同名生产模式（{request.ProcessName}），请指定制造规格");
                    continue;
                }
                pgId = candidates[0].Id;
            }

            var batchRecords = recordsByBatch.GetValueOrDefault(batchId, new List<ProductionRecord>());

            // 外协委外与本厂生产记录互斥（厂内虚拟发外不受限）：区间覆盖到的工段同样拦截
            var coverageKey = (batchId, pgId.Value, SectionKeys.ToKey(request.SectionName) ?? request.SectionName);
            if (externalOutsourceVendorByKey.TryGetValue(coverageKey, out var outsourceVendor))
                requestErrors.Add($"{rowPrefix}工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」在该批次该生产模式已登记外协委外（单位「{outsourceVendor}」），不能同时登记本厂生产记录；如确需本厂报工，请先删除该委外记录");

            if (simpleDuplicateSections.Contains(request.SectionName))
            {
                // 规则(1)：同批次+同生产模式+同工段 → 重复
                var key = (batchId, pgId.Value, request.SectionName);
                var dup = batchRecords.Any(r =>
                    r.ProcessGroupId == pgId.Value && r.SectionName == request.SectionName)
                    || pendingSimpleKeys.Contains(key);
                if (dup)
                    requestErrors.Add($"{rowPrefix}工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」在该批次该生产模式中已存在记录，不能重复创建；若为返工，请先删除原记录后重新提交");
                else
                    pendingSimpleKeys.Add(key);
            }
            else if (DeformationSections.Contains(request.SectionName))
            {
                // 规则(2)：变形三工段允许同生产模式多条记录，
                // 但「同批次+同生产模式+同工段+同执行日期+同设备名称+同操作人」视为重复
                var key = (batchId, pgId.Value, request.SectionName, request.ExecDate.Date, request.EquipmentName ?? "", request.Operator ?? "");
                var dup = batchRecords.Any(r =>
                    r.ProcessGroupId == pgId.Value &&
                    r.SectionName == request.SectionName &&
                    r.ExecDate.Date == request.ExecDate.Date &&
                    r.EquipmentName == request.EquipmentName &&
                    r.Operator == request.Operator)
                    || pendingDeformationKeys.Contains(key);
                if (dup)
                    requestErrors.Add($"{rowPrefix}工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」在该日期/设备/操作人下已存在记录，不能重复创建");
                else
                    pendingDeformationKeys.Add(key);

                // 附加：变形三工段合计生产重量不能超过有效投料重量的配置倍率（含自产 + 委外发出 + 本次提交行间累计）
                var limitBase = batch.CurrentValidWeight.HasValue
                    ? (decimal?)batch.CurrentValidWeight.Value
                    : batch.InputWeight;
                if (limitBase.HasValue)
                {
                    var limit = limitBase.Value * deformationWeightMaxRatio;
                    var existingWeight = deformationWeightByKey.GetValueOrDefault((batchId, pgId.Value), 0m);
                    var pendingWeight = pendingDeformationWeightByKey.GetValueOrDefault((batchId, pgId.Value), 0m);
                    // 本行已产生的错误数（含上面的重复/委外互斥判定）：已报错的行不会落库，
                    // 其重量不得进入后续行的累计基准，否则会让后续行「凭空超限」
                    var rowErrorCount = requestErrors.Count;
                    var totalWeight = existingWeight + pendingWeight + (request.Weight ?? 0m);
                    if (totalWeight > limit)
                        requestErrors.Add($"{rowPrefix}变形工段（冷轧/冷拔/其它变形）总生产重量({totalWeight})不能超过有效投料重量的{deformationWeightMaxRatio:0.##}倍({limit})");
                    if (requestErrors.Count == rowErrorCount)
                        pendingDeformationWeightByKey[(batchId, pgId.Value)] = pendingWeight + (request.Weight ?? 0m);
                }
            }
            else if (request.SectionName == SectionKeys.CutToLength)
            {
                // 规则(3)：同批次+同生产模式+同工段 → 重复（多长度明细下沉 ProductionRecordCutLine，一个父记录承载多行）
                var key = (batchId, pgId.Value, request.SectionName);
                var dup = batchRecords.Any(r =>
                    r.ProcessGroupId == pgId.Value &&
                    r.SectionName == SectionKeys.CutToLength)
                    || pendingSimpleKeys.Contains(key);
                if (dup)
                    requestErrors.Add($"{rowPrefix}工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」在该批次该生产模式中已存在记录，不能重复创建；若为返工，请先删除原记录后重新提交");
                else
                    pendingSimpleKeys.Add(key);

                // 附加：定尺总加工重量（DB已有 + 本次提交，同批次+同生产模式聚合，含预成切）不能大于现有效原料重量
                var existingCutWeight = cutWeightByKey.GetValueOrDefault((batchId, pgId.Value), 0m);
                var pendingCutWeight = pendingCutWeightByKey.GetValueOrDefault((batchId, pgId.Value), 0m);
                // 同上：已报错的行不进入后续行的累计基准
                var rowErrorCount = requestErrors.Count;
                var totalCutWeight = existingCutWeight + pendingCutWeight + (request.Weight ?? 0m);
                if (totalCutWeight > (batch.CurrentValidWeight ?? batch.InputWeight))
                    requestErrors.Add($"{rowPrefix}定尺总加工重量({totalCutWeight})不能大于有效原料重量({batch.CurrentValidWeight ?? batch.InputWeight})");
                if (requestErrors.Count == rowErrorCount)
                    pendingCutWeightByKey[(batchId, pgId.Value)] = pendingCutWeight + (request.Weight ?? 0m);
            }

            // 断切 / 定尺「加工支数」必填（创建路径；必须按切后支数填写）
            // 定尺带明细行时，父记录支数由明细行切后支数汇总，无需另填；无明细时才校验父记录支数
            if (request.SectionName == SectionKeys.OilPipeCut
                || (request.SectionName == SectionKeys.CutToLength && request.CutLines.Count == 0))
            {
                if (request.Quantity is null or <= 0)
                    requestErrors.Add($"{rowPrefix}工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」的加工支数必填，且必须按切后支数填写");
            }

            // 定尺切割明细校验（逐长度行：非定尺工段不得带明细 + 预成切一致性 + 工单定尺长度集合 + 行内长度唯一）
            if (request.CutLines.Count > 0)
            {
                if (request.SectionName != SectionKeys.CutToLength)
                {
                    requestErrors.Add($"{rowPrefix}仅「定尺」工段可填写定尺切割明细");
                }
                else
                {
                    var woLengths = fixedLengthSets.GetValueOrDefault(
                        batch.WorkOrderNo?.Trim() ?? "", new HashSet<decimal>());
                    var seenLengths = new HashSet<decimal>();
                    for (int j = 0; j < request.CutLines.Count; j++)
                    {
                        var line = request.CutLines[j];
                        if (line.FinishedCutLength <= 0)
                        {
                            requestErrors.Add($"{rowPrefix}第{j + 1}条明细：成品切割长度必须大于 0");
                            continue;
                        }
                        if (!seenLengths.Add(line.FinishedCutLength))
                        {
                            requestErrors.Add($"{rowPrefix}第{j + 1}条明细：成品切割长度({line.FinishedCutLength.ToString("G29")}mm)重复");
                            continue;
                        }
                        // 父记录支数 = 各行切后支数求和，留空会被 ?? 0 静默清零 → 有明细行时每行必填且 > 0
                        if (line.PostCutQuantity is null or <= 0)
                            requestErrors.Add($"{rowPrefix}第{j + 1}条明细：切后支数必须大于 0");
                        var preCutErr = ValidatePreCut(line.IsPreCut == true, request.SectionName, line.FinishedCutLength);
                        if (preCutErr != null)
                            requestErrors.Add($"{rowPrefix}第{j + 1}条明细：{preCutErr}");
                        var cutLengthErr = ValidateFinishedCutLength(
                            batch.WorkOrderNo ?? "", line.FinishedCutLength,
                            line.IsPreCut == true, woLengths);
                        if (cutLengthErr != null)
                            requestErrors.Add($"{rowPrefix}第{j + 1}条明细：{cutLengthErr}");
                    }
                }
            }
        }

        if (requestErrors.Any())
            throw new BusinessException(string.Join("；", requestErrors));

        // ========== 构建实体 ==========
        foreach (var request in requests)
        {
            var batch = batchLookup[request.ProductionBatchNo];
            var batchId = batch.Id;

            // 自动解析 ProcessGroupId（从该批次的生产模式中查找）
            var processGroupId = request.ProcessGroupId;
            if (processGroupId == null || processGroupId == 0)
            {
                var matchedPg = pgByBatch.GetValueOrDefault(batchId)?
                    .FirstOrDefault(pg => pg.ProcessName == request.ProcessName && pg.ManufacturingSpec == request.ManufacturingSpec);
                processGroupId = matchedPg?.Id;
            }

            // 自动解析 SequenceNumber（语义A：序号=工段步骤号，始终对齐生产模式；工段必须存在已在校验阶段保证）
            var sequenceNumber = request.SequenceNumber;
            var pgSnapshot = processGroupId is > 0
                ? processGroups.FirstOrDefault(pg => pg.Id == processGroupId.Value)
                : null;
            if (pgSnapshot != null)
            {
                var sections = GetSectionsFromProcessGroup(pgSnapshot);
                var match = sections.FirstOrDefault(s => SectionKeys.ToKey(s.SectionName) == request.SectionName);
                if (match.Sequence > 0)
                    sequenceNumber = match.Sequence;
            }

            // 生产模式名称与制造规格以生产模式配置为准：请求值只用于反查生产模式，不作为落库事实
            //（2026-11-06：原直接采信前端值，写错会连带把产类算错）
            var pgProcessName = pgSnapshot?.ProcessName ?? request.ProcessName;
            var pgManufacturingSpec = pgSnapshot?.ManufacturingSpec ?? request.ManufacturingSpec;

            var productStatus = CalculateProductStatus(pgProcessName, pgManufacturingSpec, batch.ManufacturingItem, pgByBatch.GetValueOrDefault(batchId) ?? new(), batch.Specification);

            var cutEntities = request.CutLines
                .Select((l, idx) => new ProductionRecordCutLine
                {
                    FinishedCutLength = l.FinishedCutLength,
                    PostCutQuantity = l.PostCutQuantity,
                    IsPreCut = l.IsPreCut,
                    SortOrder = l.SortOrder > 0 ? l.SortOrder : idx + 1,
                    Remark = l.Remark
                })
                .ToList();

            var entity = new ProductionRecord
            {
                ProductionBatchId = batchId,
                // 校验阶段已保证可解析；此处再兜底抛错，避免写入 0 触发底层外键异常
                ProcessGroupId = processGroupId
                    ?? throw new BusinessException($"未找到匹配的生产模式（{request.ProcessName}／{request.ManufacturingSpec}）"),
                ProcessName = pgProcessName,
                ManufacturingSpec = pgManufacturingSpec,
                SectionName = request.SectionName,
                SequenceNumber = sequenceNumber,
                ExecDate = request.ExecDate,
                EquipmentName = request.EquipmentName,
                Operator = request.Operator,
                Shift = request.Shift?.ToString(),
                // 定尺工段父记录支数 = 各长度行切后支数合计
                // 非定尺未填支数/重量时保留 null（不压成 0）：0 与「未登记」语义不同，
                // 压零会让「未填重量」被当成真实生产 0kg 参与后续统计与校验
                Quantity = cutEntities.Count > 0 ? cutEntities.Sum(l => l.PostCutQuantity ?? 0) : request.Quantity,
                Weight = request.Weight,
                ProductStatus = productStatus,
                // 余料未切量仅「定尺」工段有意义（非定尺传值不入库，防误填）
                UncutRemainderRemark = request.SectionName == SectionKeys.CutToLength
                    ? request.UncutRemainderRemark
                    : null,
                ProductionBatchNo = batch.ProductionBatchNo,
                TagNo = request.TagNo ?? batch.TagNo,
                PlantGrade = string.IsNullOrWhiteSpace(request.PlantGrade) ? batch.PlantGrade : request.PlantGrade,
                Remark = request.Remark,
                DataSource = DataSourceKeys.Normalize(request.DataSource)
            };
            AddCutLines(entity, cutEntities, batch);
            entities.Add(entity);
        }

        _context.ProductionRecords.AddRange(entities);
        await _context.SaveChangesAsync();

        // 操作日志：实体自带操作人字段，创建不记录，仅记录变更/删除

        // 批量含定尺记录 → 定尺联通视图聚合源，主动失效其列表缓存（2026-09-08 缓存新鲜度治理）
        if (entities.Any(e => e.SectionName == SectionKeys.CutToLength))
        {
            _fixedLengthWorkOrderService.InvalidateCaches();
            _cache.Remove(CacheKeys.ProductionRecordCutLineFilterContexts);
        }

        // 批量刷新所有涉及批次的跟踪字段
        var distinctBatchIds = entities.Select(e => e.ProductionBatchId).Distinct().ToList();
        await BatchUpdateTrackingFromRecordsAsync(distinctBatchIds);
        await TryRefreshExecutionSummaryByBatchIdsAsync(distinctBatchIds);
        // 新增记录可能推进批次完成状态 → 产能工量（completedOutput）随之变化，须联动刷新用料计划总览
        foreach (var id in distinctBatchIds)
            await TryRefreshListSummaryAsync(id);

        // 返回 DTO 与列表/更新路径共用同一出口（批次快照从已预加载的 batchLookup 传入，免二次查库）
        var batchById = batchLookup.Values.ToDictionary(b => b.Id);
        return entities
            .Select(e => ToRecordDto(e, batchById.GetValueOrDefault(e.ProductionBatchId)))
            .ToList();
    }

    public async Task<ProductionRecordDto> UpdateProductionRecordAsync(int id, UpdateProductionRecordRequest request)
    {
        var entity = await _context.ProductionRecords
            .Include(r => r.CutLines)
            .FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new BusinessException("生产记录不存在");

        // 加载批次及其生产模式，用于重新计算产类
        var batch = await _context.ProductionBatches.FindAsync(entity.ProductionBatchId);
        var batchProcessGroups = await _context.ProcessGroups
            .Where(pg => pg.ProductionBatchId == entity.ProductionBatchId)
            .ToListAsync();

        // 外协委外与本厂生产记录互斥（厂内虚拟发外只作位置标记，允许并存）：
        // 该「批次+生产模式+工段」已被外协委外区间覆盖时，禁止继续保留/修改本厂记录
        var externalOutsourcesForRecord = await _context.SectionOutsources.AsNoTracking()
            .Where(o => o.ProductionBatchId == entity.ProductionBatchId && !o.IsInternal)
            .Select(o => new
            {
                o.OutsourceVendor, o.ProcessGroupId, o.SectionName,
                o.EndProcessGroupId, o.EndSectionName
            })
            .ToListAsync();
        if (externalOutsourcesForRecord.Count > 0)
        {
            var recSectionKey = SectionKeys.ToKey(entity.SectionName) ?? entity.SectionName;
            var recGlobalMap = batchProcessGroups.BuildGlobalSectionSequenceMap();
            var coveringOutsource = externalOutsourcesForRecord.FirstOrDefault(o =>
                recGlobalMap.EnumerateSectionRange(
                        o.ProcessGroupId, o.SectionName,
                        o.EndProcessGroupId > 0 ? o.EndProcessGroupId : o.ProcessGroupId,
                        string.IsNullOrWhiteSpace(o.EndSectionName) ? o.SectionName : o.EndSectionName)
                    .Any(k => k.ProcessGroupId == entity.ProcessGroupId
                        && string.Equals(k.SectionKey, recSectionKey, StringComparison.OrdinalIgnoreCase)));
            if (coveringOutsource != null)
            {
                var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
                throw new BusinessException(
                    $"工段「{SectionDisplayText(entity.SectionName, sectionNameMap)}」在该批次该生产模式已登记外协委外（单位「{coveringOutsource.OutsourceVendor}」），不能同时保留本厂生产记录；请先删除该委外记录");
            }
        }

        // 语义A：更新时重对齐序号 = 工段步骤号（生产模式编辑后纠正漂移；工段不在生产模式时保留原值）
        var recPg = batchProcessGroups.FirstOrDefault(pg => pg.Id == entity.ProcessGroupId);
        if (recPg != null)
        {
            var recSeq = recPg.GetSectionSequence(entity.SectionName);
            if (recSeq.HasValue)
                entity.SequenceNumber = recSeq.Value;
        }

        // 操作人必填 + 强制实名（2026-12-14 P0）：按最终生效值（新传入值 ?? 库值）判定，空值直接拒绝
        var effectiveOperator = request.Operator ?? entity.Operator;
        if (string.IsNullOrWhiteSpace(effectiveOperator))
            throw new BusinessException("操作人不能为空");
        await _operatorNameValidator.EnsureValidOrThrowAsync(effectiveOperator);

        // 变更检测基准值（必须在覆写前捕获，保存后按新旧对比生成操作日志）
        var oldExecDate = entity.ExecDate;
        var oldEquipmentName = entity.EquipmentName;
        var oldOperator = entity.Operator;
        var oldShift = entity.Shift;
        var oldQuantity = entity.Quantity;
        var oldWeight = entity.Weight;
        var oldTagNo = entity.TagNo;
        var oldPlantGrade = entity.PlantGrade;
        var oldRemark = entity.Remark;
        var oldUncutRemainderRemark = entity.UncutRemainderRemark;

        entity.ExecDate = request.ExecDate;
        entity.EquipmentName = request.EquipmentName ?? entity.EquipmentName;
        entity.Operator = request.Operator ?? entity.Operator;
        entity.Shift = request.Shift?.ToString() ?? entity.Shift;
        // 定尺行支数恒由子表「切后支数」合计派生，不接受手工改写
        if (entity.SectionName != SectionKeys.CutToLength)
            entity.Quantity = request.Quantity ?? entity.Quantity;

        // 变形三工段：同批次 + 同生产模式 + 同工段 + 同执行日期 + 同设备 + 同操作人 视为重复
        // （与创建路径规则(2)同口径，排除自身；request 未传的字段沿用库值，故按覆盖后的 entity 判定）
        if (DeformationSections.Contains(entity.SectionName))
        {
            var execDate = entity.ExecDate.Date;
            var nextDate = execDate.AddDays(1);
            var sameDayCandidates = await _context.ProductionRecords.AsNoTracking()
                .Where(r => r.Id != entity.Id
                    && r.ProductionBatchId == entity.ProductionBatchId
                    && r.ProcessGroupId == entity.ProcessGroupId
                    && r.SectionName == entity.SectionName
                    && r.ExecDate >= execDate && r.ExecDate < nextDate)
                .Select(r => new { r.EquipmentName, r.Operator })
                .ToListAsync();
            // 内存比较（EF 的 SQL NULL 语义下 null == null 不成立，与创建路径的内存口径不一致）
            var duplicated = sameDayCandidates.Any(r =>
                string.Equals(r.EquipmentName, entity.EquipmentName, StringComparison.Ordinal)
                && string.Equals(r.Operator, entity.Operator, StringComparison.Ordinal));
            if (duplicated)
            {
                var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
                throw new BusinessException(
                    $"工段「{SectionDisplayText(entity.SectionName, sectionNameMap)}」在该日期/设备/操作人下已存在记录，不能重复创建");
            }
        }

        // 编辑重量时校验：变形三工段按同生产模式合计 ≤ 有效投料重量 × 配置倍率；其它工段仍按单条 ≤ 有效原料重量
        if (request.Weight.HasValue && request.Weight > 0 && batch != null)
        {
            if (DeformationSections.Contains(entity.SectionName))
            {
                var limitBase = batch.CurrentValidWeight.HasValue
                    ? (decimal?)batch.CurrentValidWeight.Value
                    : batch.InputWeight;
                if (limitBase.HasValue)
                {
                    var deformationSectionNames = DeformationSections.ToList();
                    var existingWeight = await _context.ProductionRecords
                        .Where(r => r.ProductionBatchId == entity.ProductionBatchId
                                    && r.ProcessGroupId == entity.ProcessGroupId
                                    && r.Id != entity.Id
                                    && deformationSectionNames.Contains(r.SectionName))
                        .SumAsync(r => (decimal?)r.Weight) ?? 0m;
                    // 厂内虚拟发外只作位置标记，不参与变形工段重量基数（否则与生产记录重复计入）
                    var outsourcedWeight = await _context.SectionOutsources
                        .Where(o => o.ProductionBatchId == entity.ProductionBatchId
                                    && o.ProcessGroupId == entity.ProcessGroupId
                                    && deformationSectionNames.Contains(o.SectionName)
                                    && !o.IsInternal)
                        .SumAsync(o => (decimal?)o.SendWeight) ?? 0m;
                    var deformationWeightMaxRatio = await GetConfigAsync("ProductionThreshold", "DeformationWeightMaxRatio", 1.1m);
                    var limit = limitBase.Value * deformationWeightMaxRatio;
                    var totalWeight = existingWeight + outsourcedWeight + request.Weight.Value;
                    if (totalWeight > limit)
                        throw new BusinessException($"变形工段（冷轧/冷拔/其它变形）总生产重量({totalWeight})不能超过有效投料重量的{deformationWeightMaxRatio:0.##}倍({limit})");
                }
            }
            else if (entity.SectionName == SectionKeys.CutToLength)
            {
                // 与创建路径同口径：定尺总加工重量按「同批次+同生产模式」聚合（排除自身），不能大于有效原料重量
                var cutLimitBase = batch.CurrentValidWeight ?? batch.InputWeight;
                var existingCutWeight = await _context.ProductionRecords
                    .Where(r => r.ProductionBatchId == entity.ProductionBatchId
                                && r.ProcessGroupId == entity.ProcessGroupId
                                && r.Id != entity.Id
                                && r.SectionName == SectionKeys.CutToLength)
                    .SumAsync(r => (decimal?)r.Weight) ?? 0m;
                var totalCutWeight = existingCutWeight + request.Weight.Value;
                if (totalCutWeight > cutLimitBase)
                    throw new BusinessException($"定尺总加工重量({totalCutWeight})不能大于有效原料重量({cutLimitBase})");
            }
            else if (request.Weight > (batch.CurrentValidWeight ?? batch.InputWeight))
            {
                throw new BusinessException($"加工重量({request.Weight})不能大于有效原料重量({batch.CurrentValidWeight ?? batch.InputWeight})");
            }
        }
        entity.Weight = request.Weight ?? entity.Weight;
        if (batch != null)
        {
            var productStatus = CalculateProductStatus(entity.ProcessName, entity.ManufacturingSpec, batch.ManufacturingItem, batchProcessGroups, batch.Specification);
            entity.ProductStatus = productStatus;
        }

        // 定尺明细：null=本次不修改；非 null=整组替换（空集合=清空）
        if (request.CutLines != null)
        {
            if (entity.SectionName != SectionKeys.CutToLength && request.CutLines.Count > 0)
                throw new BusinessException("仅「定尺」工段可填写定尺切割明细");

            var lines = ValidateAndNormalizeCutLines(
                entity.SectionName, request.CutLines, batch?.WorkOrderNo ?? "",
                await _fixedLengthWorkOrderService.GetLengthsByWorkOrderNoAsync(batch?.WorkOrderNo ?? ""));

            entity.CutLines.Clear();
            foreach (var line in lines)
            {
                ApplyCutLineSnapshot(line, entity, batch);
                entity.CutLines.Add(line);
            }
            // 定尺父记录支数 = 各长度行切后支数合计
            entity.Quantity = lines.Sum(l => l.PostCutQuantity ?? 0);
        }

        entity.TagNo = request.TagNo ?? entity.TagNo;
        entity.PlantGrade = string.IsNullOrWhiteSpace(request.PlantGrade) ? entity.PlantGrade : request.PlantGrade;
        entity.Remark = request.Remark ?? entity.Remark;
        // 余料未切量：null=本次不修改；非定尺工段一律清空。纯标识文本，不影响任何判定
        entity.UncutRemainderRemark = entity.SectionName == SectionKeys.CutToLength
            ? (request.UncutRemainderRemark ?? entity.UncutRemainderRemark)
            : null;

        _context.ProductionRecords.Update(entity);
        await _context.SaveChangesAsync();

        // 操作日志：汇总本次实际变更的字段
        var updateChanges = new List<string>();
        if (oldExecDate != entity.ExecDate)
            updateChanges.Add($"执行日期: {oldExecDate:yyyy-MM-dd} → {entity.ExecDate:yyyy-MM-dd}");
        if (!string.Equals(oldEquipmentName, entity.EquipmentName, StringComparison.Ordinal))
            updateChanges.Add($"设备: {oldEquipmentName} → {entity.EquipmentName}");
        if (!string.Equals(oldOperator, entity.Operator, StringComparison.Ordinal))
            updateChanges.Add($"操作人: {oldOperator} → {entity.Operator}");
        if (!string.Equals(oldShift, entity.Shift, StringComparison.Ordinal))
            updateChanges.Add($"班次: {oldShift} → {entity.Shift}");
        if (oldQuantity != entity.Quantity)
            updateChanges.Add($"支数: {oldQuantity?.ToString() ?? "-"} → {entity.Quantity?.ToString() ?? "-"}");
        if (oldWeight != entity.Weight)
            updateChanges.Add($"重量: {oldWeight?.ToString("G29") ?? "-"} → {entity.Weight?.ToString("G29") ?? "-"}");
        if (!string.Equals(oldTagNo, entity.TagNo, StringComparison.Ordinal))
            updateChanges.Add($"标签号: {oldTagNo} → {entity.TagNo}");
        if (!string.Equals(oldPlantGrade, entity.PlantGrade, StringComparison.Ordinal))
            updateChanges.Add($"牌号: {oldPlantGrade} → {entity.PlantGrade}");
        if (!string.Equals(oldRemark, entity.Remark, StringComparison.Ordinal))
            updateChanges.Add($"备注: {oldRemark} → {entity.Remark}");
        if (!string.Equals(oldUncutRemainderRemark, entity.UncutRemainderRemark, StringComparison.Ordinal))
            updateChanges.Add($"余料未切量: {oldUncutRemainderRemark} → {entity.UncutRemainderRemark}");
        if (request.CutLines != null)
            updateChanges.Add($"定尺明细: 已更新（{entity.CutLines.Count} 行）");
        if (updateChanges.Count > 0)
            await LogOperationAsync(entity.Id, "变更",
                $"生产批号={entity.ProductionBatchNo}, 工段={SectionDisplayText(entity.SectionName, null)}, " + string.Join("; ", updateChanges),
                entity.ProductionBatchNo);

        // 定尺成品记录变更（改切后支数/成品长度等）→ 定尺联通视图聚合源，主动失效其列表缓存（2026-09-08）
        if (entity.SectionName == SectionKeys.CutToLength)
            _fixedLengthWorkOrderService.InvalidateCaches();

        await UpdateBatchTrackingFromRecordsAsync(entity.ProductionBatchId);
        await TryRefreshExecutionSummaryAsync(entity.ProductionBatchId);
        // 与删除路径同口径：批次完成状态/产能工量可能随记录变更，联动刷新用料计划总览
        await TryRefreshListSummaryAsync(entity.ProductionBatchId);

        var attachmentCount = await _context.ProductionRecordAttachments
            .CountAsync(a => a.ProductionRecordId == entity.Id);
        return ToRecordDto(entity, batch, attachmentCount);
    }

    /// <summary>
    /// 仅替换定尺切割明细（列表页子表弹窗专用）。
    /// 与整条更新分开的原因：UpdateProductionRecordAsync 会无条件覆盖 ExecDate 等父记录字段，
    /// 只传子表时会把它们写成默认值；同时避免误触发重量/实名校验。
    /// </summary>
    public async Task<ProductionRecordDto> UpdateCutLinesAsync(
        int id, List<SaveProductionRecordCutLineRequest> lines)
    {
        var entity = await _context.ProductionRecords
            .Include(r => r.CutLines)
            .FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new BusinessException("生产记录不存在");

        if (entity.SectionName != SectionKeys.CutToLength)
            throw new BusinessException("仅「定尺」工段可维护定尺切割明细");

        var batch = await _context.ProductionBatches.FindAsync(entity.ProductionBatchId);

        var normalized = ValidateAndNormalizeCutLines(
            entity.SectionName, lines, batch?.WorkOrderNo ?? "",
            await _fixedLengthWorkOrderService.GetLengthsByWorkOrderNoAsync(batch?.WorkOrderNo ?? ""));

        // 变更检测基准值（覆写前捕获）
        var oldLineCount = entity.CutLines.Count;
        var oldQuantity = entity.Quantity;

        entity.CutLines.Clear();
        foreach (var line in normalized)
        {
            ApplyCutLineSnapshot(line, entity, batch);
            entity.CutLines.Add(line);
        }
        // 定尺父记录支数 = 各长度行切后支数合计
        entity.Quantity = normalized.Sum(l => l.PostCutQuantity ?? 0);

        // 重量随切后支数按整数倍切分重算（与新建页 / 扫码报工同口径）：
        // 切前锚点由支数锚点解析器给出（目标为定尺本行，自动跳过自身累计）；
        // 切前信息不足时 SplitBranchWeight 返回 null，保持原重量不覆盖。
        var defaults = await GetInspectionDefaultsAsync(
            entity.ProductionBatchId, entity.ProcessGroupId, entity.SectionName);
        var split = WeightAutoFillHelper.SplitBranchWeight(
            entity.Quantity, defaults.SectionAnchorQuantity, defaults.SectionAnchorWeight);
        if (split.Weight.HasValue)
            entity.Weight = split.Weight;

        _context.ProductionRecords.Update(entity);
        await _context.SaveChangesAsync();

        await LogOperationAsync(entity.Id, "变更",
            $"生产批号={entity.ProductionBatchNo}, 工段={SectionDisplayText(entity.SectionName, null)}, 定尺明细: {oldLineCount} 行 → {entity.CutLines.Count} 行, 支数: {oldQuantity?.ToString() ?? "-"} → {entity.Quantity?.ToString() ?? "-"}",
            entity.ProductionBatchNo);

        // 定尺成品记录变更 → 定尺联通视图聚合源，主动失效其列表缓存
        _fixedLengthWorkOrderService.InvalidateCaches();
        _cache.Remove(CacheKeys.ProductionRecordCutLineFilterContexts);

        await UpdateBatchTrackingFromRecordsAsync(entity.ProductionBatchId);
        await TryRefreshExecutionSummaryAsync(entity.ProductionBatchId);
        // 与删除路径同口径：批次完成状态/产能工量可能随记录变更，联动刷新用料计划总览
        await TryRefreshListSummaryAsync(entity.ProductionBatchId);

        var attachmentCount = await _context.ProductionRecordAttachments
            .CountAsync(a => a.ProductionRecordId == entity.Id);
        return ToRecordDto(entity, batch, attachmentCount);
    }

    /// <summary>
    /// 取工单定尺长度集合（升序）。前端提交前做定尺长度归属工单判定用。
    /// 空集合 = 工单非定尺或定尺明细缺失。
    /// </summary>
    public async Task<List<decimal>> GetWorkOrderFixedLengthsAsync(string workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo)) return new List<decimal>();
        var lengths = await _fixedLengthWorkOrderService.GetLengthsByWorkOrderNoAsync(workOrderNo);
        return lengths.OrderBy(x => x).ToList();
    }

    public async Task DeleteProductionRecordAsync(int id)
    {
        var entity = await _context.ProductionRecords.FindAsync(id)
            ?? throw new BusinessException("生产记录不存在");

        var batchId = entity.ProductionBatchId;
        var wasCut = entity.SectionName == SectionKeys.CutToLength;
        _context.ProductionRecords.Remove(entity);
        await _context.SaveChangesAsync();

        await LogOperationAsync(id, "删除",
            $"生产批号={entity.ProductionBatchNo}, 工段={SectionDisplayText(entity.SectionName, null)}, 生产模式={entity.ProcessName}, 操作人={entity.Operator}, 执行日期={entity.ExecDate:yyyy-MM-dd}, 支数={entity.Quantity?.ToString() ?? "-"}, 重量={entity.Weight?.ToString("G29") ?? "-"}kg",
            entity.ProductionBatchNo);

        // 定尺成品记录删除 → 定尺联通视图聚合源，主动失效其列表缓存（2026-09-08 缓存新鲜度治理）
        if (wasCut)
        {
            _fixedLengthWorkOrderService.InvalidateCaches();
            _cache.Remove(CacheKeys.ProductionRecordCutLineFilterContexts);
        }

        await UpdateBatchTrackingFromRecordsAsync(batchId);
        await TryRefreshExecutionSummaryAsync(batchId);
        await TryRefreshListSummaryAsync(batchId);
    }

    /// <summary>
    /// 生产记录「加工重量」自动填充取数。
    /// <para>
    /// 2026-11-06 改版：生产过程与检验过程均不称重，唯一真实重量来源是仓库入库与「轧拉坯称重」。
    /// 该批次该生产模式的轧拉坯称重记录（人工点支数 + 整包称重）对**本模式内全部工段**下发，
    /// 前端一律「有称重取称重、无称重取理论」；无称重记录时按理论推算：
    /// 支数 = 批次现有效支数 × 本模式之前各模式断切倍率累乘，
    /// 重量 = 批次现有效原料重量按加工损耗率递减到本道次。
    /// </para>
    /// </summary>
    public async Task<ProductionRecordInspectionDefaultsDto> GetInspectionDefaultsAsync(
        int productionBatchId, int processGroupId, string? sectionName = null)
    {
        var batch = await _context.ProductionBatches.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == productionBatchId)
            ?? throw new BusinessException("批次不存在");

        // 理论重量递减口径需要生产模式全字段（工段非空判定），故整批加载
        var processGroups = await _context.ProcessGroups.AsNoTracking()
            .Where(p => p.ProductionBatchId == productionBatchId)
            .ToListAsync();

        var processGroup = processGroups.FirstOrDefault(p => p.Id == processGroupId)
            ?? throw new BusinessException("生产模式不存在");

        // 理论重量：第 1 道 = 现有效原料重量，第 i 道 = W₀ × (1 − (i − 1) × r)
        int? theoreticalSectionWeight = null;
        if (batch.CurrentValidWeight.HasValue)
        {
            var groupDiscountRate = await GetConfigAsync("ProcessingDiscount", "GroupDiscountRate", 0.025m);
            var discountSteps = ProcessDiscountCalculator.Compute(
                processGroups, batch.CurrentValidWeight.Value, groupDiscountRate);
            theoreticalSectionWeight = discountSteps
                .FirstOrDefault(s => s.ProcessGroupId == processGroupId)?.TheoreticalWeight;
        }

        // 理论投入支数 = 批次现有效支数 × 本生产模式之前各生产模式的断切倍率累乘（断切倍率空 = 1）
        // 有效道次口径与 ProcessDiscountCalculator 一致：排除在制检、排除工段全空
        int? theoreticalSectionQuantity = batch.CurrentValidQty.HasValue
            ? ProcessDiscountCalculator.ComputeTheoreticalQuantity(
                processGroups, processGroup, batch.CurrentValidQty.Value)
            : null;

        // 轧拉坯称重（该批次 + 该生产模式；跨天可多次，取最近一次，与委外自动填充口径一致）
        var weighing = await _context.BatchWeighings.AsNoTracking()
            .Where(w => w.ProductionBatchId == productionBatchId && w.ProcessGroupId == processGroupId)
            .OrderByDescending(w => w.WeighDate)
            .ThenByDescending(w => w.Id)
            .Select(w => new { w.Quantity, w.Weight, w.WeighDate })
            .FirstOrDefaultAsync();

        // ===== 支数锚点（2026-12-13，2026-12-14 增补过程检流转支数）：投料 / 称重 / 断切 / 定尺 / 流转 =====
        // 读取全批生产记录、全批称重与全批检验记录，交给统一解析器；无实测锚点时才回落理论推算。
        int? sectionAutoQuantity = null;
        decimal? sectionAutoWeight = null;
        decimal? sectionAutoUnitWeight = null;
        int? sectionAnchorQuantity = null;
        decimal? sectionAnchorWeight = null;
        decimal? suggestedUnitWeight = null;
        string? sectionAutoSource = null;
        var isTheoreticalFallback = false;

        if (!string.IsNullOrWhiteSpace(sectionName))
        {
            var isTargetBranch = QuantityAnchorResolver.IsQuantityChangeSection(sectionName);

            var records = await _context.ProductionRecords.AsNoTracking()
                .Where(r => r.ProductionBatchId == productionBatchId)
                .ToListAsync();
            var weighings = await _context.BatchWeighings.AsNoTracking()
                .Where(w => w.ProductionBatchId == productionBatchId)
                .ToListAsync();
            var inspections = await _context.QualityInspectionRecords.AsNoTracking()
                .Where(q => q.ProductionBatchId == productionBatchId)
                .ToListAsync();

            var anchor = QuantityAnchorResolver.Resolve(
                batch, processGroups, records, weighings, processGroupId, sectionName,
                inspections: inspections);

            // 投料锚点是批次「原始投料」，未经前序工序损耗 / 断切倍率；
            // 本道次的实际入口量应投影为本道次理论值（支数按前序断切倍率累乘、重量按损耗率递减）。
            // 称重 / 断切 / 定尺 为实测锚点，原样使用。
            var anchorQuantity = anchor.Quantity;
            var anchorWeight = anchor.Weight;
            var anchorUnitWeight = anchor.UnitWeight;
            if (anchor.HasAnchor
                && string.Equals(anchor.Source, QuantityAnchorResolver.SourceInput, StringComparison.Ordinal)
                && theoreticalSectionQuantity is > 0
                && theoreticalSectionWeight.HasValue)
            {
                anchorQuantity = theoreticalSectionQuantity;
                anchorWeight = theoreticalSectionWeight;
                anchorUnitWeight = anchorWeight.Value / anchorQuantity.Value;
            }

            suggestedUnitWeight = QuantityAnchorResolver.ResolveSuggestedUnitWeight(batch, anchorUnitWeight);

            if (anchor.HasAnchor)
            {
                sectionAnchorQuantity = anchorQuantity;
                sectionAnchorWeight = anchorWeight;
                sectionAutoQuantity = isTargetBranch
                    ? QuantityAnchorResolver.SuggestBranchQuantity(anchorQuantity, processGroup)
                    : anchorQuantity;
                sectionAutoSource = anchor.Source;

                if (isTargetBranch)
                {
                    // 断切/定尺：整数倍切分，切后单支重 = 切前单支重 ÷ N，重量随支数下降（切损不入批次重量）
                    var split = WeightAutoFillHelper.SplitBranchWeight(
                        sectionAutoQuantity, anchorQuantity, anchorWeight);
                    sectionAutoWeight = split.Weight ?? anchorWeight;
                    sectionAutoUnitWeight = split.UnitWeight ?? anchorUnitWeight;
                }
                else
                {
                    sectionAutoWeight = anchorWeight;
                    sectionAutoUnitWeight = anchorUnitWeight;
                }
            }
            else
            {
                // 无实测锚点：按理论兜底，并提示用户核对
                isTheoreticalFallback = true;
                sectionAutoSource = "理论";

                sectionAnchorQuantity = theoreticalSectionQuantity;
                sectionAnchorWeight = theoreticalSectionWeight;

                var baseQty = theoreticalSectionQuantity;
                if (isTargetBranch && baseQty is > 0)
                    baseQty = QuantityAnchorResolver.SuggestBranchQuantity(baseQty, processGroup);
                sectionAutoQuantity = baseQty;

                if (isTargetBranch)
                {
                    var split = WeightAutoFillHelper.SplitBranchWeight(
                        sectionAutoQuantity, theoreticalSectionQuantity, theoreticalSectionWeight);
                    sectionAutoWeight = split.Weight ?? theoreticalSectionWeight;
                }
                else
                {
                    sectionAutoWeight = theoreticalSectionWeight;
                }

                if (sectionAutoQuantity is > 0 && sectionAutoWeight.HasValue)
                    sectionAutoUnitWeight = sectionAutoWeight / sectionAutoQuantity;
                if (suggestedUnitWeight == null)
                    suggestedUnitWeight = QuantityAnchorResolver.ResolveSuggestedUnitWeight(batch, sectionAutoUnitWeight);
            }
        }

        return new ProductionRecordInspectionDefaultsDto
        {
            BatchCurrentValidWeight = batch.CurrentValidWeight,
            TheoreticalSectionWeight = theoreticalSectionWeight,
            TheoreticalSectionQuantity = theoreticalSectionQuantity,
            WeighingQuantity = weighing?.Quantity,
            WeighingWeight = weighing?.Weight,
            WeighingDate = weighing?.WeighDate,
            SectionAutoQuantity = sectionAutoQuantity,
            SectionAutoWeight = sectionAutoWeight,
            SectionAutoUnitWeight = sectionAutoUnitWeight,
            SectionAnchorQuantity = sectionAnchorQuantity,
            SectionAnchorWeight = sectionAnchorWeight,
            SuggestedUnitWeight = suggestedUnitWeight,
            SectionAutoSource = sectionAutoSource,
            IsTheoreticalFallback = isTheoreticalFallback,
            BatchInputQuantity = batch.InputQuantity,
            BatchInputWeight = batch.InputWeight,
            ProductionRatio = batch.ProductionRatio
        };
    }

    /// <summary>
    /// 刷新用料计划总览（WorkOrderListSummary）：生产记录删除经批次状态重算
    /// （Completed 判定）影响产能工量 completedOutput，须联动刷新
    /// </summary>
    private async Task TryRefreshListSummaryAsync(int batchId)
    {
        if (_listSummaryService == null) return;
        try
        {
            var salesOrderNo = await _context.ProductionBatches.AsNoTracking()
                .Where(b => b.Id == batchId)
                .Select(b => b.SalesOrderNo)
                .FirstOrDefaultAsync();
            if (!string.IsNullOrWhiteSpace(salesOrderNo))
                await _listSummaryService.RefreshBySalesOrderAsync(salesOrderNo);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "用料计划总览刷新失败（不影响主流程）: BatchId={BatchId}", batchId);
        }
    }

    // ========== 批次跟踪字段刷新 ==========

    public async Task RefreshBatchTrackingFieldsAsync(int batchId)
    {
        await UpdateBatchTrackingFromRecordsAsync(batchId);
        await TryRefreshExecutionSummaryAsync(batchId);
    }

    public async Task BatchUpdateBatchTrackingAsync(ICollection<int> batchIds)
    {
        if (batchIds.Count == 0) return;

        // 分片处理：防止单条 SQL 的 IN 参数超过 SQL Server 2100 参数上限（一键修复等全量场景）
        // 强制完成分支内部已分片，此处对活跃批次主路径统一兜底；正常单批次/小批量走单片路径行为不变
        foreach (var chunk in batchIds.Chunk(1000))
        {
            await BatchUpdateTrackingFromRecordsAsync(chunk);
            await TryRefreshExecutionSummaryByBatchIdsAsync(chunk);
        }
    }

    // ========== 批次跟踪可视化 ==========

    public async Task<BatchTrackingVisualDto> GetTrackingVisualAsync(int batchId)
    {
        var groupDiscountRate = await GetConfigAsync("ProcessingDiscount", "GroupDiscountRate", 0.025m);
        // 变形三工段（冷轧/冷拔/其它变形）完工数量比率，与批次跟踪字段刷新同源
        var coldRollCompleteRatio = await GetConfigAsync("ProductionThreshold", "ColdRollCompleteRatio", 0.95m);

        // 1. 加载批次 + ProcessGroups
        var batch = await _context.ProductionBatches
            .Include(b => b.ProcessGroups.OrderBy(pg => pg.SequenceNumber))
            .FirstOrDefaultAsync(b => b.Id == batchId)
            ?? throw new BusinessException("批次不存在");

        // 2. 加载所有生产记录
        var allRecords = await _context.ProductionRecords
            .Where(r => r.ProductionBatchId == batchId)
            .OrderBy(r => r.SequenceNumber)
            .ThenBy(r => r.ExecDate)
            .ToListAsync();

        // 3. 加载所有工段委外（含回收统计）
        var allOutsources = await _context.SectionOutsources
            .Where(s => s.ProductionBatchId == batchId)
            .Select(s => new
            {
                s.Id,
                s.ProcessGroupId,
                s.SectionName,
                s.SequenceNumber,
                s.ProcessName,
                s.EndProcessGroupId,
                s.EndSectionName,
                s.OutsourceVendor,
                s.SendOutDate,
                s.SendQuantity,
                s.SendWeight,
                s.Status,
                s.IsInternal,
                // ⚠️ 正常回收口径：只计 Recovery（不含未加工退回 Unprocessed），2026-09-06 拍板
                RecoveryQuantitySum = s.OutsourceRecoveries.Sum(r => r.RecoveryQuantity ?? 0),
                RecoveryWeightSum = s.OutsourceRecoveries.Sum(r => r.RecoveryWeight ?? 0),
                // 进度口径：已加工回收 + 未加工退回，与委外状态机（Recovered 判据）同源
                ReturnedWeightSum = s.OutsourceRecoveries.Sum(r => (r.RecoveryWeight ?? 0) + (r.UnprocessedWeight ?? 0)),
                MaxRecoveryDate = s.OutsourceRecoveries.Max(r => (DateTime?)r.RecoveryDate)
            })
            .ToListAsync();

        // 3b. 加载全部检验记录（过程 + 成品）：进度可视化与批次跟踪同口径，
        // 检验项已与生产工段并级，任一检验记录都代表该工位已执行
        var allInspections = await _context.QualityInspectionRecords
            .Where(p => p.ProductionBatchId == batchId)
            .ToListAsync();

        // 3d. 加载仓库入库记录（主生产批号 或 附加生产批号命中，物料类型在内存中动态判定）
        var currentBatchNo = batch.ProductionBatchNo;
        var additionalBatchMarker = $",{currentBatchNo}:";
        var inventoryBatches = await _context.InventoryBatches
            .Include(ib => ib.Warehouse)
            .Where(ib => ib.ProductionBatchNo == currentBatchNo
                      || (ib.AdditionalBatchEntries != null && ib.AdditionalBatchEntries.Contains(additionalBatchMarker)))
            .OrderByDescending(ib => ib.InboundDate)
            .ToListAsync();

        // 3e. 加载成品包装记录 → 该批次的最早包装日期（主批号或附加批次命中）
        // 2026-11-15：「包装入库」工段的数据源 = 成品包装记录，只取日期，不取支数/重量
        var (earliestPackagingDate, _) = await GetPackagingDatesAsync(currentBatchNo);

        // 3f. 加载轧拉坯称重记录 → 按称重记录的「生产模式」归组，每个生产模式只取最近一次
        //     归属口径（2026-12-09 用户拍板）：看「轧拉坯称重」页的「生产模式」= WeighProcessName
        //     （称重时刚完成的模式快照），而不是记录 FK ProcessGroupId（= 下生产模式），两者不同。
        //     跨天允许多次过磅，取最近一次（WeighDate 降序、同日 Id 降序）；
        //     同名模式存在多个道次时，WeighProcessSpec 与 ManufacturingSpec 一致者优先。
        //     历史数据 WeighProcessName 为空 → 回退按 ProcessGroupId 归属，避免称重信息整体消失。
        var weighings = await _context.BatchWeighings
            .AsNoTracking()
            .Where(w => w.ProductionBatchId == batchId)
            .ToListAsync();
        var weighingsByModeName = weighings
            .Where(w => !string.IsNullOrWhiteSpace(w.WeighProcessName))
            .GroupBy(w => w.WeighProcessName!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(w => w.WeighDate).ThenByDescending(w => w.Id).ToList(),
                StringComparer.OrdinalIgnoreCase);
        var legacyWeighingByGroupId = weighings
            .Where(w => string.IsNullOrWhiteSpace(w.WeighProcessName))
            .GroupBy(w => w.ProcessGroupId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(w => w.WeighDate).ThenByDescending(w => w.Id).First());

        // 3g. 炉号化学成分（2026-12-16）：按批次投料炉号（SourceHeatNo）取质量上下文最新一条
        //     第1行 = 炉号登记（FurnaceRegistration，牌号按登记牌号 RegisteredGrade）；
        //     第2行 = 化学检验（ChemicalAnalysis，无记录时返回 null → 前端隐藏第2行）
        var relatedHeatNo = batch.SourceHeatNo?.Trim();
        HeatChemicalRowDto? heatRegistration = null;
        HeatChemicalRowDto? heatChemicalAnalysis = null;
        if (!string.IsNullOrWhiteSpace(relatedHeatNo))
        {
            var furnaceReg = await _context.FurnaceRegistrations
                .AsNoTracking()
                .Where(f => f.FurnaceNumber == relatedHeatNo)
                .OrderByDescending(f => f.IncomingDate).ThenByDescending(f => f.Id)
                .FirstOrDefaultAsync();
            heatRegistration = furnaceReg == null
                ? new HeatChemicalRowDto { HeatNo = relatedHeatNo }
                : new HeatChemicalRowDto
                {
                    HeatNo = furnaceReg.FurnaceNumber,
                    Grade = furnaceReg.RegisteredGrade,
                    Date = furnaceReg.IncomingDate,
                    UnitOrInspector = furnaceReg.RawMaterialUnit,
                    C = furnaceReg.Carbon,
                    Si = furnaceReg.Silicon,
                    Mn = furnaceReg.Manganese,
                    P = furnaceReg.Phosphorus,
                    S = furnaceReg.Sulfur,
                    Ni = furnaceReg.Nickel,
                    Cr = furnaceReg.Chromium,
                    Mo = furnaceReg.Molybdenum,
                    Cu = furnaceReg.Copper,
                    N = furnaceReg.Nitrogen,
                    Nb = furnaceReg.Niobium,
                    Ti = furnaceReg.Titanium,
                    Fe = furnaceReg.Iron,
                    Al = furnaceReg.Aluminum,
                    W = furnaceReg.Tungsten,
                    V = furnaceReg.Vanadium
                };

            var chemAnalysis = await _context.ChemicalAnalyses
                .AsNoTracking()
                .Where(c => c.FurnaceNo == relatedHeatNo)
                .OrderByDescending(c => c.AnalysisDate).ThenByDescending(c => c.Id)
                .FirstOrDefaultAsync();
            if (chemAnalysis != null)
            {
                heatChemicalAnalysis = new HeatChemicalRowDto
                {
                    HeatNo = chemAnalysis.FurnaceNo,
                    Grade = chemAnalysis.Grade,
                    Date = chemAnalysis.AnalysisDate,
                    UnitOrInspector = chemAnalysis.Analyst,
                    C = chemAnalysis.C,
                    Si = chemAnalysis.Si,
                    Mn = chemAnalysis.Mn,
                    P = chemAnalysis.P,
                    S = chemAnalysis.S,
                    Ni = chemAnalysis.Ni,
                    Cr = chemAnalysis.Cr,
                    Mo = chemAnalysis.Mo,
                    Cu = chemAnalysis.Cu,
                    N = chemAnalysis.N,
                    Nb = chemAnalysis.Nb,
                    Ti = chemAnalysis.Ti,
                    Fe = chemAnalysis.Fe,
                    Al = chemAnalysis.Al,
                    W = chemAnalysis.W,
                    V = chemAnalysis.V
                };
            }
        }

        // 3h. 批次理化检测（2026-12-16）：按生产批号取质量上下文 8 类检验，无记录的分属块不加入列表
        //     室温拉伸/硬度/压扁：仅取试样编号=1 的最新一条（用户指定）；
        //     扩口/晶粒度/金相/晶间腐蚀/点腐蚀：取该批次最新一条（检验日期降序、同日 Id 降序）
        var labTests = new List<LabTestBlockDto>();
        var labBatchNo = batch.ProductionBatchNo;
        {
            var tensileTest = await _context.TensileTests
                .AsNoTracking()
                .Where(t => t.ProductionBatchNo == labBatchNo && t.SampleNo == 1)
                .OrderByDescending(t => t.InspectionDate).ThenByDescending(t => t.Id)
                .FirstOrDefaultAsync();
            if (tensileTest != null)
            {
                labTests.Add(new LabTestBlockDto
                {
                    Title = "室温拉伸",
                    Date = FmtLabDate(tensileTest.InspectionDate),
                    Inspector = FmtLabText(tensileTest.Inspector),
                    Fields = new List<LabTestFieldDto>
                    {
                        new() { Label = "抗拉强度(MPa)", Value = FmtLabDecimal(tensileTest.TensileStrength) },
                        new() { Label = "屈服强度Rp0.2", Value = FmtLabDecimal(tensileTest.YieldStrengthRp02) },
                        new() { Label = "屈服强度Rp1", Value = FmtLabDecimal(tensileTest.YieldStrengthRp1) },
                        new() { Label = "延伸率(%)", Value = FmtLabDecimal(tensileTest.Elongation) }
                    }
                });
            }

            var hardnessTest = await _context.HardnessTests
                .AsNoTracking()
                .Where(h => h.ProductionBatchNo == labBatchNo && h.SampleNo == 1)
                .OrderByDescending(h => h.InspectionDate).ThenByDescending(h => h.Id)
                .FirstOrDefaultAsync();
            if (hardnessTest != null)
            {
                labTests.Add(new LabTestBlockDto
                {
                    Title = "硬度",
                    Date = FmtLabDate(hardnessTest.InspectionDate),
                    Inspector = FmtLabText(hardnessTest.Inspector),
                    Fields = new List<LabTestFieldDto>
                    {
                        new() { Label = "硬度模式", Value = FmtLabText(hardnessTest.HardnessMode) },
                        new() { Label = "硬度测定值", Value = FmtLabText(hardnessTest.HardnessValue) }
                    }
                });
            }

            var flatteningTest = await _context.FlatteningTests
                .AsNoTracking()
                .Where(f => f.ProductionBatchNo == labBatchNo && f.SampleNo == 1)
                .OrderByDescending(f => f.InspectionDate).ThenByDescending(f => f.Id)
                .FirstOrDefaultAsync();
            if (flatteningTest != null)
            {
                labTests.Add(new LabTestBlockDto
                {
                    Title = "压扁",
                    Date = FmtLabDate(flatteningTest.InspectionDate),
                    Inspector = FmtLabText(flatteningTest.Inspector),
                    Fields = new List<LabTestFieldDto>
                    {
                        new() { Label = "压后间距", Value = FmtLabDecimal(flatteningTest.FlatteningGap) }
                    }
                });
            }

            var flaringTest = await _context.FlaringTests
                .AsNoTracking()
                .Where(f => f.ProductionBatchNo == labBatchNo)
                .OrderByDescending(f => f.InspectionDate).ThenByDescending(f => f.Id)
                .FirstOrDefaultAsync();
            if (flaringTest != null)
            {
                labTests.Add(new LabTestBlockDto
                {
                    Title = "扩口",
                    Date = FmtLabDate(flaringTest.InspectionDate),
                    Inspector = FmtLabText(flaringTest.Inspector),
                    Fields = new List<LabTestFieldDto>
                    {
                        new() { Label = "扩后外径", Value = FmtLabDecimal(flaringTest.FlaredDiameter) },
                        new() { Label = "扩口率(%)", Value = FmtLabDecimal(flaringTest.FlaringRate) }
                    }
                });
            }

            var grainSizeTest = await _context.GrainSizeTests
                .AsNoTracking()
                .Where(g => g.ProductionBatchNo == labBatchNo)
                .OrderByDescending(g => g.InspectionDate).ThenByDescending(g => g.Id)
                .FirstOrDefaultAsync();
            if (grainSizeTest != null)
            {
                labTests.Add(new LabTestBlockDto
                {
                    Title = "晶粒度",
                    Date = FmtLabDate(grainSizeTest.InspectionDate),
                    Inspector = FmtLabText(grainSizeTest.Inspector),
                    Fields = new List<LabTestFieldDto>
                    {
                        new() { Label = "级别", Value = FmtLabText(grainSizeTest.GrainSizeGrade) }
                    }
                });
            }

            var metallographicTest = await _context.MetallographicTests
                .AsNoTracking()
                .Where(m => m.ProductionBatchNo == labBatchNo)
                .OrderByDescending(m => m.InspectionDate).ThenByDescending(m => m.Id)
                .FirstOrDefaultAsync();
            if (metallographicTest != null)
            {
                labTests.Add(new LabTestBlockDto
                {
                    Title = "金相",
                    Date = FmtLabDate(metallographicTest.InspectionDate),
                    Inspector = FmtLabText(metallographicTest.Inspector),
                    Fields = new List<LabTestFieldDto>
                    {
                        new() { Label = "铁素体含量(%)", Value = FmtLabDecimal(metallographicTest.FerriteContent) }
                    }
                });
            }

            var intergranularTest = await _context.IntergranularCorrosionTests
                .AsNoTracking()
                .Where(i => i.ProductionBatchNo == labBatchNo)
                .OrderByDescending(i => i.InspectionDate).ThenByDescending(i => i.Id)
                .FirstOrDefaultAsync();
            if (intergranularTest != null)
            {
                labTests.Add(new LabTestBlockDto
                {
                    Title = "晶间腐蚀",
                    Date = FmtLabDate(intergranularTest.InspectionDate),
                    Inspector = FmtLabText(intergranularTest.Inspector),
                    Fields = new List<LabTestFieldDto>
                    {
                        new() { Label = "试样弯曲", Value = FmtLabText(intergranularTest.BendDegree) },
                        new() { Label = "观察倍数", Value = FmtLabText(intergranularTest.Magnification) }
                    }
                });
            }

            var pittingTest = await _context.PittingCorrosionTests
                .AsNoTracking()
                .Where(p => p.ProductionBatchNo == labBatchNo)
                .OrderByDescending(p => p.InspectionDate).ThenByDescending(p => p.Id)
                .FirstOrDefaultAsync();
            if (pittingTest != null)
            {
                labTests.Add(new LabTestBlockDto
                {
                    Title = "点腐蚀",
                    Date = FmtLabDate(pittingTest.InspectionDate),
                    Inspector = FmtLabText(pittingTest.Inspector),
                    Fields = new List<LabTestFieldDto>
                    {
                        new() { Label = "腐蚀率", Value = FmtLabDecimal(pittingTest.CorrosionRate) },
                        new() { Label = "腐蚀孔深", Value = FmtLabDecimal(pittingTest.MaxPitDepth) }
                    }
                });
            }
        }

        // 4. 构建查询字典
        var recordByKey = allRecords
            .GroupBy(r => (r.ProcessGroupId, r.SectionName))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.ExecDate).First());

        // 生产模式内部工段序号各自从 1 开始，跨模式比较一律换算为「全局工位号」——
        // 须早于委外区间命中构建（多工段委外按全局工位号展开到区间内每个工位）
        var globalSeqMap = batch.ProcessGroups.BuildGlobalSectionSequenceMap();

        // 委外区间覆盖映射：一条委外记录覆盖其起止区间内的全部工位；
        // 同一工位可能被多家单位分包（V5.117/V5.118），一律取发出日期最新的一条（同日按 Id 降序）
        var outsourceCoverByKey = allOutsources
            .Select(o => new
            {
                Os = o,
                Keys = globalSeqMap.EnumerateSectionRange(o.ProcessGroupId, o.SectionName, o.EndProcessGroupId, o.EndSectionName)
            })
            .SelectMany(x => x.Keys.Select(k => new { Key = k, x.Os }))
            .GroupBy(x => x.Key)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(x => x.Os.SendOutDate).ThenByDescending(x => x.Os.Id).First().Os);
        var outsourceByKey = outsourceCoverByKey;

        // 变形三工段完工判定专用：该工位被区间覆盖的「全部」委外正常回收重量之和（不做「取最新一条」），
        // 与写库路径 BatchUpdateTrackingFromRecordsAsync 同口径（2026-11-20 用户拍板）
        var outsourceRecoverySumByKey = allOutsources
            .Select(o => new
            {
                Keys = globalSeqMap.EnumerateSectionRange(o.ProcessGroupId, o.SectionName, o.EndProcessGroupId, o.EndSectionName),
                o.RecoveryWeightSum
            })
            .SelectMany(x => x.Keys.Select(k => new { Key = k, x.RecoveryWeightSum }))
            .GroupBy(x => x.Key)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.RecoveryWeightSum));

        // 4b. 过程检验查询字典
        // 2026-11-02：存量记录 SectionName 可能是老枚举名（VisualInspection）→ 归一为工段 Key 再与格子配对
        var inspectionByKey = allInspections
            .GroupBy(p => (p.ProcessGroupId, InspectionItemDefs.ToSectionKey(p.SectionName)!))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.InspectionDate).First());

        // 4c. 去油/酸洗行已并入生产记录（allRecords），按生产模式+工段取最新一条即可

        // 5. 构建所有工段的完成状态（globalSeqMap 已在第 4 步构建）
        var maxRecordSeq = allRecords.Count > 0
            ? allRecords.Max(r => globalSeqMap.GetGlobalSectionSequence(r.ProcessGroupId, r.SectionName) ?? -1)
            : -1;
        // 委外执行到「截止加工工段」：多工段区间按截止工位的全局序号计入执行进度
        var maxOutsourceSeq = allOutsources.Count > 0
            ? allOutsources.Max(s => globalSeqMap.GetGlobalSectionSequence(s.EndProcessGroupId, s.EndSectionName) ?? -1)
            : -1;
        var maxInspectionSeq = allInspections.Count > 0
            ? allInspections.Max(p => globalSeqMap.GetGlobalSectionSequence(p.ProcessGroupId ?? 0, p.SectionName) ?? -1)
            : -1;
        // 成品包装：批次生产模式含「包装」工段且有包装记录时，该工位计入执行进度
        var packingSection = earliestPackagingDate.HasValue ? FindPackingSection(batch, globalSeqMap) : null;
        var maxPackingSeq = packingSection?.Sequence ?? -1;
        var currentMaxSeq = Math.Max(
            Math.Max(Math.Max(maxRecordSeq, maxOutsourceSeq), maxInspectionSeq), maxPackingSeq);

        // 普通入库完成判定（规格 ≡ 批次成品规格 + 进度收尾，2026-11-29 口径；无质量档门禁，报废也认）
        // 对外加工批次只认受托加工库台账（EntrustedInventoryBatch），普通入库台账不参与判定
        var warehouseInboundCompletes = !WarehouseCompletionHelper.IsEntrustedProcessing(batch)
            && WarehouseCompletionHelper.IsWarehouseInboundCompletesBatch(
                batch, currentMaxSeq, inventoryBatches.Select(ib => ib.Specification));

        var totalSectionCount = 0;
        var completedSectionCount = 0;
        var allSectionDtos = new List<SectionVisualDto>();

        var processGroupDtos = new List<ProcessGroupVisualDto>();

        foreach (var pg in batch.ProcessGroups.OrderBy(pg => pg.SequenceNumber))
        {
            var sections = GetSectionsFromProcessGroup(pg);
            if (sections.Count == 0) continue;

            var groupSectionDtos = new List<SectionVisualDto>();
            var groupCompleted = 0;

            foreach (var (sectionName, seq) in sections)
            {
                // 记录/委外/检验/入缸的 SectionName 存英文 Key；显示名（中文）先归一为 Key 再匹配
                var key = (pg.Id, SectionKeys.ToKey(sectionName)!);
                var hasRecord = recordByKey.TryGetValue(key, out var record);
                var hasOutsource = outsourceByKey.TryGetValue(key, out var outsource);
                var hasInspection = inspectionByKey.TryGetValue(key, out var insp);

                // 2026-12-16：厂内虚拟发外（IsInternal）与生产/检验记录不再互斥；
                // 已有该工段生产记录或检验记录时，卡片按记录形态显示、不再显示「委外」，
                // 仅无记录时作为「当前位置」标记显示。
                var hideInternalOutsource = hasOutsource && outsource!.IsInternal
                    && (hasRecord || hasInspection);

                // 仓库入库匹配：该工段为"入库"且入库规格≡批次成品规格、批次进度已进入收尾（2026-11-29 口径）
                var hasWarehouse = sectionName == SectionDefs.Warehouse && warehouseInboundCompletes;

                // 成品包装：「包装入库」工段的数据源 = 成品包装记录（只取最早包装日期，无支数/重量）
                var hasPacking = sectionName == SectionDefs.Packing && earliestPackagingDate.HasValue;

                // 跨生产模式比较用全局工位号（组内序号各自从 1 开始，不能直接比）
                var globalSeq = globalSeqMap.GetGlobalSectionSequence(pg.Id, sectionName) ?? seq;

                // 确定状态
                // 2026-11-03：冷轧/冷拔/其它变形（变形三工段）完工有数量要求——生产记录重量 + 纯合格回收重量
                // ≥ 支数锚点基准重量 × ColdRollCompleteRatio 才算完工（2026-12-14 由「有效投料重量」改为支数锚点）；
                // 仅有记录但未达标显示「进行中」，避免「刚报工就显示已完成」。
                var sectionKeyForStatus = SectionKeys.ToKey(sectionName);
                var isDeformation = IsDeformationSection(sectionKeyForStatus);
                var deformationCompleted = true;
                if (isDeformation && hasRecord)
                {
                    var producedWeight = allRecords
                        .Where(r => r.ProcessGroupId == pg.Id && r.SectionName == sectionKeyForStatus)
                        .Sum(r => r.Weight ?? 0);
                    // 委外回收按区间覆盖全累加：该工位落在区间内的所有委外记录，其正常回收重量全部计入
                    var recoveredWeight = outsourceRecoverySumByKey.GetValueOrDefault(key, 0m);
                    // 2026-12-14：完工基准重量改用「支数锚点」（投料/称重/断切/定尺/流转，与自动回填同源），
                    // 无有效锚点时回退 批次有效重量/投料重量。原口径固定用有效投料重量，
                    // 轧拉坯称重实测低于理论投料时会把已做完的工段误判为「进行中」。
                    var baseWeight = ResolveDeformationBaseWeight(batch, pg.Id, sectionKeyForStatus,
                        allRecords, weighings, allInspections);
                    var thresholdWeight = baseWeight * coldRollCompleteRatio;
                    deformationCompleted = producedWeight + recoveredWeight >= thresholdWeight;
                }

                SectionStatus sectionStatus;
                if (hasRecord)
                    sectionStatus = deformationCompleted ? SectionStatus.Completed : SectionStatus.InProgress;
                else if (hasInspection)
                    sectionStatus = SectionStatus.Completed;
                else if (hasWarehouse)
                    sectionStatus = SectionStatus.Completed;
                else if (hasPacking)
                    sectionStatus = SectionStatus.Completed;
                else if (hasOutsource && outsource!.Status == SectionOutsourceStatus.Recovered)
                    sectionStatus = SectionStatus.Completed;
                else if (hasOutsource)
                    sectionStatus = SectionStatus.Outsource;
                else if (globalSeq == currentMaxSeq + 1)
                    sectionStatus = SectionStatus.Next;
                else if (globalSeq <= currentMaxSeq)
                    sectionStatus = SectionStatus.Completed; // 跨生产模式时，之前组的未记录工段视作已完成
                else
                    sectionStatus = SectionStatus.Pending;

                // 修正：有记录即视为已执行过的工位（变形三工段保留数量判据，未达标仍为进行中）
                // 2026-11-06：去油/酸洗未出缸（CompletedDate 为空）仍属进行中——与产量统计口径一致
                //（ProductionSummaryQueryService 只按出缸完工日归行，未出缸不计），
                // 避免「进度显示已完成、产量却为 0」两处口径打架。
                if (hasRecord && !isDeformation)
                {
                    var picklingStillSoaking = IsPicklingSection(sectionKeyForStatus)
                        && allRecords.Any(r => r.ProcessGroupId == pg.Id
                                               && SectionKeyEquals(r.SectionName, sectionKeyForStatus!)
                                               && r.CompletedDate == null);
                    sectionStatus = picklingStillSoaking ? SectionStatus.InProgress : SectionStatus.Completed;
                }

                if (sectionStatus == SectionStatus.Completed && sectionName != SectionDefs.Warehouse) groupCompleted++;

                // 预计算仓库入库的汇总数量和重量
                int? warehouseQty = hasWarehouse ? inventoryBatches.Sum(ib => ib.InitialQuantity) : (int?)null;
                decimal? warehouseWt = hasWarehouse ? inventoryBatches.Sum(ib => ib.InitialWeight) : (decimal?)null;

                // 按优先级计算 ExecDate/设备/数量/重量
                var finalQty = record?.Quantity;
                if (finalQty == null && warehouseQty.HasValue) finalQty = warehouseQty.Value;
                var finalWt = record?.Weight;
                if (finalWt == null && warehouseWt.HasValue) finalWt = warehouseWt.Value;

                var sectionDto = new SectionVisualDto
                {
                    SectionName = sectionName,
                    SequenceNumber = seq,
                    ProcessGroupId = pg.Id,
                    Status = sectionStatus,
                    ExecDate = record?.ExecDate
                        ?? (hasInspection ? insp!.InspectionDate : (DateTime?)null)
                        ?? (hasOutsource ? outsource!.SendOutDate : (DateTime?)null)
                        ?? (hasWarehouse ? inventoryBatches[0].InboundDate : (DateTime?)null)
                        ?? (hasPacking ? earliestPackagingDate : (DateTime?)null),
                    // 2026-11-01：检验记录已无「检验设备」字段，设备名只来自生产记录或入库仓库
                    EquipmentName = record?.EquipmentName
                        ?? (hasWarehouse ? string.Join("、", inventoryBatches.Where(ib => ib.Warehouse != null).Select(ib => ib.Warehouse!.Name).Distinct()) : null),
                    Quantity = finalQty,
                    Weight = finalWt,
                    Operator = record?.Operator ?? (hasInspection ? insp!.Inspector : null),
                    OutsourceVendor = hasOutsource && !hideInternalOutsource && outsource!.Status != SectionOutsourceStatus.Recovered ? outsource.OutsourceVendor : null,
                    // 2026-11-03：进度与完工判据同源——分子 = 已加工回收 + 未加工退回
                    OutsourceProgress = hasOutsource && !hideInternalOutsource
                        ? (outsource!.SendWeight > 0
                            ? (decimal)outsource.ReturnedWeightSum / outsource.SendWeight.Value * 100
                            : null)
                        : null,
                    WarehouseDetails = hasWarehouse
                        ? inventoryBatches
                            .Where(ib => ib.Warehouse != null)
                            .Select(ib => new WarehouseDetailDto
                            {
                                WarehouseName = ib.Warehouse!.Name,
                                Quantity = ib.InitialQuantity,
                                Weight = ib.InitialWeight,
                                InboundDate = ib.InboundDate
                            })
                            .ToList()
                        : null
                };

                groupSectionDtos.Add(sectionDto);
                allSectionDtos.Add(sectionDto);
            }

            var warehouseInGroup = sections.Count(s => s.SectionName == SectionDefs.Warehouse);
            BatchWeighing? weighing = null;
            if (weighingsByModeName.TryGetValue(pg.ProcessName.Trim(), out var modeWeighings))
            {
                // 列表已按 WeighDate/Id 降序，规格一致者优先命中 = 该道次最近一次称重
                weighing = modeWeighings.FirstOrDefault(w =>
                              string.Equals(w.WeighProcessSpec?.Trim(), pg.ManufacturingSpec?.Trim(),
                                  StringComparison.OrdinalIgnoreCase))
                          ?? modeWeighings[0];
            }
            else if (legacyWeighingByGroupId.TryGetValue(pg.Id, out var legacyWeighing))
            {
                weighing = legacyWeighing;
            }

            BatchWeighingVisualDto? latestWeighing = null;
            if (weighing != null)
            {
                latestWeighing = new BatchWeighingVisualDto
                {
                    Quantity = weighing.Quantity,
                    Weight = weighing.Weight,
                    WeighDate = weighing.WeighDate,
                    WeighMan = weighing.WeighMan
                };
            }

            processGroupDtos.Add(new ProcessGroupVisualDto
            {
                Id = pg.Id,
                SequenceNumber = pg.SequenceNumber,
                ProcessName = pg.ProcessName,
                ManufacturingSpec = pg.ManufacturingSpec,
                CuttingTreatment = pg.CuttingTreatment,
                TotalSections = sections.Count - warehouseInGroup,
                CompletedSections = groupCompleted,
                Sections = groupSectionDtos,
                LatestWeighing = latestWeighing
            });

            totalSectionCount += sections.Count - warehouseInGroup;
            completedSectionCount += groupCompleted;
        }

        // 5c. 展示字段增强：按记录类型对每张工段卡聚合填充
        //  ① 去油/酸洗 = 入缸(数量/操作人) + 出缸(日期/操作人)；② 生产 = 多人多日聚合；
        //  ③ 委外 = 发出(单位/数量) + 回收(日期/正常回收量)；④ 过程检验 = 检验员 + 4 值。
        //  键 = (生产模式Id, 工段英文 Key)
        var recordsByKey = allRecords
            .GroupBy(r => (r.ProcessGroupId, r.SectionName))
            .ToDictionary(g => g.Key, g => g.ToList());
        // 委外展示按「区间覆盖」：区间内每个工位都能显示该条委外（多工段不再只挂在起始工段）；
        // 同一工位多家分包时按发出日期倒序，下方 [0] 即取最新一条（同日按 Id 降序）
        var outsourcesByKey = outsourceCoverByKey
            .GroupBy(kv => kv.Key)
            .ToDictionary(
                g => g.Key,
                g => g.Select(kv => kv.Value).OrderByDescending(o => o.SendOutDate).ThenByDescending(o => o.Id).ToList());
        // 2026-11-02：与 inspectionByKey 同一归一口径（存量 VisualInspection → 表检工段 Key）
        var inspectionsByKey = allInspections
            .GroupBy(i => (i.ProcessGroupId, InspectionItemDefs.ToSectionKey(i.SectionName)!))
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var s in allSectionDtos)
        {
            var sKey = (s.ProcessGroupId, SectionKeys.ToKey(s.SectionName)!);

            // ① 去油/酸洗：委外形态优先（外协委外与本厂入缸写入侧互斥；
            //    2026-12-16：厂内虚拟发外可与入缸并存，已有入缸/检验记录时不再按委外展示，
            //    落到下方 ② 入缸/出缸 或 ④ 过程检验）
            if (IsPicklingSection(sKey.Item2)
                && outsourcesByKey.TryGetValue(sKey, out var pinOuts) && pinOuts.Count > 0
                && !(pinOuts[0].IsInternal
                     && (recordsByKey.ContainsKey(sKey) || inspectionsByKey.ContainsKey(sKey))))
            {
                var os = pinOuts[0];
                s.DateLabel = "发出";
                s.ExecDate = os.SendOutDate;
                // 已回收的委外不再显示「委外」标签/「委外中」（与上方初始赋值口径一致），发出/回收节点仍保留
                s.OutsourceVendor = os.Status != SectionOutsourceStatus.Recovered ? os.OutsourceVendor : null;
                s.Quantity = os.SendQuantity;
                s.Weight = os.SendWeight;
                if (os.MaxRecoveryDate.HasValue)
                {
                    s.DateLabel2 = "回收";
                    s.ExecDate2 = os.MaxRecoveryDate;
                }
                s.RecoveryQuantity = os.RecoveryQuantitySum > 0 ? os.RecoveryQuantitySum : null;
                s.RecoveryWeight = os.RecoveryWeightSum > 0 ? (decimal?)os.RecoveryWeightSum : null;
                continue;
            }

            // ② 去油/酸洗：入缸 + 出缸双节点（同一行，CompletedDate 为空表示仍在浸泡中）
            if (recordsByKey.TryGetValue(sKey, out var pinRecs) && pinRecs.Count > 0
                && IsPicklingSection(sKey.Item2))
            {
                var sortedPins = pinRecs.OrderBy(p => p.ExecDate).ToList();
                s.DateLabel = "入缸";
                s.ExecDate = sortedPins[^1].ExecDate;
                if (sortedPins[0].ExecDate != s.ExecDate) s.ExecDateStart = sortedPins[0].ExecDate;
                s.Operator = JoinExecutors(sortedPins.Select(p => p.Operator));
                s.EquipmentName = sortedPins[^1].EquipmentName;
                var inQty = sortedPins.Sum(p => p.Quantity ?? 0);
                var inWt = sortedPins.Sum(p => p.Weight ?? 0m);
                s.Quantity = inQty > 0 ? inQty : null;
                s.Weight = inWt > 0 ? inWt : null;
                var completedPins = sortedPins.Where(p => p.CompletedDate.HasValue).ToList();
                if (completedPins.Count > 0)
                {
                    s.DateLabel2 = "出缸";
                    s.ExecDate2 = completedPins.Max(p => p.CompletedDate);
                    s.Operator2 = JoinExecutors(completedPins.Select(p => p.CompletedOperator ?? p.Operator));
                }
                continue;
            }

            // ② 生产记录：多人/多日聚合 + 数量合计
            if (recordsByKey.TryGetValue(sKey, out var recList) && recList.Count > 0)
            {
                var sorted = recList.OrderBy(r => r.ExecDate).ToList();
                s.ExecDate = sorted[^1].ExecDate;
                if (sorted[0].ExecDate != s.ExecDate) s.ExecDateStart = sorted[0].ExecDate;
                s.Operator = JoinExecutors(sorted.Select(r => r.Operator));
                s.EquipmentName = sorted[^1].EquipmentName ?? s.EquipmentName;
                var rQty = sorted.Sum(r => r.Quantity ?? 0);
                var rWt = sorted.Sum(r => r.Weight ?? 0m);
                s.Quantity = rQty > 0 ? rQty : null;
                s.Weight = rWt > 0 ? rWt : null;
                continue;
            }

            // ③ 委外（含厂内虚拟委外）：发出(单位/数量) + 回收(日期/正常回收量)
            //    2026-12-16：厂内虚拟发外若该工段已有生产/检验记录则不再展示委外形态（落到 ④ 过程检验）
            if (outsourcesByKey.TryGetValue(sKey, out var outList) && outList.Count > 0
                && !(outList[0].IsInternal
                     && (recordsByKey.ContainsKey(sKey) || inspectionsByKey.ContainsKey(sKey))))
            {
                var os = outList[0];
                s.DateLabel = "发出";
                s.ExecDate = os.SendOutDate;
                // 已回收的委外不再显示「委外」标签/「委外中」（与上方初始赋值口径一致），发出/回收节点仍保留
                s.OutsourceVendor = os.Status != SectionOutsourceStatus.Recovered ? os.OutsourceVendor : null;
                s.Quantity = os.SendQuantity;
                s.Weight = os.SendWeight;
                if (os.MaxRecoveryDate.HasValue)
                {
                    s.DateLabel2 = "回收";
                    s.ExecDate2 = os.MaxRecoveryDate;
                }
                s.RecoveryQuantity = os.RecoveryQuantitySum > 0 ? os.RecoveryQuantitySum : null;
                s.RecoveryWeight = os.RecoveryWeightSum > 0 ? (decimal?)os.RecoveryWeightSum : null;
                continue;
            }

            // ④ 过程检验：检验员 + 4 值（合格支/重、次品支=返整+入备库+入次品库、次品重=三项理论重和，跨记录累加）
            if (inspectionsByKey.TryGetValue(sKey, out var inspList) && inspList.Count > 0)
            {
                var sorted = inspList.OrderBy(i => i.InspectionDate).ToList();
                s.ExecDate = sorted[^1].InspectionDate;
                if (sorted[0].InspectionDate != s.ExecDate) s.ExecDateStart = sorted[0].InspectionDate;
                s.Operator = JoinExecutors(sorted.Select(i => i.Inspector));
                s.Quantity = null;
                s.Weight = null;
                s.QualifiedQuantity = sorted.Sum(i => i.QualifiedQuantity ?? 0);
                s.DefectQuantity = sorted.Sum(i => i.DefectTotalQuantity ?? 0);
                // 流转/次品重量按「合格支 / 次品支 占检验支数的比例」从记录总重拆分（2026-12-13）。
                // 原先流转重量直接累加整条记录重量（含次品那部分），有次品时流转重量虚高；次品重量恒为空、显示 0kg。
                // 检验支数缺失（≤0）时无法拆分：流转按原先取整条重量兜底，次品记 0。
                s.QualifiedWeight = WeightRoundingHelper.Round(sorted.Sum(i =>
                {
                    var qty = i.Quantity ?? 0;
                    return qty > 0
                        ? (i.Weight ?? 0m) * (i.QualifiedQuantity ?? 0) / qty
                        : (i.Weight ?? 0m);
                }));
                s.DefectWeight = WeightRoundingHelper.Round(sorted.Sum(i =>
                {
                    var qty = i.Quantity ?? 0;
                    return qty > 0
                        ? (i.Weight ?? 0m) * (i.DefectTotalQuantity ?? 0) / qty
                        : 0m;
                }));
                continue;
            }

        }

        // 6. 计算投料量与目标量（使用现有效原料数据）
        int? inputQty = batch.CurrentValidQty;
        int? inputWt = batch.CurrentValidWeight.HasValue ? (int?)batch.CurrentValidWeight.Value : null;

        // 目标支数 = 投料支数 × 制成倍数
        int? targetQty = batch.ProductionRatio > 0 && inputQty.HasValue
            ? inputQty.Value * batch.ProductionRatio
            : null;

        // 目标重量 = 按加工损耗率递减到最后一个道次（口径见 ProcessDiscountCalculator）
        int? targetWt = null;
        if (inputWt.HasValue)
        {
            var discountSteps = ProcessDiscountCalculator.Compute(
                batch.ProcessGroups, inputWt.Value, groupDiscountRate);
            targetWt = ProcessDiscountCalculator.GetFinalWeight(discountSteps);
        }

        // 7. 组装返回
        // 2026-11-02：改按「全局工位号」排序 —— 生产模式组内序号各自从 1 开始，
        // 多生产模式批次直接按 SequenceNumber 会取到靠前组的旧工段（与状态判定口径不一致）
        int GlobalSeqOf(SectionVisualDto s) =>
            globalSeqMap.GetGlobalSectionSequence(s.ProcessGroupId, s.SectionName) ?? s.SequenceNumber;

        var maxBySeq = allSectionDtos
            .Where(s => s.Status == SectionStatus.InProgress || s.Status == SectionStatus.Outsource || s.Status == SectionStatus.Completed)
            .OrderByDescending(GlobalSeqOf)
            .FirstOrDefault();

        var nextBySeq = allSectionDtos
            .Where(s => s.Status == SectionStatus.Next)
            .OrderBy(GlobalSeqOf)
            .FirstOrDefault();

        // 当前生产模式：取最后执行的生产模式名称（用作回退）
        var currentPgName = maxBySeq != null
            ? batch.ProcessGroups
                .Where(pg => pg.Id == maxBySeq.ProcessGroupId)
                .Select(pg => pg.ProcessName)
                .FirstOrDefault()
            : null;
        // 下一生产模式 = 本批次内「现生产模式序号 + 1」对应的生产模式（严格 +1，缺号即 null）；
        // 不再按「下一工段所在生产模式」——当前模式内还有工段未做完时，也应给出真正的下一个生产模式。
        var nextProcessName = ResolveNextProcessBySequence(batch, currentPgName);

        return new BatchTrackingVisualDto
        {
            BatchId = batch.Id,
            ProductionBatchNo = batch.ProductionBatchNo,
            TotalSectionCount = totalSectionCount,
            CompletedSectionCount = completedSectionCount,

            CurrentGroupName = currentPgName,
            CurrentSectionName = maxBySeq?.SectionName,
            CurrentEquipmentName = maxBySeq?.EquipmentName,
            CurrentOutsource = maxBySeq?.OutsourceVendor,
            CurrentSpec = maxBySeq != null
                ? batch.ProcessGroups
                    .Where(pg => pg.Id == maxBySeq.ProcessGroupId)
                    .Select(pg => pg.ManufacturingSpec)
                    .FirstOrDefault()
                : null,
            NextSectionName = nextBySeq?.SectionName,
            NextProcess = nextProcessName,
            // 2026-12-16：当前工段完工状态，对齐 ProductionBatch.CurrentSectionCompleted 语义
            // （true=完工 / false=生产中；无当前工段或已入库覆盖时 null）
            CurrentSectionCompleted = maxBySeq == null || maxBySeq.SectionName == SectionDefs.Warehouse
                ? null
                : maxBySeq.Status == SectionStatus.Completed,
            CurrentWarehouseDetails = maxBySeq?.WarehouseDetails,

            // 2026-12-16：进度卡被多表链接查询，补批次/投料/工单基础信息（仅供展示）
            TagNo = batch.TagNo,
            ProductionType = EnumHelper.TryParse<ProductionType>(batch.ProductionType),
            ManufacturingItem = batch.ManufacturingItem,
            ManufacturingStatus = EnumHelper.TryParse<DeliveryState>(batch.ManufacturingStatus),
            ManufacturingStatusAppendix = batch.ManufacturingStatusAppendix,
            ProductionRatio = batch.ProductionRatio,

            InputType = batch.InputType,
            SourceMaterialType = batch.SourceMaterialType,
            SourceName = batch.SourceName,
            SourceHeatNo = batch.SourceHeatNo,
            SourcePlantGrade = batch.SourcePlantGrade,
            SourceSpecification = batch.SourceSpecification,
            SourceLengthStatus = EnumHelper.TryParse<LengthStatus>(batch.SourceLengthStatus),
            SourceInputQuantity = batch.InputQuantity,
            SourceInputWeight = batch.InputWeight,

            WorkOrderNo = batch.WorkOrderNo,
            DeliveryState = EnumHelper.TryParse<DeliveryState>(batch.DeliveryState),
            DeliveryStateAppendix = batch.DeliveryStateAppendix,
            PlantGrade = batch.PlantGrade,
            Specification = batch.Specification,
            OuterDiameterNegative = batch.OuterDiameterNegative,
            OuterDiameterPositive = batch.OuterDiameterPositive,
            WallThicknessNegative = batch.WallThicknessNegative,
            WallThicknessPositive = batch.WallThicknessPositive,
            LengthStatus = EnumHelper.TryParse<LengthStatus>(batch.LengthStatus),
            MinLength = batch.MinLength,
            MaxLength = batch.MaxLength,

            InputQuantity = inputQty,
            InputWeight = inputWt,
            TargetQuantity = targetQty,
            TargetWeight = targetWt,
            RealtimeOutputQuantity = batch.RealtimeTheoreticalOutputQty,
            RealtimeOutputWeight = batch.RealtimeTheoreticalOutputWeight,

            ProcessGroups = processGroupDtos,

            HeatRegistration = heatRegistration,
            HeatChemicalAnalysis = heatChemicalAnalysis,
            LabTests = labTests
        };
    }

    private static string FmtLabDate(DateTime value) => value.ToString("yyyy-MM-dd");

    private static string FmtLabDecimal(decimal? value)
        => value.HasValue ? value.Value.ToString("G29") : "-";

    private static string FmtLabText(string? value)
        => string.IsNullOrWhiteSpace(value) ? "-" : value.Trim();

    /// <summary>操作人聚合显示：去重（忽略大小写）；≤2 人并列、&gt;2 人 "张三等N人"</summary>
    private static string? JoinExecutors(IEnumerable<string?> people)
    {
        var names = people
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return names.Count switch
        {
            0 => null,
            1 => names[0],
            <= 2 => string.Join("、", names),
            _ => $"{names[0]}等{names.Count}人"
        };
    }

    private async Task UpdateBatchTrackingFromRecordsAsync(int batchId)
    {
        var coldRollCompleteRatio = await GetConfigAsync("ProductionThreshold", "ColdRollCompleteRatio", 0.95m);
        var groupDiscountRate = await GetConfigAsync("ProcessingDiscount", "GroupDiscountRate", 0.025m);
        var cutDoubtRatio = await GetConfigAsync("ProductionThreshold", "CutDoubtRatio", 0.06m);
        var quantityBalanceMinRatio = await GetConfigAsync("ProductionThreshold", "QuantityBalanceMinRatio", 0.94m);
        var quantityBalanceMaxRatio = await GetConfigAsync("ProductionThreshold", "QuantityBalanceMaxRatio", 1.06m);
        // 投料预损系数（仅定尺族批次；冷轧类 / 冷拔类 / 成检-非外购 / 成检-外购）
        var preLossColdRollRatio = await GetConfigAsync(PreLossRatioCategory, "ColdRollRatio", 0.005m);
        var preLossColdDrawRatio = await GetConfigAsync(PreLossRatioCategory, "ColdDrawRatio", 0.005m);
        var preLossFinalInspectionRatio = await GetConfigAsync(PreLossRatioCategory, "FinalInspectionRatio", 0.005m);
        var preLossFinalInspectionPurchaseRatio = await GetConfigAsync(PreLossRatioCategory, "FinalInspectionPurchaseRatio", 0m);

        var batch = await _context.ProductionBatches
            .Include(b => b.ProcessGroups)
            .FirstOrDefaultAsync(b => b.Id == batchId);

        if (batch == null) return;

        // 强制完成的批次不自动跟踪
        if (batch.IsForceCompleted) return;

        // ProcessGroups 为 null 时保护
        if (batch.ProcessGroups == null)
        {
            _logger.LogWarning("批次 {BatchId} 的 ProcessGroups 为 null", batchId);
            return;
        }

        try
        {

            // 3e. 加载仓库入库记录（主生产批号 或 附加生产批号命中；物料类型在内存中动态判定）
            // 附加批号存储在 AdditionalBatchEntries（格式 ,批号:支数,），此处内联 Contains(",批号:") 由 EF 翻译为 LIKE
            var currentBatchNo = batch.ProductionBatchNo;
            var additionalBatchMarker = $",{currentBatchNo}:";
            var inventoryBatches = await _context.InventoryBatches
                .Include(ib => ib.Warehouse)
                .Where(ib => ib.ProductionBatchNo == currentBatchNo
                          || (ib.AdditionalBatchEntries != null && ib.AdditionalBatchEntries.Contains(additionalBatchMarker)))
                .OrderByDescending(ib => ib.InboundDate)
                .ToListAsync();

            // 收集该批次的所有生产记录（含定尺明细，定尺跟踪按子表汇总）
            var productionRecords = await _context.ProductionRecords
                .Include(r => r.CutLines)
                .Where(r => r.ProductionBatchId == batchId)
                .OrderBy(r => r.SequenceNumber)
                .ThenBy(r => r.ExecDate)
                .ToListAsync();

            // 收集该批次的所有工段委外（含待回收和已回收）及各自的回收记录数与纯合格回收重量
            var sectionOutsources = await _context.SectionOutsources
                .Where(s => s.ProductionBatchId == batchId)
                .Select(s => new
                {
                    s.Id,
                    s.ProcessGroupId,
                    s.SectionName,
                    s.SequenceNumber,
                    s.ProcessName,
                    s.EndProcessGroupId,
                    s.EndSectionName,
                    s.OutsourceVendor,
                    s.SendOutDate,
                    s.IsInternal,
                    s.Status,
                    RecoveryCount = s.OutsourceRecoveries.Count,
                    RecoveryWeight = s.OutsourceRecoveries.Sum(r => r.RecoveryWeight ?? 0),
                    MaxRecoveryDate = s.OutsourceRecoveries.Select(r => (DateTime?)r.RecoveryDate).Max()
                })
                .OrderBy(s => s.SequenceNumber)
                .ToListAsync();

            // 收集该批次的全部检验记录（过程 + 成品）—— 进度口径与企业务一致：
            // 检验项已与生产工段并级，任一检验记录均代表该工位已执行（三取最大）
            var inspections = await _context.QualityInspectionRecords
                .Where(p => p.ProductionBatchId == batchId)
                .OrderBy(p => p.SequenceNumber)
                .ThenBy(p => p.InspectionDate)
                .ToListAsync();

            // 收集该批次的轧拉坯称重（实时理论成品支的三类来源之一）
            var weighings = await _context.BatchWeighings
                .Where(w => w.ProductionBatchId == batchId)
                .ToListAsync();

            // 成品包装：「包装入库」工位的数据源 = 成品包装记录（只取日期，无支数/重量）
            var (_, latestPackagingDate) = await GetPackagingDatesAsync(batch.ProductionBatchNo);

            // 普通入库完成判定（规格 ≡ 批次成品规格 + 进度收尾，2026-11-29 口径；无质量档门禁，报废也认）：
            // 仅当路线仍含「普通入库」工段时才认（2026-11-15：包装入库与普通入库二选一，
            // ProcessGroup.Warehouse 被清空后，实物入库记录不得再把批次拉回「普通入库/已完成」）
            var progressGlobalMap = batch.ProcessGroups.BuildGlobalSectionSequenceMap();
            var progressSeq = WarehouseCompletionHelper.ComputeProgressSeq(
                progressGlobalMap,
                productionRecords.Select(r => (r.ProcessGroupId, (string?)r.SectionName)),
                sectionOutsources.Select(s => (s.EndProcessGroupId, (string?)s.EndSectionName)),
                inspections.Select(p => (p.ProcessGroupId, (string?)p.SectionName)));
            // 对外加工批次只认受托加工库台账，普通入库台账不参与判定
            bool hasWarehouse = !WarehouseCompletionHelper.IsEntrustedProcessing(batch)
                && WarehouseCompletionHelper.IsWarehouseInboundCompletesBatch(
                    batch, progressSeq, inventoryBatches.Select(ib => ib.Specification));
            // 成品入库 → 完成（2026-10-18 起不再依赖成检到料记录）
            if (hasWarehouse && batch.Status != BatchStatus.Completed)
                batch.Status = BatchStatus.Completed;

            var hasRecords = productionRecords.Count > 0 || sectionOutsources.Count > 0 || inspections.Count > 0;

            // ====== 1. 状态（临时，供 ComputeBatchTrackingCore 计算剩余工量使用） ======
            // 挂起/强制完成状态不自动覆盖；已入库的批次保持 Completed
            // 未入库时先按"在产/未产"计，ComputeBatchTrackingCore 之后按"到达成检门"再定稿
            if (batch.Status != BatchStatus.Suspended && !hasWarehouse)
            {
                batch.Status = hasRecords ? BatchStatus.InProgress : BatchStatus.None;
            }

            // ====== 3-5. 当前工段/生产模式/设备/委外/规格 + 截止执行日 ======
            // 构建 ProcessGroup 查表（Id -> ManufacturingSpec）
            var pgSpecLookup = batch.ProcessGroups
                .ToDictionary(pg => pg.Id, pg => pg.ManufacturingSpec!);

            // 转换委外列表为命名类型
            var outsourceInfos = sectionOutsources.Select(s => new SectionOutsourceInfo(
                s.Id, 0, s.ProcessGroupId, s.SectionName, s.SequenceNumber,
                s.ProcessName, s.EndProcessGroupId, s.EndSectionName,
                s.OutsourceVendor, s.SendOutDate, s.RecoveryCount,
                s.RecoveryWeight, s.IsInternal, s.MaxRecoveryDate, s.Status
            )).ToList();

            // 公共跟踪计算
            var dayMap = await _standardWorkDayService.GetStandardDaysMapAsync();
            var reachedLastStationCompleted = ComputeBatchTrackingCore(batch, pgSpecLookup, productionRecords,
                outsourceInfos, inspections, coldRollCompleteRatio, dayMap, latestPackagingDate, weighings);

            // ====== 1b. 状态定稿：未入库时，已到达/越过「成检」生产模式 → 成检 ======
            // 剩余工量不在此归零：检验工段也有标准天数，由 ComputeBatchTrackingCore 按后续工段累加得出
            if (batch.Status != BatchStatus.Suspended && !hasWarehouse
                && ReachedFinalInspectionGate(batch, productionRecords, outsourceInfos, inspections))
            {
                batch.Status = BatchStatus.InFinalInspection;
            }

            // ====== 1c. 状态定稿：整批无入库工位时，走完最后一个工位并判定完工 → 直接完成 ======
            // 2026-11-03：入库工位必须位于末位（BatchService 校验保证）；无入库工位的批次以末工位完工
            // 为完成信号 —— 即使有「成检」生产模式也不再停留于成检状态。
            if (batch.Status != BatchStatus.Suspended && !hasWarehouse
                && !HasWarehouseSection(batch) && reachedLastStationCompleted)
            {
                batch.Status = BatchStatus.Completed;
                batch.RemainingWorkDays = 0;
            }

            // ====== 仓库入库覆盖：入库后当前工段为"入库"，无下一工段 ======
            if (hasWarehouse)
            {
                // 取「规格≡批次成品规格」的最新一条（形态不作门槛；inventoryBatches 已按入库日期倒序）
                var latestInbound = inventoryBatches.First(ib =>
                    SpecificationComparer.AreEquivalent(ib.Specification, batch.Specification) == true);
                batch.CurrentSectionName = SectionKeys.Warehouse; // "入库"
                batch.CurrentExecDate = latestInbound.InboundDate;
                batch.NextSectionName = "-";
                batch.NextProcess = null;
                batch.CorrespondingSpec = null;
                batch.CurrentGroupName = null;
                batch.CurrentEquipmentName = null;
                batch.CurrentSpec = null;
                batch.CurrentOutsource = null;
                batch.CurrentSectionCompleted = null;
                batch.RemainingWorkDays = 0;
            }

            // ====== 9. 理论成品量计算 ======
            ComputeTheoreticalOutput(batch, groupDiscountRate);

            // ====== 9a. 投料预损成支（依赖投料理论成品支；仅定尺族） ======
            ComputePreLossOutputQty(batch, preLossColdRollRatio, preLossColdDrawRatio,
                preLossFinalInspectionRatio, preLossFinalInspectionPurchaseRatio);

            // ====== 9a-2. 实时预损成支（同基数同系数，只累计尚无报工数据的道次；仅定尺族） ======
            ComputeRealtimePreLossOutputQty(batch, productionRecords, inspections,
                preLossColdRollRatio, preLossColdDrawRatio,
                preLossFinalInspectionRatio, preLossFinalInspectionPurchaseRatio);

            // ====== 9b. 实时理论成品量（依赖投料理论单支重） ======
            ComputeRealtimeTheoreticalOutput(batch, productionRecords, inspections, weighings,
                quantityBalanceMinRatio, quantityBalanceMaxRatio);

            // ====== 10. 定尺跟踪计算（依赖投料理论成品支） ======
            ComputeCutTracking(batch, productionRecords, inspections, cutDoubtRatio);
            ComputeProductUnitWeight(batch);

            _context.ProductionBatches.Update(batch);
            await _context.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "刷新批次跟踪字段失败 (BatchId={BatchId})", batchId);
            throw;
        }
    }

    // ========== 成品包装 → 批次跟踪衔接（2026-11-15） ==========
    // 「包装入库」工段的数据源 = 成品包装记录（FinishedPackagingRecord）：
    //   · 只取日期，不取支数/重量（支数允许断切后回厂大于发出支数，重量另有口径）
    //   · 工位显示该批次的最早包装日期；批次 CurrentExecDate 取最晚包装日期（由调用方传入）
    // 命中口径：包装记录主批号 == 生产批号，或附加批次（AdditionalBatchNos，以「；」拼接）含该生产批号。

    /// <summary>包装记录的批号命中判定：主批号相等，或附加批次（「；」/「;」分隔）含该批号。</summary>
    private static bool IsPackagingBatchHit(string? mainBatchNo, string? additionalBatchNos, string batchNo)
    {
        if (string.Equals(mainBatchNo, batchNo, StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrWhiteSpace(additionalBatchNos)) return false;
        return additionalBatchNos
            .Split(new[] { '；', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(n => string.Equals(n, batchNo, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>该批次的最早/最晚包装日期（无包装记录返回 (null, null)）。</summary>
    private async Task<(DateTime? Earliest, DateTime? Latest)> GetPackagingDatesAsync(string? batchNo)
    {
        if (string.IsNullOrWhiteSpace(batchNo)) return (null, null);

        // SQL 端先按「主批号相等 或 附加批次串包含」粗筛，内存再按分隔符精确比对，
        // 避免 2601-52 误命中 2601-523 这类前缀相同的批号。
        var candidates = await _context.FinishedPackagingRecords
            .AsNoTracking()
            .Where(r => r.ProductionBatchNo == batchNo
                        || (r.AdditionalBatchNos != null && r.AdditionalBatchNos.Contains(batchNo)))
            .Select(r => new { r.ProductionBatchNo, r.AdditionalBatchNos, r.PackagingDate })
            .ToListAsync();

        var dates = candidates
            .Where(r => IsPackagingBatchHit(r.ProductionBatchNo, r.AdditionalBatchNos, batchNo))
            .Select(r => r.PackagingDate)
            .ToList();
        return dates.Count == 0 ? (null, null) : (dates.Min(), dates.Max());
    }

    /// <summary>批量版：生产批号 → 包装日期（最早/最晚）。</summary>
    private async Task<Dictionary<string, (DateTime Earliest, DateTime Latest)>> GetPackagingDateMapAsync(
        ICollection<string> batchNos)
    {
        var result = new Dictionary<string, (DateTime Earliest, DateTime Latest)>(StringComparer.OrdinalIgnoreCase);
        var distinct = batchNos
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (distinct.Count == 0) return result;

        // 主批号在集合内，或该包装记录带附加批次（附加批次数量远小于全部记录）→ 取回后内存展开匹配
        var candidates = await _context.FinishedPackagingRecords
            .AsNoTracking()
            .Where(r => distinct.Contains(r.ProductionBatchNo) || r.AdditionalBatchNos != null)
            .Select(r => new { r.ProductionBatchNo, r.AdditionalBatchNos, r.PackagingDate })
            .ToListAsync();

        foreach (var no in distinct)
        {
            var dates = candidates
                .Where(r => IsPackagingBatchHit(r.ProductionBatchNo, r.AdditionalBatchNos, no))
                .Select(r => r.PackagingDate)
                .ToList();
            if (dates.Count > 0) result[no] = (dates.Min(), dates.Max());
        }
        return result;
    }

    /// <summary>定位批次生产模式中的「包装」工段（返回生产模式 Id + 全局工位号；无该工段返回 null）。</summary>
    private static (int ProcessGroupId, int Sequence)? FindPackingSection(
        ProductionBatch batch,
        Dictionary<(int ProcessGroupId, string SectionKey), int> globalSeqMap)
    {
        foreach (var pg in batch.ProcessGroups.OrderBy(pg => pg.SequenceNumber))
        {
            foreach (var (sectionName, _) in GetSectionsFromProcessGroup(pg))
            {
                if (sectionName != SectionDefs.Packing) continue;
                var seq = globalSeqMap.GetGlobalSectionSequence(pg.Id, sectionName);
                if (seq.HasValue) return (pg.Id, seq.Value);
            }
        }
        return null;
    }

    /// <summary>
    /// 判定批次是否已推进到「成检」阶段（供无仓库入库的批次定性：到达 → 成检，否则未产/在产）。
    ///
    /// 口径（2026-11-01）：<b>以生产模式（ProcessGroup.ProcessName）为准</b>，按全局工位号（按生产模式行序
    /// 重新连续编号的工位位置）判定是否已走到「成检」生产模式的首个工位或更靠后的生产模式。
    /// </summary>
    /// <remarks>
    /// ⚠️ 不能按"工段是不是检验项"判断：「荒抛检」「60冷轧」等生产模式里同样含 表检 / 内窥 / PMI 等
    /// 成品检验相关工段，但它们属**过程检验**，不代表批次进入成检阶段。
    /// ⚠️ 成检生产模式不要求排在末端：到达成检、或已推进到成检之后的生产模式，只要未入库即定性为成检。
    /// </remarks>
    private static bool ReachedFinalInspectionGate(
        ProductionBatch batch,
        IReadOnlyCollection<ProductionRecord> productionRecords,
        IReadOnlyCollection<SectionOutsourceInfo> sectionOutsources,
        IReadOnlyCollection<QualityInspectionRecord> inspections)
    {
        var processGroups = batch.ProcessGroups;
        if (processGroups == null || processGroups.Count == 0) return false;

        // 「成检」生产模式的进入工位：其组内最小工段的全局工位号（多行时取最靠前）
        var globalSeqMap = processGroups.BuildGlobalSectionSequenceMap();
        int firstFinalSeq = processGroups
            .Where(pg => string.Equals(pg.ProcessName, ProcessKeys.AdditionalFinalInspection, StringComparison.OrdinalIgnoreCase))
            .SelectMany(pg => pg.GetNonEmptySectionKeys()
                .Select(s => globalSeqMap.GetGlobalSectionSequence(pg.Id, s.SectionKey) ?? -1))
            .Where(seq => seq > 0)
            .DefaultIfEmpty(-1)
            .Min();
        if (firstFinalSeq < 0) return false; // 批次无「成检」生产模式 → 不进成检

        // 已执行的最大全局工位号（生产记录 / 工段委外 / 全部检验记录 三路取最大，与当前工段同一口径）
        int overallMaxSeq = productionRecords
            .Select(r => globalSeqMap.GetGlobalSectionSequence(r.ProcessGroupId, r.SectionName) ?? -1)
            // 委外执行到「截止加工工段」
            .Concat(sectionOutsources.Select(o => globalSeqMap.GetGlobalSectionSequence(o.EndProcessGroupId, o.EndSectionName) ?? -1))
            .Concat(inspections.Select(p => globalSeqMap.GetGlobalSectionSequence(p.ProcessGroupId ?? 0, p.SectionName) ?? -1))
            .DefaultIfEmpty(-1)
            .Max();

        // 已进入成检组内，或已推进到成检之后的生产模式 → 到达
        if (overallMaxSeq >= firstFinalSeq) return true;

        // 下一工位恰为成检组首工位：还需此前工段已完工（尚未开工的批次视为直接到达）
        var nextSeq = overallMaxSeq < 0 ? 1 : overallMaxSeq + 1;
        return nextSeq >= firstFinalSeq
            && (overallMaxSeq < 0 || batch.CurrentSectionCompleted == true);
    }

    private static void ComputeTheoreticalOutput(ProductionBatch batch, decimal groupDiscountRate)
    {
        // 理论成品支 = CurrentValidQty × ProductionRatio
        if (batch.ProductionRatio > 0 && batch.CurrentValidQty.HasValue)
            batch.TheoreticalOutputQty = batch.CurrentValidQty.Value * batch.ProductionRatio;
        else
            batch.TheoreticalOutputQty = null;

        // 理论成品重 = 按加工损耗率递减到最后一个道次（口径见 ProcessDiscountCalculator）
        int? targetWt = null;
        if (batch.CurrentValidWeight.HasValue)
        {
            var discountSteps = ProcessDiscountCalculator.Compute(
                batch.ProcessGroups ?? Enumerable.Empty<ProcessGroup>(),
                batch.CurrentValidWeight.Value,
                groupDiscountRate);
            targetWt = ProcessDiscountCalculator.GetFinalWeight(discountSteps);
        }
        batch.TheoreticalOutputWeight = targetWt;

        // 理论单支重 = 理论成品重 / 理论成品支（1位小数）
        if (batch.TheoreticalOutputQty.HasValue && batch.TheoreticalOutputQty.Value > 0
            && batch.TheoreticalOutputWeight.HasValue)
            batch.TheoreticalUnitWeight = Math.Round(
                (decimal)batch.TheoreticalOutputWeight.Value / batch.TheoreticalOutputQty.Value, 1);
        else
            batch.TheoreticalUnitWeight = null;
    }

    /// <summary>
    /// 投料预损成支（单批次/批量共用）
    ///
    /// 口径（2026-11-13）：
    /// <list type="bullet">
    /// <item>仅 <b>定尺族</b>批次（定尺 / 多种定尺）计算，其余一律 null（页面显示「-」）。</item>
    /// <item>累计系数 = Σ 各生产模式对应档位系数（冷轧类 / 冷拔类 / 成检各一档；
    ///       成检再按批次生产类型分「外购」与「非外购」两档）。</item>
    /// <item>自定义生产模式（<see cref="ProcessKeys.ToKey"/> 返回 null）不计入。</item>
    /// <item>结果 = floor(投料理论成品支 × 累计系数)。</item>
    /// </list>
    ///
    /// 依赖顺序：必须先执行 <see cref="ComputeTheoreticalOutput"/>。
    /// </summary>
    private static void ComputePreLossOutputQty(
        ProductionBatch batch,
        decimal coldRollRatio,
        decimal coldDrawRatio,
        decimal finalInspectionRatio,
        decimal finalInspectionPurchaseRatio)
    {
        // 非定尺族：拉断管仍可按非定尺交付 → 不计预损
        if (!batch.LengthStatus.IsFixedFamily())
        {
            batch.PreLossOutputQty = null;
            return;
        }

        var accumulatedRatio = 0m;
        foreach (var pg in batch.ProcessGroups ?? Enumerable.Empty<ProcessGroup>())
        {
            var key = ProcessKeys.ToKey(pg.ProcessName);
            if (key == null) continue; // 自定义生产模式不计

            if (ProcessKeys.IsColdRoll(key))
                accumulatedRatio += coldRollRatio;
            else if (string.Equals(key, ProcessKeys.ColdDraw, StringComparison.Ordinal))
                accumulatedRatio += coldDrawRatio;
            else if (string.Equals(key, ProcessKeys.AdditionalFinalInspection, StringComparison.Ordinal))
                accumulatedRatio += string.Equals(batch.ProductionType, ProductionTypeKeys.OutsourcedPurchased,
                    StringComparison.OrdinalIgnoreCase)
                    ? finalInspectionPurchaseRatio   // 外购：通常已检验过
                    : finalInspectionRatio;          // 非外购
        }

        if (!batch.TheoreticalOutputQty.HasValue || accumulatedRatio <= 0)
        {
            batch.PreLossOutputQty = 0;
            return;
        }

        batch.PreLossOutputQty = (int)decimal.Floor(batch.TheoreticalOutputQty.Value * accumulatedRatio);
    }

    /// <summary>
    /// 实时预损成支（单批次/批量共用）
    ///
    /// 口径（2026-11-13）：与 <see cref="ComputePreLossOutputQty"/> <b>同构</b>（同基数 = 投料理论成品支、
    /// 同 4 档系数、同仅定尺族），唯一区别是<b>只累计「尚未进行」的生产道次</b>：
    /// <list type="bullet">
    /// <item>道次判定：该生产模式（<see cref="ProcessGroup"/>）在本批次的生产记录 / 检验记录中均无数据
    ///       → 视为尚未进行，累计其预损系数（冷轧类 / 冷拔 / 附加成检，成检再按是否外购分档）。</item>
    /// <item>结果 = floor(投料理论成品支 × 尚未进行道次的累计系数)。</item>
    /// <item>全部道次已完成 → 0；一批未开工 → 与 <see cref="ProductionBatch.PreLossOutputQty"/> 相等。</item>
    /// </list>
    ///
    /// 用途：「实时成品支 − 实时预损成支」≈ 预计最终可交付支数（批次列表 / 工单流转比支数口径）。
    ///
    /// 依赖顺序：必须先执行 <see cref="ComputeTheoreticalOutput"/>。
    /// </summary>
    private static void ComputeRealtimePreLossOutputQty(
        ProductionBatch batch,
        IReadOnlyCollection<ProductionRecord> productionRecords,
        IReadOnlyCollection<QualityInspectionRecord> inspections,
        decimal coldRollRatio,
        decimal coldDrawRatio,
        decimal finalInspectionRatio,
        decimal finalInspectionPurchaseRatio)
    {
        // 非定尺族：拉断管仍可按非定尺交付 → 不计预损
        if (!batch.LengthStatus.IsFixedFamily())
        {
            batch.RealtimePreLossOutputQty = null;
            return;
        }

        // 已有报工数据的生产模式 → 该道次已进行，不再计预损
        var executedProcessGroupIds = new HashSet<int>();
        foreach (var r in productionRecords) executedProcessGroupIds.Add(r.ProcessGroupId);
        foreach (var p in inspections)
        {
            if (p.ProcessGroupId.HasValue) executedProcessGroupIds.Add(p.ProcessGroupId.Value);
        }

        var accumulatedRatio = 0m;
        foreach (var pg in batch.ProcessGroups ?? Enumerable.Empty<ProcessGroup>())
        {
            if (executedProcessGroupIds.Contains(pg.Id)) continue; // 该道次已进行

            var key = ProcessKeys.ToKey(pg.ProcessName);
            if (key == null) continue; // 自定义生产模式不计

            if (ProcessKeys.IsColdRoll(key))
                accumulatedRatio += coldRollRatio;
            else if (string.Equals(key, ProcessKeys.ColdDraw, StringComparison.Ordinal))
                accumulatedRatio += coldDrawRatio;
            else if (string.Equals(key, ProcessKeys.AdditionalFinalInspection, StringComparison.Ordinal))
                accumulatedRatio += string.Equals(batch.ProductionType, ProductionTypeKeys.OutsourcedPurchased,
                    StringComparison.OrdinalIgnoreCase)
                    ? finalInspectionPurchaseRatio
                    : finalInspectionRatio;
        }

        if (!batch.TheoreticalOutputQty.HasValue || accumulatedRatio <= 0)
        {
            batch.RealtimePreLossOutputQty = 0;
            return;
        }

        batch.RealtimePreLossOutputQty = (int)decimal.Floor(batch.TheoreticalOutputQty.Value * accumulatedRatio);
    }

    /// <summary>
    /// 实时理论成品支/重计算（单批次/批量共用）
    /// 依赖顺序：必须先执行 <see cref="ComputeTheoreticalOutput"/> 取得投料理论单支重/成品支/成品重。
    ///
    /// 三类实时来源，统一按「全局工序序」取最新者：
    ///   ① 定尺记录：按「生产模式 + 定尺」，支数 = 该生产模式全部定尺记录的全部明细行 <c>PostCutQuantity</c> 之和
    ///      （含 <c>IsPreCut=true</c> 预成切行、不按 ProductStatus 过滤）；同生产模式多条记录 → 累计
    ///   ② 检验记录：按「生产模式 + 检验项」，单支重 = ΣWeight / ΣQuantity，
    ///      倍数 = Round(单支重 ÷ 投料理论单支重, 0, AwayFromZero)（下限 1），支数 = 倍数 × ΣQualifiedQuantity；
    ///      同「生产模式 + 检验项」多条记录 → 累计
    ///   ③ 轧拉坯称重：视为「下个生产模式」首个工段之前的一次实测，倍数法同 ②（重量 ÷ 支数 为本批实测单支重），
    ///      支数 = 倍数 × Quantity；同生产模式多条 → 取称重日期最近一条（同日按 Id 降序）
    ///   ⚠️ ②③ 的倍数除四舍五入取整外，还必须整除批次的「制成倍率」<see cref="ProductionBatch.ProductionRatio"/>：
    ///      在制成倍率的正约数中取与四舍五入值最接近者（平局取较小值）。
    ///      例：制成倍率 8（约数 1/2/4/8），实测 8.52 倍 → 四舍五入 9 → 吸附为 8，而非 9。
    ///      制成倍率 ≤0（脏数据）→ 不做吸附，保持原四舍五入值。
    ///
    /// 实时理论成品支 = 三类中全局工序序最大者对应的支数；实时理论成品重 = 实时支数 ÷ 投料理论成品支 × 投料理论成品重。
    /// 三类均不可用 → 回落投料理论成品支/重。
    ///
    /// 实时理论次成支（累计）= 按「生产模式 + 检验项」逐组用与成品支相同的倍数 × Σ严重次品支数，跨组累加；
    ///   无检验记录 / 无投料理论单支重 → 0。
    /// 实时理论次成重 = 实时理论次成支 ÷ 投料理论成品支 × 投料理论成品重（整数值）；
    ///   投料理论成品支不可用 → null。
    /// 数量均衡 =（实时理论次成支 + 实时理论成品支）÷ 投料理论成品支，
    ///   落在 [quantityBalanceMinRatio, quantityBalanceMaxRatio] 内 → 正常，否则疑问；
    ///   投料理论成品支为空或 ≤0 → null（略）。
    /// </summary>
    private static void ComputeRealtimeTheoreticalOutput(
        ProductionBatch batch,
        List<ProductionRecord> productionRecords,
        List<QualityInspectionRecord> inspections,
        List<BatchWeighing> weighings,
        decimal quantityBalanceMinRatio,
        decimal quantityBalanceMaxRatio)
    {
        var processGroups = batch.ProcessGroups ?? new List<ProcessGroup>();
        var seqMap = processGroups.BuildGlobalSectionSequenceMap();
        var unitWeight = batch.TheoreticalUnitWeight;

        int? bestSeq = null;
        int? bestQty = null;
        var totalDefectQty = 0;

        // ① 定尺记录（不排除预成切行、不按产类过滤）
        foreach (var group in productionRecords
                     .Where(r => r.SectionName == SectionKeys.CutToLength)
                     .GroupBy(r => r.ProcessGroupId))
        {
            var seq = seqMap.GetGlobalSectionSequence(group.Key, SectionKeys.CutToLength);
            if (!seq.HasValue) continue;

            var qty = group.Sum(r => r.CutLines.Sum(c => c.PostCutQuantity ?? 0));
            if (qty <= 0) continue;

            if (bestSeq == null || seq.Value > bestSeq.Value)
            {
                bestSeq = seq;
                bestQty = qty;
            }
        }

        // ② 检验记录 + ③ 轧拉坯称重（均需投料理论单支重作分母）
        if (unitWeight is > 0)
        {
            var inspectionGroups = inspections
                .Where(p => p.ProcessGroupId.HasValue)
                .Select(p => new
                {
                    ProcessGroupId = p.ProcessGroupId!.Value,
                    SectionKey = SectionKeys.ToKey(p.SectionName) ?? InspectionItemDefs.ToSectionKey(p.SectionName),
                    p.Weight,
                    p.Quantity,
                    p.QualifiedQuantity,
                    p.DefectTotalQuantity
                })
                .Where(x => x.SectionKey != null)
                .GroupBy(x => new { x.ProcessGroupId, SectionKey = x.SectionKey! });

            foreach (var group in inspectionGroups)
            {
                var seq = seqMap.GetGlobalSectionSequence(group.Key.ProcessGroupId, group.Key.SectionKey);
                if (!seq.HasValue) continue;

                var sumWeight = group.Sum(x => x.Weight ?? 0m);
                var sumQuantity = group.Sum(x => x.Quantity ?? 0);
                if (sumQuantity <= 0 || sumWeight <= 0) continue;

                var rawMultiplier = Math.Max(1, (int)Math.Round(
                    sumWeight / sumQuantity / unitWeight.Value, 0, MidpointRounding.AwayFromZero));
                var multiplier = SnapToProductionRatioDivisor(rawMultiplier, batch.ProductionRatio, processGroups);

                // 次成支累计：与成品支同一倍数，按「严重次品支数」累加
                totalDefectQty += (int)Math.Round(multiplier * group.Sum(x => x.DefectTotalQuantity ?? 0), MidpointRounding.AwayFromZero);

                var qty = (int)Math.Round(multiplier * group.Sum(x => x.QualifiedQuantity ?? 0), MidpointRounding.AwayFromZero);
                if (qty <= 0) continue;

                if (bestSeq == null || seq.Value > bestSeq.Value)
                {
                    bestSeq = seq;
                    bestQty = qty;
                }
            }

            // 每个生产模式的首个全局工位号 —— 称重发生在进入该生产模式之前（即上一生产模式末工位之后）
            var firstSeqByProcessGroup = seqMap
                .GroupBy(kv => kv.Key.ProcessGroupId)
                .ToDictionary(g => g.Key, g => g.Min(kv => kv.Value));

            foreach (var group in weighings.GroupBy(w => w.ProcessGroupId))
            {
                if (!firstSeqByProcessGroup.TryGetValue(group.Key, out var firstSeq)) continue;

                var latest = group
                    .OrderByDescending(w => w.WeighDate)
                    .ThenByDescending(w => w.Id)
                    .First();
                if (latest.Quantity <= 0 || latest.Weight <= 0) continue;

                var rawMultiplier = Math.Max(1, (int)Math.Round(
                    latest.Weight / latest.Quantity / unitWeight.Value, 0, MidpointRounding.AwayFromZero));
                var multiplier = SnapToProductionRatioDivisor(rawMultiplier, batch.ProductionRatio, processGroups);
                var qty = (int)Math.Round(multiplier * latest.Quantity, MidpointRounding.AwayFromZero);
                if (qty <= 0) continue;

                // 称重位于该生产模式首工位之前 → 锚定工位号 = 首工位号 - 1（同上/下一记录时称重更晚，取等号）
                var anchorSeq = firstSeq - 1;
                if (bestSeq == null || anchorSeq >= bestSeq.Value)
                {
                    bestSeq = anchorSeq;
                    bestQty = qty;
                }
            }
        }

        if (bestQty == null)
        {
            // 三类均不可用 → 回落投料理论量
            batch.RealtimeTheoreticalOutputQty = batch.TheoreticalOutputQty;
            batch.RealtimeTheoreticalOutputWeight = batch.TheoreticalOutputWeight;
        }
        else
        {
            batch.RealtimeTheoreticalOutputQty = bestQty;

            // 实时理论成品重：三类统一按比例公式折算
            if (batch.TheoreticalOutputQty is > 0 && batch.TheoreticalOutputWeight.HasValue)
                batch.RealtimeTheoreticalOutputWeight = (int)Math.Round(
                    (decimal)bestQty.Value / batch.TheoreticalOutputQty.Value * batch.TheoreticalOutputWeight.Value,
                    0, MidpointRounding.AwayFromZero);
            else
                batch.RealtimeTheoreticalOutputWeight = batch.TheoreticalOutputWeight;
        }

        // 实时理论次成支（累计）：无检验记录 → 0
        batch.RealtimeTheoreticalDefectQty = totalDefectQty;

        // 实时理论次成重：按投料理论成品支/重同比例折算（整数值）
        if (batch.TheoreticalOutputQty is > 0 && batch.TheoreticalOutputWeight.HasValue)
            batch.RealtimeTheoreticalDefectWeight = (int)Math.Round(
                (decimal)totalDefectQty / batch.TheoreticalOutputQty.Value * batch.TheoreticalOutputWeight.Value,
                0, MidpointRounding.AwayFromZero);
        else
            batch.RealtimeTheoreticalDefectWeight = null;

        // 数量均衡 =（实时理论次成支 + 实时理论成品支）÷ 投料理论成品支
        if (batch.TheoreticalOutputQty is > 0)
        {
            var ratio = (decimal)(totalDefectQty + (batch.RealtimeTheoreticalOutputQty ?? 0))
                        / batch.TheoreticalOutputQty.Value;
            batch.QuantityBalance = ratio >= quantityBalanceMinRatio && ratio <= quantityBalanceMaxRatio
                ? BatchQuantityBalanceStatus.Normal
                : BatchQuantityBalanceStatus.Doubt;
        }
        else
        {
            batch.QuantityBalance = null;
        }
    }

    /// <summary>
    /// 把实测倍数吸附到候选倍数集合中，取与实测倍数最接近者（距离相同时取较小值）。
    /// 候选集合 =「批次制成倍率」的正约数 ∪ 各生产模式断切倍率（支持 1 位小数）的后缀累乘值
    /// （如制成倍率 11 = 2 × 5.5 时，5.5 也是合法阶段倍数）。
    /// 制成倍率 ≤0（脏数据）→ 原样返回（仍保证 ≥1）。
    /// </summary>
    private static decimal SnapToProductionRatioDivisor(
        int rawMultiplier, int productionRatio, IEnumerable<ProcessGroup>? processGroups = null)
    {
        var raw = Math.Max(1, rawMultiplier);
        if (productionRatio <= 0) return raw;

        var candidates = new HashSet<decimal> { 1m };
        for (var divisor = 1; divisor <= productionRatio; divisor++)
        {
            if (productionRatio % divisor == 0)
                candidates.Add(divisor);
        }

        if (processGroups != null)
        {
            var suffix = 1m;
            foreach (var pg in processGroups.OrderBy(p => p.SequenceNumber).ThenBy(p => p.Id).Reverse())
            {
                suffix *= pg.CuttingTreatment ?? 1;
                candidates.Add(suffix);
            }
        }

        var best = 1m;
        var bestDiff = decimal.MaxValue;
        foreach (var candidate in candidates.OrderBy(c => c))
        {
            var diff = Math.Abs(candidate - raw);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = candidate;
            }
        }

        return best;
    }

    /// <summary>
    /// 定尺跟踪计算（单批次/批量共用）
    /// 依赖顺序：必须先执行 ComputeTheoreticalOutput 取得投料理论成品支，再调用本方法。
    /// 判定标准（2026-11-12 改版）：
    ///   定尺需求 = 批次中任一生产模式含「定尺」工段
    ///   定尺执行 = 需求=否→null（略）；「最后一个含定尺工段的生产模式」内已有含「非预成切明细行」的定尺生产记录→是；否则→否
    ///   定尺支数 = 「最后一个含定尺工段的生产模式」的定尺生产记录，按明细行 PostCutQuantity 汇总，
    ///             排除 IsPreCut=true 的预成切行；无记录→null
    ///   过程检次成支 = 定尺工位（含）之前的过程检验（非「成检」生产模式行的全部检验项）按「生产模式+检验项」
    ///             分组，用与实时理论成品支同一倍数法 ×Σ严重次品支，跨组累加；无定尺工段→null，无记录/单支重不可用→0
    ///   定尺存疑 = 需求=否或执行=否→null；|(定尺支数+过程检次成支)−投料理论成品支|/投料理论成品支&gt;阈值→疑问-数量；否则→正常；
    ///             投料理论成品支不可得→null；
    ///             需求=是 且无定尺记录但批次已越过该定尺工位 且非强制完成→疑问-缺少。强制完成→略（人控短路）。
    ///   ⚠️ 一个批次可能存在两个定尺工段：第一次只做预成切，第二次才是真正的成品定尺
    ///   （后者有意挂在「附加成检」生产模式内）；本组字段始终只看「最后一个含定尺工段的生产模式」。
    ///   ⚠️ 「越过」判据 = 批次已完成，或已有任何已执行记录（生产记录 / 检验记录）落在该定尺工位的全局工序序之后。
    ///   仅凭「批次状态=成检」不够：成检门在「下一工位恰为首个成检工位」时即判定到达，
    ///   此时真正的定尺工位尚未开工，不能提前报「缺少」。
    /// </summary>
    private static void ComputeCutTracking(
        ProductionBatch batch,
        List<ProductionRecord> productionRecords,
        IReadOnlyCollection<QualityInspectionRecord> inspections,
        decimal cutDoubtRatio)
    {
        // 全局工序序：定位「最后一个含定尺工段的生产模式」
        var seqMap = batch.ProcessGroups?.BuildGlobalSectionSequenceMap()
            ?? new Dictionary<(int ProcessGroupId, string SectionKey), int>();

        int? lastCutProcessGroupId = null;
        var lastCutSeq = int.MinValue;
        foreach (var pg in batch.ProcessGroups ?? Enumerable.Empty<ProcessGroup>())
        {
            var seq = seqMap.GetGlobalSectionSequence(pg.Id, SectionKeys.CutToLength);
            if (seq.HasValue && seq.Value > lastCutSeq)
            {
                lastCutSeq = seq.Value;
                lastCutProcessGroupId = pg.Id;
            }
        }

        var hasCutSection = lastCutProcessGroupId.HasValue;

        // 仅「最后一个含定尺工段的生产模式」内的定尺生产记录
        var cutRecords = hasCutSection
            ? productionRecords
                .Where(r => r.ProcessGroupId == lastCutProcessGroupId!.Value
                    && r.SectionName == SectionKeys.CutToLength)
                .ToList()
            : new List<ProductionRecord>();

        // 真正的成品定尺记录：至少含一条「非预成切」明细行（仅有预成切 → 不算已执行定尺）
        var realCutRecords = cutRecords
            .Where(r => r.CutLines.Any(c => c.IsPreCut != true))
            .ToList();
        var hasRealCut = realCutRecords.Count > 0;

        // 余料未切量（纯展示文本，不参与任何判定）：最后一个定尺生产模式内各定尺记录的非空文本，
        // 去重后以「；」拼接；无 → null（空串按未填处理，避免批次页出现空白分隔符）
        var uncutTexts = cutRecords
            .Select(r => r.UncutRemainderRemark?.Trim())
            .Where(t => !string.IsNullOrEmpty(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        batch.UncutRemainderRemark = uncutTexts.Count > 0 ? string.Join("；", uncutTexts) : null;

        batch.CutRequirement = hasCutSection;
        batch.CutExecution = hasCutSection ? hasRealCut : null;

        // 定尺支数：明细行切后支数汇总，排除预成切行
        batch.CutQuantity = hasRealCut
            ? realCutRecords.Sum(r => r.CutLines.Where(c => c.IsPreCut != true).Sum(c => c.PostCutQuantity ?? 0))
            : null;

        // 过程检次成支：定尺工位（含）之前的过程检验（非成检生产模式行的全部检验项）
        // 按「生产模式 + 检验项」分组 → 与实时理论成品支同一倍数法 → ×Σ严重次品支数 → 跨组累加
        // 只要有定尺工段即可算出（不依赖定尺是否已执行）；无定尺工段 → null（略）
        batch.ProcessInspectionDefectQty = hasCutSection
            ? ComputeProcessInspectionDefectQty(batch, inspections, seqMap, lastCutSeq)
            : null;

        // 定尺存疑
        if (!hasCutSection)
            batch.CutDoubt = null; // 无需求 → 略
        else if (!hasRealCut)
        {
            // 定尺执行=否：需求有但无正式定尺记录（仅有预成切也属「否」）。
            // 「缺少」仅在批次已越过该定尺工位时判定 —— 已完成，或后续工位已有执行记录。
            if (batch.IsForceCompleted)
            {
                // 强制完成：人控短路，不判缺失
                batch.CutDoubt = null;
            }
            else
            {
                var passedCut = batch.Status == BatchStatus.Completed;
                if (!passedCut && lastCutSeq > int.MinValue)
                {
                    var maxExecutedSeq = productionRecords
                        .Select(r => seqMap.GetGlobalSectionSequence(r.ProcessGroupId, r.SectionName) ?? -1)
                        .Concat(inspections.Select(p => seqMap.GetGlobalSectionSequence(p.ProcessGroupId ?? 0, p.SectionName) ?? -1))
                        .DefaultIfEmpty(-1)
                        .Max();
                    passedCut = maxExecutedSeq > lastCutSeq;
                }

                batch.CutDoubt = passedCut ? CutDoubtType.MissingRecords : null;
            }
        }
        else if (batch.TheoreticalOutputQty.HasValue && batch.TheoreticalOutputQty.Value > 0 && batch.CutQuantity.HasValue)
        {
            // 2026-11-12 起：定尺支数 + 过程检次成支 与投料理论成品支比较（过程检次品已不再流入定尺）
            var actualQty = batch.CutQuantity.Value + (batch.ProcessInspectionDefectQty ?? 0);
            var diff = Math.Abs(actualQty - batch.TheoreticalOutputQty.Value);
            var ratio = (decimal)diff / batch.TheoreticalOutputQty.Value;
            batch.CutDoubt = ratio > cutDoubtRatio ? CutDoubtType.QuantityMismatch : CutDoubtType.Normal;
        }
        else
        {
            // 投料理论成品支不可得 → 无判定依据
            batch.CutDoubt = null;
        }
    }

    /// <summary>
    /// 过程检次成支计算（单批次/批量共用，仅在批次含定尺工段时调用）。
    /// <para>
    /// 口径：取<b>过程检验</b>记录 —— 以所属生产模式行判定（<see cref="InspectionRecordFilters.IsProcess"/>，
    /// 即非「成检」生产模式行），含该行的<b>全部 8 个检验项</b>（不限于「表检」）；
    /// 限定全局工序序 ≤ 定尺工位序（<paramref name="lastCutSeq"/>，含该工位）。
    /// </para>
    /// <para>
    /// 倍数法同 <see cref="ComputeRealtimeTheoreticalOutput"/>：按「生产模式 + 检验项」分组，
    /// 实测单支重（Σ重量 ÷ Σ支数）÷ 投料理论单支重 → 四舍五入 → 吸附到制成倍率的正约数，再 ×Σ严重次品支。
    /// </para>
    /// </summary>
    private static int ComputeProcessInspectionDefectQty(
        ProductionBatch batch,
        IReadOnlyCollection<QualityInspectionRecord> inspections,
        Dictionary<(int ProcessGroupId, string SectionKey), int> seqMap,
        int lastCutSeq)
    {
        var unitWeight = batch.TheoreticalUnitWeight;
        if (unitWeight is not > 0) return 0;

        var groups = inspections
            .Where(p => p.ProcessGroupId.HasValue && InspectionRecordFilters.IsProcess(p.ProcessName))
            .Select(p => new
            {
                ProcessGroupId = p.ProcessGroupId!.Value,
                SectionKey = SectionKeys.ToKey(p.SectionName) ?? InspectionItemDefs.ToSectionKey(p.SectionName),
                p.Weight,
                p.Quantity,
                p.DefectTotalQuantity
            })
            .Where(x => x.SectionKey != null)
            .GroupBy(x => new { x.ProcessGroupId, SectionKey = x.SectionKey! });

        var total = 0;
        foreach (var group in groups)
        {
            var seq = seqMap.GetGlobalSectionSequence(group.Key.ProcessGroupId, group.Key.SectionKey);
            // 只计「定尺工位（含）」之前的过程检
            if (!seq.HasValue || seq.Value > lastCutSeq) continue;

            var sumWeight = group.Sum(x => x.Weight ?? 0m);
            var sumQuantity = group.Sum(x => x.Quantity ?? 0);
            if (sumQuantity <= 0 || sumWeight <= 0) continue;

            var rawMultiplier = Math.Max(1, (int)Math.Round(
                sumWeight / sumQuantity / unitWeight.Value, 0, MidpointRounding.AwayFromZero));
            var multiplier = SnapToProductionRatioDivisor(rawMultiplier, batch.ProductionRatio, batch.ProcessGroups);

            total += (int)Math.Round(multiplier * group.Sum(x => x.DefectTotalQuantity ?? 0), MidpointRounding.AwayFromZero);
        }

        return total;
    }

    /// <summary>
    /// 产品单支量计算（单批次/批量共用，持久化到批次表）
    /// 口径：仅"定尺"批次有效 = 总重量/总支数，保留1位小数；非定尺 → null
    /// </summary>
    private static void ComputeProductUnitWeight(ProductionBatch batch)
    {
        if (batch.LengthStatus.IsFixedFamily()
            && batch.TotalWeight > 0 && batch.TotalQuantity > 0)
            batch.ProductUnitWeight = Math.Round(batch.TotalWeight / batch.TotalQuantity, 1, MidpointRounding.AwayFromZero);
        else
            batch.ProductUnitWeight = null;
    }

    /// <summary>
    /// 批量刷新多个批次的跟踪字段
    /// 一次查询所有数据，内存分组计算，一次SaveChanges
    /// </summary>
    private async Task BatchUpdateTrackingFromRecordsAsync(ICollection<int> batchIds)
    {
        if (batchIds.Count == 0) return;

        var coldRollCompleteRatio = await GetConfigAsync("ProductionThreshold", "ColdRollCompleteRatio", 0.95m);
        var groupDiscountRate = await GetConfigAsync("ProcessingDiscount", "GroupDiscountRate", 0.025m);
        var cutDoubtRatio = await GetConfigAsync("ProductionThreshold", "CutDoubtRatio", 0.06m);
        var quantityBalanceMinRatio = await GetConfigAsync("ProductionThreshold", "QuantityBalanceMinRatio", 0.94m);
        var quantityBalanceMaxRatio = await GetConfigAsync("ProductionThreshold", "QuantityBalanceMaxRatio", 1.06m);
        // 投料预损系数（仅定尺族批次；冷轧类 / 冷拔类 / 成检-非外购 / 成检-外购）
        var preLossColdRollRatio = await GetConfigAsync(PreLossRatioCategory, "ColdRollRatio", 0.005m);
        var preLossColdDrawRatio = await GetConfigAsync(PreLossRatioCategory, "ColdDrawRatio", 0.005m);
        var preLossFinalInspectionRatio = await GetConfigAsync(PreLossRatioCategory, "FinalInspectionRatio", 0.005m);
        var preLossFinalInspectionPurchaseRatio = await GetConfigAsync(PreLossRatioCategory, "FinalInspectionPurchaseRatio", 0m);

        // 1. 加载所有批次 + ProcessGroups
        var batchDict = await _context.ProductionBatches
            .Include(b => b.ProcessGroups)
            .Where(b => batchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id);

        if (batchDict.Count == 0) return;

        // 拆分批次：活跃批次（非强制完成）走全量跟踪；强制完成批次仅重算全工量/理论成品/定尺跟踪
        var activeBatchIds = batchDict.Keys
            .Where(id => !batchDict[id].IsForceCompleted)
            .ToList();
        var forceCompletedBatchIds = batchDict.Keys
            .Where(id => batchDict[id].IsForceCompleted)
            .ToList();

        // 强制完成批次：仅计算全工量 + 理论成品 + 定尺跟踪，不改变活跃跟踪字段
        // 无论是否与活跃批次混合都会执行，避免混合场景下被主分支跳过
        if (forceCompletedBatchIds.Count > 0)
        {
            // 加载这些强制完成批次的生产记录 / 检验记录 / 轧拉坯称重（理论成品与跟踪计算用，分片避免 SQL Server 2100 参数上限）
            var fcRecords = new List<ProductionRecord>();
            var fcInspections = new List<QualityInspectionRecord>();
            var fcWeighings = new List<BatchWeighing>();
            for (var i = 0; i < forceCompletedBatchIds.Count; i += 1000)
            {
                var ids = forceCompletedBatchIds.Skip(i).Take(1000).ToList();
                fcRecords.AddRange(await _context.ProductionRecords
                    .Include(r => r.CutLines)
                    .Where(r => ids.Contains(r.ProductionBatchId))
                    .ToListAsync());
                fcInspections.AddRange(await _context.QualityInspectionRecords
                    .Where(p => ids.Contains(p.ProductionBatchId))
                    .ToListAsync());
                fcWeighings.AddRange(await _context.BatchWeighings
                    .Where(w => ids.Contains(w.ProductionBatchId))
                    .ToListAsync());
            }
            var fcRecordsByBatch = fcRecords.GroupBy(r => r.ProductionBatchId)
                .ToDictionary(g => g.Key, g => g.ToList());
            var fcInspectionsByBatch = fcInspections.GroupBy(p => p.ProductionBatchId)
                .ToDictionary(g => g.Key, g => g.ToList());
            var fcWeighingsByBatch = fcWeighings.GroupBy(w => w.ProductionBatchId)
                .ToDictionary(g => g.Key, g => g.ToList());

            foreach (var id in forceCompletedBatchIds)
            {
                var b = batchDict[id];
                // 全工量含全部工段（含「入库」0.25 天），对齐工单用料侧口径
                var allSections = b.ProcessGroups
                    .SelectMany(pg => GetSectionsFromProcessGroup(pg)
                        .Select(s => (s.SectionName, s.Sequence)))
                    .ToList();
                var dayMap = await _standardWorkDayService.GetStandardDaysMapAsync();
                b.TotalWorkDays = CalculateTotalWorkDays(allSections, dayMap);
                ComputeTheoreticalOutput(b, groupDiscountRate);
                ComputePreLossOutputQty(b, preLossColdRollRatio, preLossColdDrawRatio,
                    preLossFinalInspectionRatio, preLossFinalInspectionPurchaseRatio);
                ComputeRealtimePreLossOutputQty(b,
                    fcRecordsByBatch.GetValueOrDefault(b.Id) ?? new(),
                    fcInspectionsByBatch.GetValueOrDefault(b.Id) ?? new(),
                    preLossColdRollRatio, preLossColdDrawRatio,
                    preLossFinalInspectionRatio, preLossFinalInspectionPurchaseRatio);
                ComputeRealtimeTheoreticalOutput(b,
                    fcRecordsByBatch.GetValueOrDefault(b.Id) ?? new(),
                    fcInspectionsByBatch.GetValueOrDefault(b.Id) ?? new(),
                    fcWeighingsByBatch.GetValueOrDefault(b.Id) ?? new(),
                    quantityBalanceMinRatio, quantityBalanceMaxRatio);
                // 强制完成批次不判疑问-缺少（IsForceCompleted 短路）
                ComputeCutTracking(b, fcRecordsByBatch.GetValueOrDefault(b.Id) ?? new(),
                    fcInspectionsByBatch.GetValueOrDefault(b.Id) ?? new(), cutDoubtRatio);
                // 产品单支量（依赖批次自身 TotalWeight/TotalQuantity/LengthStatus）
                ComputeProductUnitWeight(b);
            }
        }

        if (activeBatchIds.Count == 0)
        {
            // 全部为强制完成批次：保存后直接返回
            _context.ProductionBatches.UpdateRange(batchDict.Values);
            await _context.SaveChangesAsync();
            return;
        }

        // 4. 一次查出所有活跃批次的生产记录（含定尺明细，定尺跟踪按子表汇总）
        var allRecords = await _context.ProductionRecords
            .Include(r => r.CutLines)
            .Where(r => activeBatchIds.Contains(r.ProductionBatchId))
            .OrderBy(r => r.SequenceNumber)
            .ThenBy(r => r.ExecDate)
            .ToListAsync();
        var recordsByBatch = allRecords.GroupBy(r => r.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 5. 一次查出所有活跃批次的工段委外
        var allOutsources = await _context.SectionOutsources
            .Where(s => activeBatchIds.Contains(s.ProductionBatchId))
            .Select(s => new
            {
                s.Id,
                s.ProductionBatchId,
                s.ProcessGroupId,
                s.SectionName,
                s.SequenceNumber,
                s.ProcessName,
                s.EndProcessGroupId,
                s.EndSectionName,
                s.OutsourceVendor,
                s.SendOutDate,
                s.IsInternal,
                s.Status,
                RecoveryCount = s.OutsourceRecoveries.Count,
                RecoveryWeight = s.OutsourceRecoveries.Sum(r => r.RecoveryWeight ?? 0),
                MaxRecoveryDate = s.OutsourceRecoveries.Select(r => (DateTime?)r.RecoveryDate).Max()
            })
            .OrderBy(s => s.SequenceNumber)
            .ToListAsync();
        var outsourcesByBatch = allOutsources.GroupBy(s => s.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 5b. 一次查出所有活跃批次的全部检验记录（过程 + 成品）：进度口径与单批次刷新一致
        var allInspections = await _context.QualityInspectionRecords
            .Where(p => activeBatchIds.Contains(p.ProductionBatchId))
            .OrderBy(p => p.SequenceNumber)
            .ThenBy(p => p.InspectionDate)
            .ToListAsync();
        var inspectionsByBatch = allInspections.GroupBy(p => p.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 5c. 一次查出所有活跃批次的轧拉坯称重（实时理论成品支的第三类来源）
        var allWeighings = await _context.BatchWeighings
            .Where(w => activeBatchIds.Contains(w.ProductionBatchId))
            .ToListAsync();
        var weighingsByBatch = allWeighings.GroupBy(w => w.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 6. 一次查出所有活跃批次的回收日期
        var recoveryDateLookup = (await _context.OutsourceRecoveries
            .Where(r => activeBatchIds.Contains(r.SectionOutsource.ProductionBatchId))
            .GroupBy(r => r.SectionOutsource.ProductionBatchId)
            .Select(g => new { BatchId = g.Key, MaxDate = g.Max(r => (DateTime?)r.RecoveryDate) })
            .ToListAsync())
            .ToDictionary(r => r.BatchId, r => r.MaxDate);

        // 6b. 一次查出所有活跃批次的仓库入库记录（按 ProductionBatchNo 匹配生产批号）
        var allBatchNos = activeBatchIds
            .Select(id => batchDict[id].ProductionBatchNo)
            .Where(n => n != null)
            .Distinct()
            .ToList();

        // 6a-2. 成品包装日期（主批号或附加批次命中；供「包装入库」工位计入执行进度）
        var packagingDateMap = await GetPackagingDateMapAsync(
            allBatchNos.Where(n => n != null).Select(n => n!).ToList());
        var warehouseBatchEntries = await _context.InventoryBatches
            .Where(ib => ib.ProductionBatchNo != null && allBatchNos.Contains(ib.ProductionBatchNo))
            .Select(ib => new { ib.ProductionBatchNo, ib.MaterialForm, ib.QualityStatus, ib.Specification })
            .Distinct()
            .ToListAsync();

        // 6b-2. 附加生产批号命中（多批号合并入库：主批号外的批号存在 AdditionalBatchEntries）。
        // 附加批号仅成品库使用，故按成品库窄投影取回后内存解析，避免逐批号 OR Contains 造成表达式膨胀。
        // 2026-11-19：生效仓库由 FG 放宽为 FG + FG_STOCK（与入库写入侧守卫同步）。
        var batchNoSet = new HashSet<string>(
            allBatchNos.Where(n => n != null).Select(n => n!), StringComparer.OrdinalIgnoreCase);
        if (batchNoSet.Count > 0)
        {
            var additionalEntriesRaw = await _context.InventoryBatches
                .Where(ib => ib.AdditionalBatchEntries != null
                             && (ib.Warehouse.Code == WarehouseCodes.FinishedGoods
                                 || ib.Warehouse.Code == WarehouseCodes.FinishedStock))
                .Select(ib => new { ib.AdditionalBatchEntries, ib.MaterialForm, ib.QualityStatus, ib.Specification })
                .ToListAsync();

            foreach (var raw in additionalEntriesRaw)
            {
                foreach (var entry in BatchEntryHelper.Parse(raw.AdditionalBatchEntries))
                {
                    if (batchNoSet.Contains(entry.ProductionBatchNo))
                        warehouseBatchEntries.Add(new
                        {
                            ProductionBatchNo = (string?)entry.ProductionBatchNo,
                            raw.MaterialForm,
                            raw.QualityStatus,
                            raw.Specification
                        });
                }
            }
        }

        // 7. 逐批次计算跟踪字段
        foreach (var batchId in activeBatchIds)
        {
            var batch = batchDict[batchId];
            var pgSpecLookup = batch.ProcessGroups.ToDictionary(pg => pg.Id, pg => pg.ManufacturingSpec!);

            var productionRecords = recordsByBatch.GetValueOrDefault(batchId) ?? new();
            var sectionOutsources = outsourcesByBatch.GetValueOrDefault(batchId) ?? new();
            var inspections = inspectionsByBatch.GetValueOrDefault(batchId) ?? new();

            var hasRecords = productionRecords.Count > 0 || sectionOutsources.Count > 0 || inspections.Count > 0;

            // 状态判定优先级：完成（已入库）> 成检 > 在产/未产
            // 普通入库完成判定（规格 ≡ 批次成品规格 + 进度收尾，2026-11-29 口径；无质量档门禁，报废也认）：
            // 且仅当批次路线仍含「普通入库」工段时才认（2026-11-15，与单批次路径同口径）
            var progressGlobalMap = batch.ProcessGroups.BuildGlobalSectionSequenceMap();
            var progressSeq = WarehouseCompletionHelper.ComputeProgressSeq(
                progressGlobalMap,
                productionRecords.Select(r => (r.ProcessGroupId, (string?)r.SectionName)),
                sectionOutsources.Select(s => (s.EndProcessGroupId, (string?)s.EndSectionName)),
                inspections.Select(p => (p.ProcessGroupId, (string?)p.SectionName)));
            var batchInbounds = batch.ProductionBatchNo == null
                ? new List<string?>()
                : warehouseBatchEntries
                    .Where(x => x.ProductionBatchNo != null
                        && string.Equals(x.ProductionBatchNo, batch.ProductionBatchNo, StringComparison.OrdinalIgnoreCase))
                    .Select(x => (string?)x.Specification)
                    .ToList();
            // 对外加工批次只认受托加工库台账，普通入库台账不参与判定
            var hasWarehouse = !WarehouseCompletionHelper.IsEntrustedProcessing(batch)
                && WarehouseCompletionHelper.IsWarehouseInboundCompletesBatch(
                    batch, progressSeq, batchInbounds);
            if (hasWarehouse)
            {
                // 成品已入库 → 完成（2026-10-18 起不再依赖成检到料记录）
                if (batch.Status != BatchStatus.Completed)
                    batch.Status = BatchStatus.Completed;
            }
            else if (batch.Status != BatchStatus.Suspended)
            {
                // 未入库：人工暂停的批次不覆盖状态（对齐单批次刷新路径）
                // 先按"在产/未产"计，ComputeBatchTrackingCore 之后按"到达成检门"再定稿
                batch.Status = hasRecords ? BatchStatus.InProgress : BatchStatus.None;
            }

            // 转换委外列表为命名类型
            var outsourceInfos = sectionOutsources.Select(s => new SectionOutsourceInfo(
                s.Id, 0, s.ProcessGroupId, s.SectionName, s.SequenceNumber,
                s.ProcessName, s.EndProcessGroupId, s.EndSectionName,
                s.OutsourceVendor, s.SendOutDate, s.RecoveryCount,
                s.RecoveryWeight, s.IsInternal, s.MaxRecoveryDate, s.Status
            )).ToList();

            // 公共跟踪计算
            DateTime? latestPackagingDate = batch.ProductionBatchNo != null
                && packagingDateMap.TryGetValue(batch.ProductionBatchNo, out var packagingDates)
                    ? packagingDates.Latest
                    : null;
            var dayMap = await _standardWorkDayService.GetStandardDaysMapAsync();
            var reachedLastStationCompleted = ComputeBatchTrackingCore(batch, pgSpecLookup, productionRecords,
                outsourceInfos, inspections, coldRollCompleteRatio, dayMap, latestPackagingDate,
                weighingsByBatch.GetValueOrDefault(batchId) ?? new());

            // 状态定稿：未入库时，已到达/越过「成检」生产模式 → 成检（对齐单批次刷新路径）
            // 剩余工量不在此归零：检验工段也有标准天数，由 ComputeBatchTrackingCore 按后续工段累加得出
            if (batch.Status != BatchStatus.Suspended && !hasWarehouse
                && ReachedFinalInspectionGate(batch, productionRecords, outsourceInfos, inspections))
            {
                batch.Status = BatchStatus.InFinalInspection;
            }

            // 状态定稿：整批无入库工位时，走完最后一个工位并判定完工 → 直接完成（对齐单批次刷新路径）
            if (batch.Status != BatchStatus.Suspended && !hasWarehouse
                && !HasWarehouseSection(batch) && reachedLastStationCompleted)
            {
                batch.Status = BatchStatus.Completed;
                batch.RemainingWorkDays = 0;
            }

            // 仓库入库覆盖：入库后当前工段为"入库"，无下一工段（批量模式）
            if (hasWarehouse)
            {
                batch.CurrentSectionName = SectionKeys.Warehouse;
                batch.NextSectionName = "-";
                batch.NextProcess = null;
                batch.CorrespondingSpec = null;
                batch.CurrentGroupName = null;
                batch.CurrentEquipmentName = null;
                batch.CurrentSpec = null;
                batch.CurrentOutsource = null;
                batch.CurrentSectionCompleted = null;
                batch.RemainingWorkDays = 0;
            }

            ComputeTheoreticalOutput(batch, groupDiscountRate);
            ComputePreLossOutputQty(batch, preLossColdRollRatio, preLossColdDrawRatio,
                preLossFinalInspectionRatio, preLossFinalInspectionPurchaseRatio);
            ComputeRealtimePreLossOutputQty(batch, productionRecords, inspections,
                preLossColdRollRatio, preLossColdDrawRatio,
                preLossFinalInspectionRatio, preLossFinalInspectionPurchaseRatio);

            // 实时理论成品支/重（三类来源按全局工序序取最新）
            ComputeRealtimeTheoreticalOutput(batch, productionRecords, inspections,
                weighingsByBatch.GetValueOrDefault(batchId) ?? new(),
                quantityBalanceMinRatio, quantityBalanceMaxRatio);

            // 定尺跟踪计算（依赖投料理论成品支）
            ComputeCutTracking(batch, productionRecords, inspections, cutDoubtRatio);
            ComputeProductUnitWeight(batch);
        }

        _context.ProductionBatches.UpdateRange(batchDict.Values);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// 公共跟踪计算核心（两个批次模式下共享）
    /// 计算：当前工段/生产模式/设备/委外/规格、截止执行日、完工状态、下一工段、剩余工量、全工量
    ///
    /// </summary>
    /// <returns>
    /// 是否「已执行到全局最后一个工位且该工位判定完工」——供无入库工位批次据此直接判定完成
    /// （2026-11-03：入库工位必须位于末位，无入库工位的批次以末工位完工为完成信号）。
    /// </returns>
    /// <summary>
    /// 「下一生产模式」= 本批次内序号严格 +1 的那个生产模式（ProcessGroup.SequenceNumber）。
    /// 与「下一工段所在生产模式」不同：不随工段走，缺号即 null（显示「-」）。
    /// 未投产（当前生产模式为空）→ 取序号最小的首个生产模式；全部完成 → 无更大序号 → null。
    /// </summary>
    private static string? ResolveNextProcessBySequence(ProductionBatch batch, string? currentProcessName)
    {
        var groups = batch.ProcessGroups;
        if (string.IsNullOrEmpty(currentProcessName))
            return groups.OrderBy(pg => pg.SequenceNumber).Select(pg => pg.ProcessName).FirstOrDefault();

        var currentPg = groups.FirstOrDefault(pg =>
            string.Equals(pg.ProcessName, currentProcessName, StringComparison.OrdinalIgnoreCase));
        if (currentPg == null) return null;

        return groups
            .Where(pg => pg.SequenceNumber == currentPg.SequenceNumber + 1)
            .Select(pg => pg.ProcessName)
            .FirstOrDefault();
    }

    private static bool ComputeBatchTrackingCore(
        ProductionBatch batch,
        Dictionary<int, string> pgSpecLookup,
        List<ProductionRecord> productionRecords,
        List<SectionOutsourceInfo> sectionOutsources,
        List<QualityInspectionRecord> inspections,
        decimal coldRollCompleteRatio,
        Dictionary<string, double> dayMap,
        DateTime? latestPackagingDate = null,
        List<BatchWeighing>? weighings = null)
    {
        // 生产模式内部工段序号各自从 1 开始，跨模式进度比较一律换算为「全局工位号」
        var globalSeqMap = batch.ProcessGroups.BuildGlobalSectionSequenceMap();

        // 在所有记录中找全局工位号最大的记录（同号时取日期更晚者）
        var bestRecord = productionRecords
            .Select(r => new { Record = r, Seq = globalSeqMap.GetGlobalSectionSequence(r.ProcessGroupId, r.SectionName) ?? -1 })
            .Where(x => x.Seq >= 0)
            .OrderByDescending(x => x.Seq)
            .ThenByDescending(x => x.Record.ExecDate)
            .FirstOrDefault();
        ProductionRecord? maxSeqRecord = bestRecord?.Record;

        // 委外执行到「截止加工工段」：按截止工位的全局序号排位（多工段区间一次推进多个工位）；
        // 同一工位多家分包时（V5.117/V5.118）取发出日期最新的一条（同日按 Id 降序）
        var bestOutsource = sectionOutsources
            .Select(s => new { Record = s, Seq = globalSeqMap.GetGlobalSectionSequence(s.EndProcessGroupId, s.EndSectionName) ?? -1 })
            .Where(x => x.Seq >= 0)
            .OrderByDescending(x => x.Seq)
            .ThenByDescending(x => x.Record.SendOutDate)
            .ThenByDescending(x => x.Record.Id)
            .FirstOrDefault();
        var maxSeqOutsource = bestOutsource?.Record;

        var bestInspection = inspections
            .Select(p => new { Record = p, Seq = globalSeqMap.GetGlobalSectionSequence(p.ProcessGroupId ?? 0, p.SectionName) ?? -1 })
            .Where(x => x.Seq >= 0)
            .OrderByDescending(x => x.Seq)
            .ThenByDescending(x => x.Record.InspectionDate)
            .FirstOrDefault();
        QualityInspectionRecord? maxSeqInspection = bestInspection?.Record;

        int maxRecordSeq = bestRecord?.Seq ?? -1;
        int maxOutsourceSeq = bestOutsource?.Seq ?? -1;
        int maxInspectionSeq = bestInspection?.Seq ?? -1;

        // 成品包装：批次生产模式含「包装」工段且有包装记录时，该工位计入执行进度
        var packingSection = latestPackagingDate.HasValue ? FindPackingSection(batch, globalSeqMap) : null;
        int maxPackingSeq = packingSection?.Sequence ?? -1;

        // 四取最大（生产记录〔含去油/酸洗行〕/ 工段委外 / 全部检验记录 / 成品包装）
        int overallMaxSeq = Math.Max(Math.Max(Math.Max(maxRecordSeq, maxOutsourceSeq), maxInspectionSeq), maxPackingSeq);

        // ====== 当前工段是否完工（前移：完工后当前设备/委外均清空） ======
        if (overallMaxSeq < 0)
        {
            batch.CurrentSectionCompleted = null;
        }
        else if (overallMaxSeq == maxRecordSeq && IsDeformationSection(maxSeqRecord?.SectionName))
        {
            // 冷轧/冷拔/其它变形（变形三工段）：生产记录重量 + Σ纯合格回收重量(RecoveryWeight，不含未加工退回)
            // ≥ 有效原料重量 × ColdRollCompleteRatio（默认 95%）才算完工。
            // 2026-11-03：冷拔、其它变形补同口径（原先只判冷轧，另两者「有记录即完工」）。
            var pgId = maxSeqRecord!.ProcessGroupId;
            var sectionKey = maxSeqRecord.SectionName;
            var producedWeight = productionRecords
                .Where(r => r.ProcessGroupId == pgId && r.SectionName == sectionKey && r.Weight.HasValue)
                .Sum(r => r.Weight!.Value);
            // 委外回收按区间覆盖：该工位落在某条委外区间内（含单工段）即计入其正常回收重量
            var recordSeq = globalSeqMap.GetGlobalSectionSequence(pgId, sectionKey);
            var recoveredWeight = recordSeq == null
                ? 0m
                : sectionOutsources
                    .Where(o =>
                    {
                        var s = globalSeqMap.GetGlobalSectionSequence(o.ProcessGroupId, o.SectionName);
                        var e = globalSeqMap.GetGlobalSectionSequence(o.EndProcessGroupId, o.EndSectionName);
                        return s.HasValue && e.HasValue && recordSeq.Value >= s.Value && recordSeq.Value <= e.Value;
                    })
                    .Sum(o => o.RecoveryWeight);
            var totalWeight = producedWeight + recoveredWeight;
            // 2026-12-14：基准重量改用支数锚点（与进度卡 GetTrackingVisualAsync 同口径），
            // 无有效锚点时回退 批次有效重量/投料重量。
            var baseWeight = ResolveDeformationBaseWeight(batch, pgId, sectionKey,
                productionRecords, weighings, inspections);
            var threshold = baseWeight * coldRollCompleteRatio;
            batch.CurrentSectionCompleted = totalWeight >= threshold;
        }
        else if (overallMaxSeq == maxOutsourceSeq)
        {
            if (maxSeqOutsource != null && maxSeqOutsource.IsInternal)
            {
                // 厂内虚拟发外（IsInternal）只作位置标记：2026-12-16 起可与同工位生产/检验记录并存——
                // 已有同工位记录时按记录口径判完工（去油/酸洗看是否出缸 CompletedDate；其它工段有记录即完工），
                // 无记录即未完工，不受委外单状态（免回收）影响。
                if (overallMaxSeq == maxRecordSeq && IsPicklingSection(maxSeqRecord?.SectionName))
                    batch.CurrentSectionCompleted = maxSeqRecord?.CompletedDate != null;
                else
                    batch.CurrentSectionCompleted = overallMaxSeq == maxRecordSeq || overallMaxSeq == maxInspectionSeq;
            }
            else
            {
                // 工段委外：回收重量（正常回收 + 未加工退回）≥ 发出重量 × OutsourceRecoveryRatio（默认 97%）才算完工。
                // 2026-11-03 起与进度卡 SectionStatus.Completed 统一口径（原「有回收即完工」会与进度卡不一致），
                // 部分回收（未达阈值）仍视为该工段在生产中。
                batch.CurrentSectionCompleted = maxSeqOutsource != null
                    && maxSeqOutsource.Status == SectionOutsourceStatus.Recovered;
            }
        }
        else if (overallMaxSeq == maxRecordSeq && IsPicklingSection(maxSeqRecord?.SectionName))
        {
            // 去油/酸洗：CompletedDate 为空表示仍在浸泡中（未完工），有值即完工
            batch.CurrentSectionCompleted = maxSeqRecord?.CompletedDate != null;
        }
        else if (overallMaxSeq == maxPackingSeq && packingSection.HasValue)
        {
            // 成品包装：有包装记录即「包装入库」工位完工（数据源只提供日期，无支数/重量判据）
            batch.CurrentSectionCompleted = true;
        }
        else
        {
            // 其它工段（含全部检验项）：有记录即完工
            batch.CurrentSectionCompleted = true;
        }

        // ====== 截止执行日：生产〔含去油/酸洗〕/委外/全部检验记录 三路日期取最大 ======
        // 委外/酸洗日期口径（A）：已完工取回收日/出缸日，未完工取发出日/入缸日
        var maxSeqRecordDate = maxSeqRecord != null && IsPicklingSection(maxSeqRecord.SectionName)
            ? (maxSeqRecord.CompletedDate ?? maxSeqRecord.ExecDate)
            : maxSeqRecord?.ExecDate;
        batch.CurrentExecDate = new[]
        {
            maxSeqRecordDate,
            (maxSeqOutsource?.RecoveryCount > 0 && maxSeqOutsource?.MaxRecoveryDate is { } outRecDate) ? outRecDate : maxSeqOutsource?.SendOutDate,
            maxSeqInspection?.InspectionDate,
            maxPackingSeq >= 0 ? latestPackagingDate : null
        }.Max();

        // ====== 当前工段/生产模式/规格（按 overallMaxSeq 唯一归因，与下一工段/剩余工量同口径） ======
        if (overallMaxSeq == maxRecordSeq)
        {
            batch.CurrentGroupName = maxSeqRecord?.ProcessName;
            batch.CurrentSectionName = maxSeqRecord?.SectionName;
            batch.CurrentSpec = maxSeqRecord != null
                ? pgSpecLookup.GetValueOrDefault(maxSeqRecord.ProcessGroupId)
                : null;
        }
        else if (overallMaxSeq == maxOutsourceSeq)
        {
            // 多工段区间归因到「截止加工位置」（生产模式/工段/规格同口径）
            var endPgId = maxSeqOutsource!.EndProcessGroupId > 0 ? maxSeqOutsource.EndProcessGroupId : maxSeqOutsource.ProcessGroupId;
            var endPg = batch.ProcessGroups.FirstOrDefault(pg => pg.Id == endPgId);
            batch.CurrentGroupName = endPg?.ProcessName ?? maxSeqOutsource.ProcessName;
            batch.CurrentSectionName = SectionKeys.ToKey(maxSeqOutsource.EndSectionName) ?? maxSeqOutsource.EndSectionName;
            batch.CurrentSpec = pgSpecLookup.GetValueOrDefault(endPgId);
        }
        else if (overallMaxSeq == maxPackingSeq && packingSection.HasValue)
        {
            // 成品包装：当前工段 = 「包装入库」（归因到含该工段的生产模式）
            var packingPg = batch.ProcessGroups.FirstOrDefault(pg => pg.Id == packingSection.Value.ProcessGroupId);
            batch.CurrentGroupName = packingPg?.ProcessName;
            batch.CurrentSectionName = SectionKeys.Packing;
            batch.CurrentSpec = packingPg != null ? pgSpecLookup.GetValueOrDefault(packingPg.Id) : null;
        }
        else
        {
            batch.CurrentGroupName = maxSeqInspection?.ProcessName;
            // 2026-11-02：存量成品检验记录存老枚举名（VisualInspection）→ 归一为工段 Key（表检），
            // 否则列表/进度卡会把原始英文枚举名当工段显示出来
            batch.CurrentSectionName = maxSeqInspection != null
                ? InspectionItemDefs.ToSectionKey(maxSeqInspection.SectionName)
                : null;
            batch.CurrentSpec = maxSeqInspection != null
                ? pgSpecLookup.GetValueOrDefault(maxSeqInspection.ProcessGroupId ?? 0)
                : null;
        }

        // ====== 当前设备 / 当前委外（独立维度互不覆盖；工段完工后均清空） ======
        if (batch.CurrentSectionCompleted == true)
        {
            batch.CurrentEquipmentName = null;
            batch.CurrentOutsource = null;
        }
        else
        {
            // 当前设备：生产记录〔含去油/酸洗行〕中序号最大者的设备名
            //（2026-11-01：检验记录已无「检验设备」字段，不再参与当前设备判定）
            batch.CurrentEquipmentName = maxRecordSeq >= 0 && !string.IsNullOrWhiteSpace(maxSeqRecord?.EquipmentName)
                ? maxSeqRecord!.EquipmentName
                : null;

            // 当前委外：序号最大的委外记录，未达回收阈值（含部分回收）即显示单位（与完工判定同源）
            // 2026-12-16：厂内虚拟发外（IsInternal）与生产/检验记录并存时，按进度卡同一口径——
            // 该委外截止工位（位置标记所在工位）已有生产记录或检验记录即不显示厂内单位；
            // 仅在无记录、纯作「当前位置」标记时显示（此时设备列通常为空）。
            var internalOutsourceCoveredByRecord = false;
            if (maxSeqOutsource is { IsInternal: true })
            {
                var endPgId = maxSeqOutsource.EndProcessGroupId > 0
                    ? maxSeqOutsource.EndProcessGroupId
                    : maxSeqOutsource.ProcessGroupId;
                var endSectionKey = SectionKeys.ToKey(maxSeqOutsource.EndSectionName)
                    ?? InspectionItemDefs.ToSectionKey(maxSeqOutsource.EndSectionName);
                if (endSectionKey != null)
                {
                    internalOutsourceCoveredByRecord =
                        productionRecords.Any(r => r.ProcessGroupId == endPgId
                            && string.Equals(
                                SectionKeys.ToKey(r.SectionName) ?? InspectionItemDefs.ToSectionKey(r.SectionName),
                                endSectionKey, StringComparison.OrdinalIgnoreCase))
                        || inspections.Any(p => (p.ProcessGroupId ?? 0) == endPgId
                            && string.Equals(
                                SectionKeys.ToKey(p.SectionName) ?? InspectionItemDefs.ToSectionKey(p.SectionName),
                                endSectionKey, StringComparison.OrdinalIgnoreCase));
                }
            }
            batch.CurrentOutsource = maxSeqOutsource != null
                && maxSeqOutsource.Status != SectionOutsourceStatus.Recovered
                && !(maxSeqOutsource.IsInternal && internalOutsourceCoveredByRecord)
                ? maxSeqOutsource.OutsourceVendor
                : null;
        }

        // ====== 下一工段 / 对应规格（统一用全局工位号，保证跨生产模式连续） ======
        var allSections = batch.ProcessGroups
            .SelectMany(pg => GetSectionsFromProcessGroup(pg)
                .Select(s => new
                {
                    pgId = pg.Id,
                    s.SectionName,
                    Sequence = globalSeqMap.GetGlobalSectionSequence(pg.Id, s.SectionName) ?? 0
                }))
            .Where(s => s.Sequence > 0)
            .OrderBy(s => s.Sequence)
            .ToList();

        if (overallMaxSeq < 0)
        {
            // 未开始生产：取第一生产模式（SequenceNumber=1）的最小工段
            var firstPg = batch.ProcessGroups
                .OrderBy(pg => pg.SequenceNumber)
                .FirstOrDefault();
            if (firstPg != null)
            {
                var firstSections = firstPg.GetNonEmptySectionKeys();
                var firstSection = firstSections.OrderBy(s => s.SequenceNumber).FirstOrDefault();
                batch.NextSectionName = firstSection.SectionKey;
                batch.CorrespondingSpec = firstPg.ManufacturingSpec;
            }
            else
            {
                batch.NextSectionName = null;
                batch.CorrespondingSpec = null;
            }
        }
        else
        {
            int nextSeq = overallMaxSeq + 1;
            var nextSection = allSections.FirstOrDefault(s => s.Sequence == nextSeq);
            batch.NextSectionName = nextSection != null ? SectionKeys.ToKey(nextSection.SectionName) : null;
            batch.CorrespondingSpec = nextSection != null
                ? pgSpecLookup.GetValueOrDefault(nextSection.pgId)
                : null;
        }

        // 下一生产模式：按「现生产模式序号 + 1」取本批次内的下一个生产模式（不再是下一工段所在模式）
        batch.NextProcess = ResolveNextProcessBySequence(batch, batch.CurrentGroupName);

        // ====== 剩余工量计算（含全部工段，含「入库」0.25 天） ======
        var sectionTuples = allSections
            .Select(s => (s.SectionName, s.Sequence))
            .ToList();
        batch.RemainingWorkDays = CalculateRemainingWorkDays(
            batch.Status,
            batch.CurrentSectionCompleted,
            overallMaxSeq,
            sectionTuples,
            dayMap);

        // ====== 全工量计算 ======
        batch.TotalWorkDays = CalculateTotalWorkDays(sectionTuples, dayMap);

        // ====== 是否走完最后一个工位（含入库工位；调用方按「整批无入库工位」决定是否据此完成） ======
        // allSections 已按全局工位号升序，末项即全局最后一个工位。
        var lastGlobalSeq = allSections.Count > 0 ? allSections[^1].Sequence : -1;
        return overallMaxSeq >= 0
            && overallMaxSeq == lastGlobalSeq
            && batch.CurrentSectionCompleted == true;
    }

    // ========== 跨批次查询 ==========

    public async Task<PagedResult<ProductionRecordDto>> GetAllProductionRecordsAsync(QueryParams query)
    {
        var queryable = _context.ProductionRecords
            .AsNoTracking()
            .Include(r => r.ProductionBatch)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            queryable = queryable.Where(r => (r.ProductionBatchNo != null && r.ProductionBatchNo.Contains(query.Keyword))
                || (r.ProductionBatch.WorkOrderNo != null && r.ProductionBatch.WorkOrderNo.Contains(query.Keyword))
                || (r.ProductionBatch.SalesOrderNo != null && r.ProductionBatch.SalesOrderNo.Contains(query.Keyword))
                || r.ProcessName.Contains(query.Keyword)
                || r.SectionName.Contains(query.Keyword)
                || (r.ManufacturingSpec != null && r.ManufacturingSpec.Contains(query.Keyword))
                || (r.EquipmentName != null && r.EquipmentName.Contains(query.Keyword))
                || (r.Operator != null && r.Operator.Contains(query.Keyword))
                || (r.Shift != null && r.Shift.Contains(query.Keyword))
                || (r.TagNo != null && r.TagNo.Contains(query.Keyword))
                || (r.PlantGrade != null && r.PlantGrade.Contains(query.Keyword))
                || (r.Remark != null && r.Remark.Contains(query.Keyword))
                || (r.UncutRemainderRemark != null && r.UncutRemainderRemark.Contains(query.Keyword))
                || (r.CompletedOperator != null && r.CompletedOperator.Contains(query.Keyword))
                || (r.CompletedRemark != null && r.CompletedRemark.Contains(query.Keyword))
                || (r.DataSource != null && r.DataSource.Contains(query.Keyword))
                || (r.CompletedDataSource != null && r.CompletedDataSource.Contains(query.Keyword)));
        }

        if (query.ExecDateFrom.HasValue)
            queryable = queryable.Where(r => r.ExecDate >= query.ExecDateFrom.Value);

        if (query.ExecDateTo.HasValue)
            queryable = queryable.Where(r => r.ExecDate < query.ExecDateTo.Value.AddDays(1));

        // 处理批次导航属性筛选（ProductionRecord 实体无 WorkOrderNo/SalesOrderNo 属性，ApplyFilters 反射不到；
        // ProductionBatchNo 已于 2026-11-03 落为实体列，此处保留显式翻译以维持原有筛选语义）
        if (query.Filters != null)
        {
            var batchNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ProductionBatchNo", StringComparison.OrdinalIgnoreCase));
            if (batchNoFilter != null && batchNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.ProductionBatchNo != null
                    && batchNoFilter.Values.Contains(r.ProductionBatchNo));
                query.Filters.Remove(batchNoFilter);
            }

            var workOrderNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("WorkOrderNo", StringComparison.OrdinalIgnoreCase));
            if (workOrderNoFilter != null && workOrderNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.ProductionBatch != null
                    && r.ProductionBatch.WorkOrderNo != null
                    && workOrderNoFilter.Values.Contains(r.ProductionBatch.WorkOrderNo));
                query.Filters.Remove(workOrderNoFilter);
            }

            var salesOrderNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("SalesOrderNo", StringComparison.OrdinalIgnoreCase));
            if (salesOrderNoFilter != null && salesOrderNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.ProductionBatch != null
                    && r.ProductionBatch.SalesOrderNo != null
                    && salesOrderNoFilter.Values.Contains(r.ProductionBatch.SalesOrderNo));
                query.Filters.Remove(salesOrderNoFilter);
            }

            // 出缸状态为 DTO 计算属性（ProductionRecord 实体无该字段），此处手工翻译后摘除，避免 ApplyFilters 静默跳过
            var outTankFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("OutTankStatus", StringComparison.OrdinalIgnoreCase));
            if (outTankFilter != null && outTankFilter.Values?.Count > 0)
            {
                var wantsCompleted = outTankFilter.Values.Any(v => string.Equals(v, nameof(PicklingStatus.Completed), StringComparison.OrdinalIgnoreCase));
                var wantsSoaking = outTankFilter.Values.Any(v => string.Equals(v, nameof(PicklingStatus.Soaking), StringComparison.OrdinalIgnoreCase));

                if (wantsCompleted && !wantsSoaking)
                    queryable = queryable.Where(r => (r.SectionName == SectionKeys.Degrease || r.SectionName == SectionKeys.Pickle) && r.CompletedDate != null);
                else if (wantsSoaking && !wantsCompleted)
                    queryable = queryable.Where(r => (r.SectionName == SectionKeys.Degrease || r.SectionName == SectionKeys.Pickle) && r.CompletedDate == null);

                query.Filters.Remove(outTankFilter);
            }
        }

        queryable = queryable.ApplyFilters(query.Filters);
        var totalCount = await queryable.CountAsync();

        queryable = ApplySorting(queryable, query.SortBy ?? "createdtime", query.IsDescending);

        var items = (await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(r => new
            {
                r.Id,
                r.ProductionBatchId,
                r.ProcessGroupId,
                r.ProcessName,
                r.ManufacturingSpec,
                r.SectionName,
                r.SequenceNumber,
                r.ExecDate,
                r.EquipmentName,
                r.Operator,
                r.Shift,
                r.Quantity,
                r.Weight,
                r.ProductStatus,
                r.UncutRemainderRemark,
                CutLines = r.CutLines
                    .OrderBy(c => c.SortOrder)
                    .Select(c => new ProductionRecordCutLineDto
                    {
                        Id = c.Id,
                        FinishedCutLength = c.FinishedCutLength,
                        PostCutQuantity = c.PostCutQuantity,
                        IsPreCut = c.IsPreCut,
                        SortOrder = c.SortOrder,
                        Remark = c.Remark,
                        ProcessGroupId = c.ProcessGroupId,
                        ProcessName = c.ProcessName,
                        ManufacturingSpec = c.ManufacturingSpec
                    })
                    .ToList(),
                r.TagNo,
                r.PlantGrade,
                r.Remark,
                r.CompletedDate,
                r.CompletedOperator,
                r.CompletedShift,
                r.CompletedRemark,
                r.CompletedDataSource,
                r.DataSource,
                ProductionBatchNo = r.ProductionBatchNo,
                WorkOrderNo = r.ProductionBatch.WorkOrderNo,
                SalesOrderNo = r.ProductionBatch.SalesOrderNo,
                AttachmentCount = r.Attachments.Count,
                r.CreatedTime,
                r.UpdatedTime
            })
            .ToListAsync())
            .Select(r => new ProductionRecordDto
            {
                Id = r.Id,
                ProductionBatchId = r.ProductionBatchId,
                ProcessGroupId = r.ProcessGroupId,
                ProcessName = r.ProcessName,
                ManufacturingSpec = r.ManufacturingSpec,
                SectionName = r.SectionName,
                SequenceNumber = r.SequenceNumber,
                ExecDate = r.ExecDate,
                EquipmentName = r.EquipmentName,
                Operator = r.Operator,
                Shift = EnumHelper.TryParse<ShiftType>(r.Shift),
                Quantity = r.Quantity,
                Weight = r.Weight,
                ProductStatus = r.ProductStatus,
                UncutRemainderRemark = r.UncutRemainderRemark,
                CutLines = r.CutLines,
                AttachmentCount = r.AttachmentCount,
                TagNo = r.TagNo,
                PlantGrade = r.PlantGrade,
                Remark = r.Remark,
                CompletedDate = r.CompletedDate,
                CompletedOperator = r.CompletedOperator,
                CompletedShift = EnumHelper.TryParse<ShiftType>(r.CompletedShift),
                CompletedRemark = r.CompletedRemark,
                CompletedDataSource = r.CompletedDataSource,
                DataSource = r.DataSource,
                ProductionBatchNo = r.ProductionBatchNo,
                WorkOrderNo = r.WorkOrderNo,
                SalesOrderNo = r.SalesOrderNo,
                CreatedTime = r.CreatedTime,
                UpdatedTime = r.UpdatedTime
            })
            .ToList();

        return new PagedResult<ProductionRecordDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 定尺明细列表的查询中间类型（公共属性供 <see cref="QueryableExtensions.ApplyFilters{T}"/> 反射）
    /// </summary>
    private sealed class CutLineRow
    {
        public int Id { get; set; }
        public int ProductionRecordId { get; set; }
        public int ProductionBatchId { get; set; }
        public string? ProductionBatchNo { get; set; }
        public string? WorkOrderNo { get; set; }
        public string? SalesOrderNo { get; set; }
        public int ProcessGroupId { get; set; }
        public string? ProcessName { get; set; }
        public string? ManufacturingSpec { get; set; }
        public string? SectionName { get; set; }
        public int SequenceNumber { get; set; }
        public DateTime ExecDate { get; set; }
        public string? Shift { get; set; }
        public string? EquipmentName { get; set; }
        public string? Operator { get; set; }
        public int? Quantity { get; set; }
        public decimal? Weight { get; set; }
        public string? ProductStatus { get; set; }
        public string? PlantGrade { get; set; }
        public string? TagNo { get; set; }
        public decimal FinishedCutLength { get; set; }
        public int? PostCutQuantity { get; set; }
        public bool? IsPreCut { get; set; }
        public int SortOrder { get; set; }
        public string? Remark { get; set; }
        public DateTimeOffset CreatedTime { get; set; }
        public DateTimeOffset UpdatedTime { get; set; }
    }

    /// <summary>
    /// 定尺明细排序白名单（未知键回落 CreatedTime 降序）
    /// </summary>
    private static IQueryable<CutLineRow> ApplyCutLineSorting(IQueryable<CutLineRow> queryable, string? sortBy, bool isDescending)
    {
        var key = sortBy?.Trim().ToLowerInvariant();
        return key switch
        {
            "finishedcutlength" => isDescending
                ? queryable.OrderByDescending(x => x.FinishedCutLength).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.FinishedCutLength).ThenBy(x => x.Id),
            "postcutquantity" => isDescending
                ? queryable.OrderByDescending(x => x.PostCutQuantity).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.PostCutQuantity).ThenBy(x => x.Id),
            "sortorder" => isDescending
                ? queryable.OrderByDescending(x => x.SortOrder).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.SortOrder).ThenBy(x => x.Id),
            "execdate" => isDescending
                ? queryable.OrderByDescending(x => x.ExecDate).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.ExecDate).ThenBy(x => x.Id),
            "productionbatchno" => isDescending
                ? queryable.OrderByDescending(x => x.ProductionBatchNo).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.ProductionBatchNo).ThenBy(x => x.Id),
            "workorderno" => isDescending
                ? queryable.OrderByDescending(x => x.WorkOrderNo).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.WorkOrderNo).ThenBy(x => x.Id),
            "salesorderno" => isDescending
                ? queryable.OrderByDescending(x => x.SalesOrderNo).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.SalesOrderNo).ThenBy(x => x.Id),
            "processname" => isDescending
                ? queryable.OrderByDescending(x => x.ProcessName).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.ProcessName).ThenBy(x => x.Id),
            "manufacturingspec" => isDescending
                ? queryable.OrderByDescending(x => x.ManufacturingSpec).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.ManufacturingSpec).ThenBy(x => x.Id),
            "sectionname" => isDescending
                ? queryable.OrderByDescending(x => x.SectionName).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.SectionName).ThenBy(x => x.Id),
            "sequencenumber" => isDescending
                ? queryable.OrderByDescending(x => x.SequenceNumber).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.SequenceNumber).ThenBy(x => x.Id),
            "equipmentname" => isDescending
                ? queryable.OrderByDescending(x => x.EquipmentName).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.EquipmentName).ThenBy(x => x.Id),
            "operator" => isDescending
                ? queryable.OrderByDescending(x => x.Operator).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.Operator).ThenBy(x => x.Id),
            "quantity" => isDescending
                ? queryable.OrderByDescending(x => x.Quantity).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.Quantity).ThenBy(x => x.Id),
            "weight" => isDescending
                ? queryable.OrderByDescending(x => x.Weight).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.Weight).ThenBy(x => x.Id),
            "plantgrade" => isDescending
                ? queryable.OrderByDescending(x => x.PlantGrade).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.PlantGrade).ThenBy(x => x.Id),
            "productstatus" => isDescending
                ? queryable.OrderByDescending(x => x.ProductStatus).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.ProductStatus).ThenBy(x => x.Id),
            "shift" => isDescending
                ? queryable.OrderByDescending(x => x.Shift).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.Shift).ThenBy(x => x.Id),
            "isprecut" => isDescending
                ? queryable.OrderByDescending(x => x.IsPreCut).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.IsPreCut).ThenBy(x => x.Id),
            "tagno" => isDescending
                ? queryable.OrderByDescending(x => x.TagNo).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.TagNo).ThenBy(x => x.Id),
            "remark" => isDescending
                ? queryable.OrderByDescending(x => x.Remark).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.Remark).ThenBy(x => x.Id),
            "updatedtime" => isDescending
                ? queryable.OrderByDescending(x => x.UpdatedTime).ThenBy(x => x.Id)
                : queryable.OrderBy(x => x.UpdatedTime).ThenBy(x => x.Id),
            _ => queryable.OrderByDescending(x => x.CreatedTime).ThenByDescending(x => x.Id)
        };
    }

    /// <summary>
    /// 跨批次查询所有定尺切割明细（平铺：一行 = 一条定尺行 + 父记录执行上下文），
    /// 供「定尺数据」独立只读页面使用
    /// </summary>
    public async Task<PagedResult<ProductionRecordCutLineListDto>> GetAllCutLinesAsync(QueryParams query)
    {
        var joined = from c in _context.ProductionRecordCutLines.AsNoTracking()
                     join r in _context.ProductionRecords.AsNoTracking() on c.ProductionRecordId equals r.Id
                     select new { c, r };

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            joined = joined.Where(x =>
                (x.c.ProductionBatchNo != null && x.c.ProductionBatchNo.Contains(kw))
                || (x.r.ProductionBatch.WorkOrderNo != null && x.r.ProductionBatch.WorkOrderNo.Contains(kw))
                || (x.r.ProductionBatch.SalesOrderNo != null && x.r.ProductionBatch.SalesOrderNo.Contains(kw))
                || x.c.ProcessName.Contains(kw)
                || (x.c.ManufacturingSpec != null && x.c.ManufacturingSpec.Contains(kw))
                || (x.c.Remark != null && x.c.Remark.Contains(kw))
                || (x.r.EquipmentName != null && x.r.EquipmentName.Contains(kw))
                || (x.r.Operator != null && x.r.Operator.Contains(kw))
                || (x.r.TagNo != null && x.r.TagNo.Contains(kw))
                || (x.r.PlantGrade != null && x.r.PlantGrade.Contains(kw)));
        }

        if (query.ExecDateFrom.HasValue)
            joined = joined.Where(x => x.r.ExecDate >= query.ExecDateFrom.Value);

        if (query.ExecDateTo.HasValue)
            joined = joined.Where(x => x.r.ExecDate < query.ExecDateTo.Value.AddDays(1));

        if (query.CutLengthFrom.HasValue)
            joined = joined.Where(x => x.c.FinishedCutLength >= query.CutLengthFrom.Value);

        if (query.CutLengthTo.HasValue)
            joined = joined.Where(x => x.c.FinishedCutLength <= query.CutLengthTo.Value);

        var queryable = joined.Select(x => new CutLineRow
        {
            Id = x.c.Id,
            ProductionRecordId = x.c.ProductionRecordId,
            ProductionBatchId = x.r.ProductionBatchId,
            ProductionBatchNo = x.c.ProductionBatchNo,
            WorkOrderNo = x.r.ProductionBatch.WorkOrderNo,
            SalesOrderNo = x.r.ProductionBatch.SalesOrderNo,
            ProcessGroupId = x.c.ProcessGroupId,
            ProcessName = x.c.ProcessName,
            ManufacturingSpec = x.c.ManufacturingSpec,
            SectionName = x.r.SectionName,
            SequenceNumber = x.r.SequenceNumber,
            ExecDate = x.r.ExecDate,
            Shift = x.r.Shift,
            EquipmentName = x.r.EquipmentName,
            Operator = x.r.Operator,
            Quantity = x.r.Quantity,
            Weight = x.r.Weight,
            ProductStatus = x.r.ProductStatus,
            PlantGrade = x.r.PlantGrade,
            TagNo = x.r.TagNo,
            FinishedCutLength = x.c.FinishedCutLength,
            PostCutQuantity = x.c.PostCutQuantity,
            IsPreCut = x.c.IsPreCut,
            SortOrder = x.c.SortOrder,
            Remark = x.c.Remark,
            CreatedTime = x.c.CreatedTime,
            UpdatedTime = x.c.UpdatedTime
        });

        queryable = queryable.ApplyFilters(query.Filters);

        var totalCount = await queryable.CountAsync();
        queryable = ApplyCutLineSorting(queryable, query.SortBy, query.IsDescending);

        var rows = await queryable.Skip(query.Skip).Take(query.PageSize).ToListAsync();

        var items = rows.Select(r => new ProductionRecordCutLineListDto
        {
            Id = r.Id,
            ProductionRecordId = r.ProductionRecordId,
            ProductionBatchId = r.ProductionBatchId,
            ProductionBatchNo = r.ProductionBatchNo,
            WorkOrderNo = r.WorkOrderNo,
            SalesOrderNo = r.SalesOrderNo,
            ProcessGroupId = r.ProcessGroupId,
            ProcessName = r.ProcessName,
            ManufacturingSpec = r.ManufacturingSpec,
            PlantGrade = r.PlantGrade,
            TagNo = r.TagNo,
            ProductStatus = r.ProductStatus,
            SectionName = r.SectionName,
            SequenceNumber = r.SequenceNumber,
            ExecDate = r.ExecDate,
            Shift = EnumHelper.TryParse<ShiftType>(r.Shift),
            EquipmentName = r.EquipmentName,
            Operator = r.Operator,
            Quantity = r.Quantity,
            Weight = r.Weight,
            FinishedCutLength = r.FinishedCutLength,
            PostCutQuantity = r.PostCutQuantity,
            IsPreCut = r.IsPreCut,
            SortOrder = r.SortOrder,
            Remark = r.Remark,
            CreatedTime = r.CreatedTime,
            UpdatedTime = r.UpdatedTime
        }).ToList();

        return new PagedResult<ProductionRecordCutLineListDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<List<ProductionRecordDto>> GetAllProductionRecordListAsync()
    {
        var raw = await _context.ProductionRecords
            .AsNoTracking()
            .Include(r => r.ProductionBatch)
            .OrderByDescending(r => r.CreatedTime)
            .Select(r => new
            {
                r.Id,
                r.ProductionBatchId,
                r.ProcessGroupId,
                r.ProcessName,
                r.ManufacturingSpec,
                r.SectionName,
                r.SequenceNumber,
                r.ExecDate,
                r.EquipmentName,
                r.Operator,
                r.Shift,
                r.Quantity,
                r.Weight,
                r.ProductStatus,
                r.UncutRemainderRemark,
                CutLines = r.CutLines
                    .OrderBy(c => c.SortOrder)
                    .Select(c => new ProductionRecordCutLineDto
                    {
                        Id = c.Id,
                        FinishedCutLength = c.FinishedCutLength,
                        PostCutQuantity = c.PostCutQuantity,
                        IsPreCut = c.IsPreCut,
                        SortOrder = c.SortOrder,
                        Remark = c.Remark,
                        ProcessGroupId = c.ProcessGroupId,
                        ProcessName = c.ProcessName,
                        ManufacturingSpec = c.ManufacturingSpec
                    })
                    .ToList(),
                r.TagNo,
                r.PlantGrade,
                r.Remark,
                r.CompletedDate,
                r.CompletedOperator,
                r.CompletedShift,
                r.CompletedRemark,
                r.CompletedDataSource,
                r.DataSource,
                ProductionBatchNo = r.ProductionBatchNo,
                WorkOrderNo = r.ProductionBatch.WorkOrderNo,
                SalesOrderNo = r.ProductionBatch.SalesOrderNo,
                AttachmentCount = r.Attachments.Count,
                r.CreatedTime,
                r.UpdatedTime
            })
            .ToListAsync();

        return raw.Select(r => new ProductionRecordDto
        {
            Id = r.Id,
            ProductionBatchId = r.ProductionBatchId,
            ProcessGroupId = r.ProcessGroupId,
            ProcessName = r.ProcessName,
            ManufacturingSpec = r.ManufacturingSpec,
            SectionName = r.SectionName,
            SequenceNumber = r.SequenceNumber,
            ExecDate = r.ExecDate,
            EquipmentName = r.EquipmentName,
            Operator = r.Operator,
            Shift = EnumHelper.TryParse<ShiftType>(r.Shift),
            Quantity = r.Quantity,
            Weight = r.Weight,
            ProductStatus = r.ProductStatus,
            CutLines = r.CutLines,
            AttachmentCount = r.AttachmentCount,
            TagNo = r.TagNo,
            PlantGrade = r.PlantGrade,
            Remark = r.Remark,
            CompletedDate = r.CompletedDate,
            CompletedOperator = r.CompletedOperator,
            CompletedShift = EnumHelper.TryParse<ShiftType>(r.CompletedShift),
            CompletedRemark = r.CompletedRemark,
            CompletedDataSource = r.CompletedDataSource,
            DataSource = r.DataSource,
            ProductionBatchNo = r.ProductionBatchNo,
            WorkOrderNo = r.WorkOrderNo,
            SalesOrderNo = r.SalesOrderNo,
            CreatedTime = r.CreatedTime,
            UpdatedTime = r.UpdatedTime
        }).ToList();
    }

    /// <summary>去油/酸洗工段判定（入缸-出缸 1:1 共用同一行）</summary>
    private static bool IsPicklingSection(string? sectionName)
        => SectionKeyEquals(sectionName, SectionKeys.Degrease) || SectionKeyEquals(sectionName, SectionKeys.Pickle);

    /// <summary>
    /// 需按数量判完工的变形工段（冷轧/冷拔/其它变形）：
    /// 完工 = 生产记录重量 + 纯合格回收重量 ≥ 支数锚点基准重量 × ColdRollCompleteRatio
    /// （2026-12-14 起基准重量取 <see cref="ResolveDeformationBaseWeight"/>，原为有效投料重量）。
    /// 三者是「整批全量经过」的加工工序，与 1.1 倍合计重量上限同属变形三工段口径。
    /// </summary>
    private static bool IsDeformationSection(string? sectionName)
        => SectionKeyEquals(sectionName, SectionKeys.ColdRolling)
        || SectionKeyEquals(sectionName, SectionKeys.ColdDraw)
        || SectionKeyEquals(sectionName, SectionKeys.OtherDeformation);

    /// <summary>
    /// 变形三工段完工判据的基准重量（2026-12-14）：取该工位位置的「支数锚点」重量
    /// （投料 / 称重 / 断切 / 定尺 / 流转，与生产记录自动回填同源）；
    /// 无有效锚点重量时回退 批次有效重量 / 投料重量。
    /// </summary>
    private static decimal ResolveDeformationBaseWeight(
        ProductionBatch batch,
        int processGroupId,
        string? sectionName,
        IReadOnlyCollection<ProductionRecord> records,
        IReadOnlyCollection<BatchWeighing>? weighings,
        IReadOnlyCollection<QualityInspectionRecord>? inspections)
    {
        var anchor = QuantityAnchorResolver.Resolve(
            batch,
            batch.ProcessGroups,
            records,
            weighings ?? Array.Empty<BatchWeighing>(),
            processGroupId,
            sectionName,
            inspections: inspections);
        if (anchor.Weight is > 0) return anchor.Weight.Value;
        return batch.CurrentValidWeight ?? batch.InputWeight ?? 0;
    }

    /// <summary>
    /// 批次是否存在「入库」工位（任一生 产模式有值即可）。
    /// 2026-11-03：有入库工位的批次以「匹配入库记录」为完成信号；整批都没有入库工位的，
    /// 走完最后一个工位即视为完成（成检状态不再停留）。
    /// </summary>
    private static bool HasWarehouseSection(ProductionBatch batch)
        => batch.ProcessGroups != null && batch.ProcessGroups.Any(pg => pg.Warehouse.HasValue);

    private static bool SectionKeyEquals(string? sectionName, string key)
        => string.Equals(sectionName, key, StringComparison.OrdinalIgnoreCase);

    private static IQueryable<ProductionRecord> ApplySorting(IQueryable<ProductionRecord> queryable, string sortBy, bool isDescending)
    {
        return (sortBy.ToLowerInvariant(), isDescending) switch
        {
            ("execdate", false) => queryable.OrderBy(r => r.ExecDate),
            ("execdate", true) => queryable.OrderByDescending(r => r.ExecDate),
            ("productionbatchno", false) => queryable.OrderBy(r => r.ProductionBatchNo ?? ""),
            ("productionbatchno", true) => queryable.OrderByDescending(r => r.ProductionBatchNo ?? ""),
            ("workorderno", false) => queryable.OrderBy(r => r.ProductionBatch.WorkOrderNo ?? ""),
            ("workorderno", true) => queryable.OrderByDescending(r => r.ProductionBatch.WorkOrderNo ?? ""),
            ("salesorderno", false) => queryable.OrderBy(r => r.ProductionBatch.SalesOrderNo ?? ""),
            ("salesorderno", true) => queryable.OrderByDescending(r => r.ProductionBatch.SalesOrderNo ?? ""),
            ("processname", false) => queryable.OrderBy(r => r.ProcessName),
            ("processname", true) => queryable.OrderByDescending(r => r.ProcessName),
            ("manufacturingspec", false) => queryable.OrderBy(r => r.ManufacturingSpec ?? ""),
            ("manufacturingspec", true) => queryable.OrderByDescending(r => r.ManufacturingSpec ?? ""),
            ("sectionname", false) => queryable.OrderBy(r => r.SectionName),
            ("sectionname", true) => queryable.OrderByDescending(r => r.SectionName),
            ("sequencenumber", false) => queryable.OrderBy(r => r.SequenceNumber),
            ("sequencenumber", true) => queryable.OrderByDescending(r => r.SequenceNumber),
            ("equipmentname", false) => queryable.OrderBy(r => r.EquipmentName ?? ""),
            ("equipmentname", true) => queryable.OrderByDescending(r => r.EquipmentName ?? ""),
            ("operator", false) => queryable.OrderBy(r => r.Operator ?? ""),
            ("operator", true) => queryable.OrderByDescending(r => r.Operator ?? ""),
            ("shift", false) => queryable.OrderBy(r => r.Shift ?? ""),
            ("shift", true) => queryable.OrderByDescending(r => r.Shift ?? ""),
            ("quantity", false) => queryable.OrderBy(r => r.Quantity ?? 0),
            ("quantity", true) => queryable.OrderByDescending(r => r.Quantity ?? 0),
            ("weight", false) => queryable.OrderBy(r => r.Weight ?? 0),
            ("weight", true) => queryable.OrderByDescending(r => r.Weight ?? 0),
            ("productstatus", false) => queryable.OrderBy(r => r.ProductStatus ?? ""),
            ("productstatus", true) => queryable.OrderByDescending(r => r.ProductStatus ?? ""),
            ("tagno", false) => queryable.OrderBy(r => r.TagNo ?? ""),
            ("tagno", true) => queryable.OrderByDescending(r => r.TagNo ?? ""),
            ("plantgrade", false) => queryable.OrderBy(r => r.PlantGrade ?? ""),
            ("plantgrade", true) => queryable.OrderByDescending(r => r.PlantGrade ?? ""),
            ("remark", false) => queryable.OrderBy(r => r.Remark ?? ""),
            ("remark", true) => queryable.OrderByDescending(r => r.Remark ?? ""),
            ("uncutremainderremark", false) => queryable.OrderBy(r => r.UncutRemainderRemark ?? ""),
            ("uncutremainderremark", true) => queryable.OrderByDescending(r => r.UncutRemainderRemark ?? ""),
            ("createdtime", false) => queryable.OrderBy(r => r.CreatedTime),
            ("createdtime", true) => queryable.OrderByDescending(r => r.CreatedTime),
            ("updatedtime", false) => queryable.OrderBy(r => r.UpdatedTime),
            ("updatedtime", true) => queryable.OrderByDescending(r => r.UpdatedTime),
            // 完工信息（仅去油/酸洗行有值）
            ("outtankstatus", false) => queryable.OrderBy(r => r.CompletedDate == null ? 0 : 1),
            ("outtankstatus", true) => queryable.OrderByDescending(r => r.CompletedDate == null ? 0 : 1),
            ("completeddate", false) => queryable.OrderBy(r => r.CompletedDate ?? DateTime.MaxValue),
            ("completeddate", true) => queryable.OrderByDescending(r => r.CompletedDate),
            ("completedoperator", false) => queryable.OrderBy(r => r.CompletedOperator ?? ""),
            ("completedoperator", true) => queryable.OrderByDescending(r => r.CompletedOperator ?? ""),
            ("completedshift", false) => queryable.OrderBy(r => r.CompletedShift ?? ""),
            ("completedshift", true) => queryable.OrderByDescending(r => r.CompletedShift ?? ""),
            ("completedremark", false) => queryable.OrderBy(r => r.CompletedRemark ?? ""),
            ("completedremark", true) => queryable.OrderByDescending(r => r.CompletedRemark ?? ""),
            // 数据来源（记录/完工两环节各自独立）
            ("datasource", false) => queryable.OrderBy(r => r.DataSource ?? ""),
            ("datasource", true) => queryable.OrderByDescending(r => r.DataSource ?? ""),
            ("completeddatasource", false) => queryable.OrderBy(r => r.CompletedDataSource ?? ""),
            ("completeddatasource", true) => queryable.OrderByDescending(r => r.CompletedDataSource ?? ""),
            _ => queryable.OrderByDescending(r => r.CreatedTime)
        };
    }

    public async Task<PagedResult<SectionOutsourceDto>> GetAllSectionOutsourcesAsync(QueryParams query)
    {
        var queryable = _context.SectionOutsources
            .AsNoTracking()
            .Include(s => s.OutsourceRecoveries)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            queryable = queryable.Where(s => s.OutsourceVendor.Contains(query.Keyword)
                || s.ProcessName.Contains(query.Keyword)
                || s.SectionName.Contains(query.Keyword));
        }

        var totalCount = await queryable.CountAsync();

        queryable = (query.SortBy?.ToLower(), query.IsDescending) switch
        {
            ("processname", false) => queryable.OrderBy(s => s.ProcessName),
            ("processname", true) => queryable.OrderByDescending(s => s.ProcessName),
            ("sectionname", false) => queryable.OrderBy(s => s.SectionName),
            ("sectionname", true) => queryable.OrderByDescending(s => s.SectionName),
            ("outsourcevendor", false) => queryable.OrderBy(s => s.OutsourceVendor),
            ("outsourcevendor", true) => queryable.OrderByDescending(s => s.OutsourceVendor),
            ("sendoutdate", false) => queryable.OrderBy(s => s.SendOutDate),
            ("sendoutdate", true) => queryable.OrderByDescending(s => s.SendOutDate),
            ("manufacturingspec", false) => queryable.OrderBy(s => s.ManufacturingSpec ?? ""),
            ("manufacturingspec", true) => queryable.OrderByDescending(s => s.ManufacturingSpec ?? ""),
            ("sequencenumber", false) => queryable.OrderBy(s => s.SequenceNumber),
            ("sequencenumber", true) => queryable.OrderByDescending(s => s.SequenceNumber),
            ("sendquantity", false) => queryable.OrderBy(s => s.SendQuantity ?? 0),
            ("sendquantity", true) => queryable.OrderByDescending(s => s.SendQuantity ?? 0),
            ("sendweight", false) => queryable.OrderBy(s => s.SendWeight ?? 0),
            ("sendweight", true) => queryable.OrderByDescending(s => s.SendWeight ?? 0),
            ("status", false) => queryable.OrderBy(s => s.Status),
            ("status", true) => queryable.OrderByDescending(s => s.Status),
            ("tagno", false) => queryable.OrderBy(s => s.TagNo ?? ""),
            ("tagno", true) => queryable.OrderByDescending(s => s.TagNo ?? ""),
            ("plantgrade", false) => queryable.OrderBy(s => s.PlantGrade ?? ""),
            ("plantgrade", true) => queryable.OrderByDescending(s => s.PlantGrade ?? ""),
            ("outsourcespec", false) => queryable.OrderBy(s => s.OutsourceSpec ?? ""),
            ("outsourcespec", true) => queryable.OrderByDescending(s => s.OutsourceSpec ?? ""),
            ("expectedreturndate", false) => queryable.OrderBy(s => s.ExpectedReturnDate ?? DateTime.MaxValue),
            ("expectedreturndate", true) => queryable.OrderByDescending(s => s.ExpectedReturnDate),
            ("isurgent", false) => queryable.OrderBy(s => s.IsUrgent),
            ("isurgent", true) => queryable.OrderByDescending(s => s.IsUrgent),
            ("remark", false) => queryable.OrderBy(s => s.Remark ?? ""),
            ("remark", true) => queryable.OrderByDescending(s => s.Remark ?? ""),
            ("updatedtime", false) => queryable.OrderBy(s => s.UpdatedTime),
            ("updatedtime", true) => queryable.OrderByDescending(s => s.UpdatedTime),
            _ => query.IsDescending
                ? queryable.OrderByDescending(s => s.CreatedTime)
                : queryable.OrderBy(s => s.CreatedTime)
        };

        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(s => new SectionOutsourceDto
            {
                Id = s.Id,
                ProductionBatchId = s.ProductionBatchId,
                ProcessGroupId = s.ProcessGroupId,
                ProcessName = s.ProcessName,
                ManufacturingSpec = s.ManufacturingSpec,
                SectionName = s.SectionName,
                SequenceNumber = s.SequenceNumber,
                OutsourceVendor = s.OutsourceVendor,
                SendOutDate = s.SendOutDate,
                SendQuantity = s.SendQuantity,
                SendWeight = s.SendWeight,
                Status = s.Status,
                TagNo = s.TagNo,
                PlantGrade = s.PlantGrade,
                OutsourceSpec = s.OutsourceSpec,
                ExpectedReturnDate = s.ExpectedReturnDate,
                IsUrgent = s.IsUrgent,
                Remark = s.Remark,
                TotalRecoveredQuantity = s.OutsourceRecoveries.Sum(r => r.RecoveryQuantity)
            })
            .ToListAsync();

        return new PagedResult<SectionOutsourceDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<List<SectionOutsourceDto>> GetAllSectionOutsourceListAsync()
    {
        var query = from s in _context.SectionOutsources
                    join b in _context.ProductionBatches on s.ProductionBatchId equals b.Id
                    orderby s.Id descending
                    select new SectionOutsourceDto
                    {
                        Id = s.Id,
                        ProductionBatchId = s.ProductionBatchId,
                        ProcessGroupId = s.ProcessGroupId,
                        ProcessName = s.ProcessName,
                        ManufacturingSpec = s.ManufacturingSpec,
                        SectionName = s.SectionName,
                        SequenceNumber = s.SequenceNumber,
                        OutsourceVendor = s.OutsourceVendor,
                        SendOutDate = s.SendOutDate,
                        SendQuantity = s.SendQuantity,
                        SendWeight = s.SendWeight,
                        Status = s.Status,
                        TagNo = s.TagNo,
                        PlantGrade = s.PlantGrade,
                        OutsourceSpec = s.OutsourceSpec,
                        ExpectedReturnDate = s.ExpectedReturnDate,
                        IsUrgent = s.IsUrgent,
                        Remark = s.Remark,
                        ProductionBatchNo = b.ProductionBatchNo,
                        CreatedTime = s.CreatedTime,
                        UpdatedTime = s.UpdatedTime
                    };
        return await query.ToListAsync();
    }

    // ========== 打印 ==========

    public async Task<byte[]> PrintProductionRecordBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var items = (await _context.ProductionRecords
            .AsNoTracking()
            .Include(r => r.ProductionBatch)
            .Where(r => ids.Contains(r.Id))
            .Select(r => new
            {
                r.Id,
                r.ProductionBatchId,
                r.ProcessGroupId,
                r.ProcessName,
                r.ManufacturingSpec,
                r.SectionName,
                r.SequenceNumber,
                r.ExecDate,
                r.EquipmentName,
                r.Operator,
                r.Shift,
                r.Quantity,
                r.Weight,
                r.ProductStatus,
                r.UncutRemainderRemark,
                CutLines = r.CutLines.OrderBy(c => c.SortOrder).Select(c => new ProductionRecordCutLineDto
                {
                    Id = c.Id,
                    FinishedCutLength = c.FinishedCutLength,
                    PostCutQuantity = c.PostCutQuantity,
                    IsPreCut = c.IsPreCut,
                    SortOrder = c.SortOrder,
                    Remark = c.Remark,
                    ProcessGroupId = c.ProcessGroupId,
                    ProcessName = c.ProcessName,
                    ManufacturingSpec = c.ManufacturingSpec
                }).ToList(),
                r.TagNo,
                r.PlantGrade,
                r.Remark,
                r.CompletedDate,
                r.CompletedOperator,
                r.CompletedShift,
                r.CompletedRemark,
                r.CompletedDataSource,
                r.DataSource,
                ProductionBatchNo = r.ProductionBatchNo,
                WorkOrderNo = r.ProductionBatch.WorkOrderNo,
                SalesOrderNo = r.ProductionBatch.SalesOrderNo,
                AttachmentCount = r.Attachments.Count,
                r.CreatedTime,
                r.UpdatedTime
            })
            .ToListAsync())
            .Select(r => new ProductionRecordDto
            {
                Id = r.Id,
                ProductionBatchId = r.ProductionBatchId,
                ProcessGroupId = r.ProcessGroupId,
                ProcessName = r.ProcessName,
                ManufacturingSpec = r.ManufacturingSpec,
                SectionName = r.SectionName,
                SequenceNumber = r.SequenceNumber,
                ExecDate = r.ExecDate,
                EquipmentName = r.EquipmentName,
                Operator = r.Operator,
                Shift = EnumHelper.TryParse<ShiftType>(r.Shift),
                Quantity = r.Quantity,
                Weight = r.Weight,
                ProductStatus = r.ProductStatus,
                UncutRemainderRemark = r.UncutRemainderRemark,
                CutLines = r.CutLines,
                AttachmentCount = r.AttachmentCount,
                TagNo = r.TagNo,
                PlantGrade = r.PlantGrade,
                Remark = r.Remark,
                CompletedDate = r.CompletedDate,
                CompletedOperator = r.CompletedOperator,
                CompletedShift = EnumHelper.TryParse<ShiftType>(r.CompletedShift),
                CompletedRemark = r.CompletedRemark,
                CompletedDataSource = r.CompletedDataSource,
                DataSource = r.DataSource,
                ProductionBatchNo = r.ProductionBatchNo,
                WorkOrderNo = r.WorkOrderNo,
                SalesOrderNo = r.SalesOrderNo,
                CreatedTime = r.CreatedTime,
                UpdatedTime = r.UpdatedTime
            })
            .ToList();

        return ProductionRecordPrintHelper.GenerateBatchPdf(items, columns, await _sectionNameDisplay.GetSectionNameMapAsync(), await _processDefService.GetProcessNameMapAsync());
    }

    /// <summary>批量打印定尺数据（勾选行，跨批次定尺明细平铺）</summary>
    public async Task<byte[]> PrintCutLineBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        if (ids.Length == 0)
            throw new BusinessException("请先选择要打印的定尺数据");

        var raw = await (from c in _context.ProductionRecordCutLines.AsNoTracking()
                         join r in _context.ProductionRecords.AsNoTracking() on c.ProductionRecordId equals r.Id
                         where ids.Contains(c.Id)
                         select new
                         {
                             c.Id,
                             c.ProductionBatchNo,
                             c.ProcessName,
                             c.ManufacturingSpec,
                             c.FinishedCutLength,
                             c.PostCutQuantity,
                             c.IsPreCut,
                             c.SortOrder,
                             c.Remark,
                             r.SectionName,
                             r.SequenceNumber,
                             r.ExecDate,
                             r.Shift,
                             r.EquipmentName,
                             r.Operator,
                             r.Quantity,
                             r.Weight,
                             r.ProductStatus,
                             r.PlantGrade,
                             r.TagNo,
                             WorkOrderNo = r.ProductionBatch.WorkOrderNo,
                             SalesOrderNo = r.ProductionBatch.SalesOrderNo
                         })
            .OrderByDescending(x => x.ExecDate).ThenBy(x => x.Id).ThenBy(x => x.SortOrder)
            .ToListAsync();

        if (raw.Count == 0)
            throw new BusinessException("未找到选中的数据");

        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();

        var rows = raw.Select(x => new Dictionary<string, object>
        {
            ["ProductionBatchNo"] = x.ProductionBatchNo ?? "",
            ["WorkOrderNo"] = x.WorkOrderNo ?? "",
            ["SalesOrderNo"] = x.SalesOrderNo ?? "",
            ["ProcessName"] = ProcessDisplayText(x.ProcessName, processNameMap),
            ["ManufacturingSpec"] = FormatSpecification(x.ManufacturingSpec),
            ["PlantGrade"] = x.PlantGrade ?? "",
            ["TagNo"] = x.TagNo ?? "",
            ["ProductStatus"] = DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, x.ProductStatus) ?? "在制",
            ["ExecDate"] = x.ExecDate.ToString("yyyy-MM-dd"),
            ["Shift"] = EnumHelper.TryParse<ShiftType>(x.Shift) is { } sh ? EnumHelper.GetDisplayName(sh) : "",
            ["Operator"] = x.Operator ?? "",
            ["EquipmentName"] = x.EquipmentName ?? "",
            ["SectionName"] = SectionDisplayText(x.SectionName, sectionNameMap),
            ["SequenceNumber"] = x.SequenceNumber.ToString(),
            ["Quantity"] = x.Quantity?.ToString() ?? "",
            ["Weight"] = x.Weight?.ToString("G29") ?? "",
            ["FinishedCutLength"] = x.FinishedCutLength.ToString("G29"),
            ["PostCutQuantity"] = x.PostCutQuantity?.ToString() ?? "",
            ["IsPreCut"] = x.IsPreCut.HasValue ? (x.IsPreCut.Value ? "是" : "否") : "",
            ["Remark"] = x.Remark ?? "",
            ["SortOrder"] = x.SortOrder.ToString()
        }).ToList();

        // 护栏：前端请求打印列必须已在打印投影中注册，缺列即抛提示，防漏列静默空白
        if (rows.Count > 0 && columns is { Count: > 0 })
        {
            var available = rows[0].Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = columns.Where(c => !available.Contains(c.Key)).Select(c => c.Key).ToList();
            if (missing.Count > 0)
                throw new BusinessException($"打印列 {string.Join("/", missing)} 未在服务端打印投影中注册，请同步补 key，否则打印该列将空白");
        }

        return TablePrintHelper.GeneratePdf("定尺数据", rows, columns ?? []);
    }

    /// <summary>规格去零显示（与前端 DisplayHelper.FormatSpecification 一致）</summary>
    private static string FormatSpecification(string? specification)
    {
        if (string.IsNullOrEmpty(specification)) return "";
        var parts = specification.Split('*');
        if (parts.Length != 2) return specification;
        var od = decimal.TryParse(parts[0], out var odValue) ? odValue.ToString("G29") : parts[0];
        var wt = decimal.TryParse(parts[1], out var wtValue) ? wtValue.ToString("G29") : parts[1];
        return $"{od}*{wt}";
    }

    // ========== 照片附件 ==========

    public int MaxAttachmentCount => ProductionRecordPhotoLimits.PerRecord;

    public long MaxAttachmentSizeBytes => _storage.MaxFileSizeBytes;

    public async Task<List<ProductionRecordAttachmentDto>> GetAttachmentsAsync(int id)
    {
        return await _context.ProductionRecordAttachments
            .AsNoTracking()
            .Where(a => a.ProductionRecordId == id)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
            .Select(a => new ProductionRecordAttachmentDto
            {
                Id = a.Id,
                FileName = a.FileName,
                ContentType = a.ContentType,
                SizeBytes = a.SizeBytes,
                SortOrder = a.SortOrder,
                CreatedTime = a.CreatedTime
            })
            .ToListAsync();
    }

    public async Task<ProductionRecordAttachmentDto> AddAttachmentAsync(int id, Stream content, string fileName, string contentType)
    {
        var exists = await _context.ProductionRecords.AnyAsync(r => r.Id == id);
        if (!exists) throw new BusinessException($"生产记录不存在(Id={id})");

        var count = await _context.ProductionRecordAttachments.CountAsync(a => a.ProductionRecordId == id);
        if (count >= ProductionRecordPhotoLimits.PerRecord)
            throw new BusinessException($"照片数量已达上限（{ProductionRecordPhotoLimits.PerRecord} 张）");

        // IFormFile 流可寻址，直接取长度；不可寻址时由后端兜底为 0（仅展示用途）
        var sizeBytes = content.CanSeek ? content.Length : 0L;
        var storedName = await _storage.SaveAsync(content, fileName);

        var entity = new ProductionRecordAttachment
        {
            ProductionRecordId = id,
            FileName = Path.GetFileName(fileName),
            StoredName = storedName,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            SizeBytes = sizeBytes,
            SortOrder = count
        };

        try
        {
            _context.ProductionRecordAttachments.Add(entity);
            await _context.SaveChangesAsync();
        }
        catch
        {
            // 文件已落盘但落库失败 → 回收磁盘文件并脱离变更跟踪，避免孤儿文件与下次 SaveChanges 重试
            _context.Entry(entity).State = EntityState.Detached;
            await _storage.DeleteAsync(storedName);
            throw;
        }

        return new ProductionRecordAttachmentDto
        {
            Id = entity.Id,
            FileName = entity.FileName,
            ContentType = entity.ContentType,
            SizeBytes = entity.SizeBytes,
            SortOrder = entity.SortOrder,
            CreatedTime = entity.CreatedTime
        };
    }

    public async Task<AttachmentContent?> GetAttachmentContentAsync(int id, int attachmentId)
    {
        var att = await _context.ProductionRecordAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.ProductionRecordId == id);
        if (att == null) return null;

        var bytes = await _storage.ReadAsync(att.StoredName);
        if (bytes == null) return null;

        return new AttachmentContent
        {
            Content = bytes,
            ContentType = att.ContentType,
            FileName = att.FileName
        };
    }

    public async Task DeleteAttachmentAsync(int id, int attachmentId)
    {
        var att = await _context.ProductionRecordAttachments
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.ProductionRecordId == id)
            ?? throw new BusinessException("照片不存在");

        _context.ProductionRecordAttachments.Remove(att);
        await _context.SaveChangesAsync();
        await _storage.DeleteAsync(att.StoredName);
    }

    /// <summary>生产模式 Key/中文 → 显示名（配置表 ProcessDefinitions 优先，ProcessKeys 兜底）</summary>
    private static string ProcessDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? processNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && processNameMap != null && processNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return ProcessKeys.ToChinese(keyOrName) ?? "";
    }

    /// <summary>工段 Key/中文 → 显示中文（配置表优先，SectionKeys 兜底）</summary>
    private static string SectionDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? sectionNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && sectionNameMap != null && sectionNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return SectionKeys.ToChinese(keyOrName) ?? "";
    }

    /// <summary>
    /// 获取生产记录筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.ProductionRecordFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            var query = from r in _context.ProductionRecords
                        join pb in _context.ProductionBatches on r.ProductionBatchId equals pb.Id
                        select new
                        {
                            pb.ProductionBatchNo,
                            pb.WorkOrderNo,
                            pb.SalesOrderNo,
                            r.ProcessName,
                            r.ManufacturingSpec,
                            r.SectionName,
                            r.EquipmentName,
                            r.Operator,
                            r.Shift,
                            r.TagNo,
                            r.PlantGrade,
                            r.Remark,
                            r.UncutRemainderRemark,
                            r.ExecDate,
                            r.ProductStatus,
                            r.CompletedDate,
                            r.CompletedOperator,
                            r.CompletedShift,
                            r.CompletedRemark,
                            r.DataSource,
                            r.CompletedDataSource,
                            r.UpdatedTime
                        };

            var results = await query.AsNoTracking().ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["ProductionBatchNo"] = results.Select(x => x.ProductionBatchNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["WorkOrderNo"] = results.Select(x => x.WorkOrderNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SalesOrderNo"] = results.Select(x => x.SalesOrderNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ProcessName"] = results.Select(x => x.ProcessName).Distinct().OrderBy(x => x).ToList(),
                ["ManufacturingSpec"] = results.Select(x => x.ManufacturingSpec).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SectionName"] = results.Select(x => x.SectionName).Distinct().OrderBy(x => x).ToList(),
                ["EquipmentName"] = results.Select(x => x.EquipmentName).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["Operator"] = results.Select(x => x.Operator).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["Shift"] = results.Select(x => x.Shift).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["TagNo"] = results.Select(x => x.TagNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["PlantGrade"] = results.Select(x => x.PlantGrade).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["Remark"] = results.Select(x => x.Remark).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["UncutRemainderRemark"] = results.Select(x => x.UncutRemainderRemark).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ExecDate"] = results.Select(x => x.ExecDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["ProductStatus"] = results.Select(x => x.ProductStatus).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                // 完工信息（仅去油/酸洗行有值）
                ["CompletedDate"] = results.Select(x => x.CompletedDate).Where(x => x != null).Select(x => x!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["CompletedOperator"] = results.Select(x => x.CompletedOperator).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["CompletedShift"] = results.Select(x => x.CompletedShift).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["CompletedRemark"] = results.Select(x => x.CompletedRemark).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                // 数据来源（记录/完工两环节各自独立）
                ["DataSource"] = results.Select(x => x.DataSource).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["CompletedDataSource"] = results.Select(x => x.CompletedDataSource).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["UpdatedTime"] = results.Select(x => x.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(x => x).ToList()
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    /// <summary>
    /// 获取定尺明细筛选上下文（各列去重值），用于「定尺数据」页 ExcelFilter 下拉选项
    /// </summary>
    public async Task<Dictionary<string, List<string>>> GetCutLineFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.ProductionRecordCutLineFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            var query = from c in _context.ProductionRecordCutLines
                        join r in _context.ProductionRecords on c.ProductionRecordId equals r.Id
                        select new
                        {
                            c.ProductionBatchNo,
                            WorkOrderNo = r.ProductionBatch.WorkOrderNo,
                            SalesOrderNo = r.ProductionBatch.SalesOrderNo,
                            c.ProcessName,
                            c.ManufacturingSpec,
                            r.SectionName,
                            r.EquipmentName,
                            r.Operator,
                            r.Shift,
                            r.TagNo,
                            r.PlantGrade,
                            r.ProductStatus,
                            r.ExecDate,
                            c.Remark
                        };

            var results = await query.AsNoTracking().ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["ProductionBatchNo"] = results.Select(x => x.ProductionBatchNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["WorkOrderNo"] = results.Select(x => x.WorkOrderNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SalesOrderNo"] = results.Select(x => x.SalesOrderNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ProcessName"] = results.Select(x => x.ProcessName).Distinct().OrderBy(x => x).ToList(),
                ["ManufacturingSpec"] = results.Select(x => x.ManufacturingSpec).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SectionName"] = results.Select(x => x.SectionName).Distinct().OrderBy(x => x).ToList(),
                ["EquipmentName"] = results.Select(x => x.EquipmentName).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["Operator"] = results.Select(x => x.Operator).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["Shift"] = results.Select(x => x.Shift).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["TagNo"] = results.Select(x => x.TagNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["PlantGrade"] = results.Select(x => x.PlantGrade).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ProductStatus"] = results.Select(x => x.ProductStatus).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["Remark"] = results.Select(x => x.Remark).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ExecDate"] = results.Select(x => x.ExecDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList()
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    /// <summary>
    /// 从生产模式中提取所有非空工段及其顺序值
    /// </summary>
    private static List<(string SectionName, int Sequence)> GetSectionsFromProcessGroup(ProcessGroup pg)
        => pg.GetNonEmptySections();

    // ========== 剩余工量计算 ==========

    /// <summary>
    /// 计算批次剩余工量（天）：与「全工量」同口径，从当前执行位置起累加后续工段的「标准天数」。
    /// 生产工段与检验工段均配置了标准天数，故成检阶段的剩余工量同样按检验工段落累加，
    /// 不再对「成检」状态特殊归零（仅「完成」无剩余工量）。
    /// </summary>
    private static int CalculateRemainingWorkDays(
        BatchStatus status,
        bool? currentSectionCompleted,
        int overallMaxSeq,
        List<(string SectionName, int Sequence)> allSections,
        Dictionary<string, double> dayMap)
    {
        // 仅「完成」无剩余工量；成检阶段仍有检验工段待做，按后续工段标准天数累加
        if (status == BatchStatus.Completed)
            return 0;

        if (allSections.Count == 0) return 0;

        // 确定起始工段序号
        int startSeq;
        if (overallMaxSeq < 0)
        {
            // 没有任何记录，从第一个工段开始
            startSeq = allSections.Min(s => s.Sequence);
        }
        else if (currentSectionCompleted == false)
        {
            // 当前工段"生产中" → 包含当前工段
            startSeq = overallMaxSeq;
        }
        else
        {
            // 当前工段 null（无记录）或 true（完工）→ 从下一工段开始
            startSeq = overallMaxSeq + 1;
        }

        // 累加从 startSeq 开始的所有工段天数
        double totalDays = 0;
        foreach (var section in allSections.Where(s => s.Sequence >= startSeq))
        {
            var sectionKey = SectionKeys.ToKey(section.SectionName);
            totalDays += sectionKey != null ? dayMap.GetValueOrDefault(sectionKey, 0) : 0;
        }

        return (int)Math.Round(totalDays, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 计算批次全工量（天）：从组内序号1开始，累加所有工段的标准天数
    /// </summary>
    private static int CalculateTotalWorkDays(
        List<(string SectionName, int Sequence)> allSections,
        Dictionary<string, double> dayMap)
    {
        // 全工量始终计算，不受批次状态影响

        if (allSections.Count == 0) return 0;

        // 始终从最小序号（即组内序号1）开始累加
        int startSeq = allSections.Min(s => s.Sequence);

        double totalDays = 0;
        foreach (var section in allSections.Where(s => s.Sequence >= startSeq))
        {
            var sectionKey = SectionKeys.ToKey(section.SectionName);
            totalDays += sectionKey != null ? dayMap.GetValueOrDefault(sectionKey, 0) : 0;
        }

        return (int)Math.Round(totalDays, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 自动计算产类（荒管/在制/成品）
    /// </summary>
    private static string CalculateProductStatus(
        string processName,
        string? manufacturingSpec,
        OrderMatch? batchManufacturingItem,
        List<ProcessGroup> processGroups,
        string? finishedSpec = null)
    {
        return ProductStatusHelper.Calculate(processName, manufacturingSpec, batchManufacturingItem, processGroups, finishedSpec);
    }


}
