using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Exceptions;
using MES.Core.Constants;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Services.Extensions;
using MES.Services.Helpers;
using MES.Services.Printing;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.Batch;

/// <summary>
/// 去油/酸洗报工服务。
/// 2026-10-18 合表：原 PicklingInRecord + PicklingOutRecord 两表已并入 ProductionRecord，
/// 入缸=一行（ExecDate），出缸=同一行的 Completed* 列（1:1，不再有子表）。
/// 本服务对外 DTO/接口保持原样，仅把数据存取切到 ProductionRecords（按 SectionName 过滤）。
/// </summary>
public class PicklingService : IPicklingService
{
    private readonly AppDbContext _context;
    private readonly ILogger<PicklingService> _logger;
    private readonly IMemoryCache _cache;
    private readonly IProductionRecordService _productionRecordService;
    private readonly ISectionNameDisplayService _sectionNameDisplay;
    private readonly IProcessDefinitionService _processDefService;
    private readonly IOperatorNameValidator _operatorNameValidator;

    public PicklingService(AppDbContext context, ILogger<PicklingService> logger, IMemoryCache cache,
        IProductionRecordService productionRecordService, ISectionNameDisplayService sectionNameDisplay,
        IProcessDefinitionService processDefService, IOperatorNameValidator operatorNameValidator)
    {
        _context = context;
        _logger = logger;
        _cache = cache;
        _productionRecordService = productionRecordService;
        _sectionNameDisplay = sectionNameDisplay;
        _processDefService = processDefService;
        _operatorNameValidator = operatorNameValidator;
    }

    /// <summary>酸洗类记录的工段范围（去油 / 酸洗）</summary>
    private static bool IsPicklingSection(string? sectionName)
        => sectionName == SectionKeys.Degrease || sectionName == SectionKeys.Pickle;

    /// <summary>酸洗类记录查询基（含导航）</summary>
    private IQueryable<ProductionRecord> PicklingQuery()
        => _context.ProductionRecords
            .AsNoTracking()
            .Where(r => r.SectionName == SectionKeys.Degrease || r.SectionName == SectionKeys.Pickle);

    // ========== 入缸记录 ==========

    public async Task<PagedResult<PicklingInRecordDto>> GetPagedAsync(QueryParams query)
    {
        var queryable = PicklingQuery()
            .Include(s => s.ProductionBatch)
            .AsQueryable();

        // 关键字搜索
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(s =>
                s.ProcessName.Contains(kw) ||
                s.SectionName.Contains(kw) ||
                s.ProductionBatch.ProductionBatchNo.Contains(kw) ||
                (s.ProductionBatch.WorkOrderNo != null && s.ProductionBatch.WorkOrderNo.Contains(kw)) ||
                (s.ProductionBatch.SalesOrderNo != null && s.ProductionBatch.SalesOrderNo.Contains(kw)) ||
                (s.TagNo != null && s.TagNo.Contains(kw)) ||
                (s.ManufacturingSpec != null && s.ManufacturingSpec.Contains(kw)) ||
                (s.PlantGrade != null && s.PlantGrade.Contains(kw)) ||
                (s.Remark != null && s.Remark.Contains(kw)) ||
                (s.CompletedRemark != null && s.CompletedRemark.Contains(kw)) ||
                (s.EquipmentName != null && s.EquipmentName.Contains(kw)) ||
                (s.Operator != null && s.Operator.Contains(kw)) ||
                (s.Shift != null && s.Shift.Contains(kw)) ||
                (s.CompletedOperator != null && s.CompletedOperator.Contains(kw)));
        }

        // 入缸日期范围筛选
        if (query.InDateFrom.HasValue)
        {
            var from = query.InDateFrom.Value.Date;
            queryable = queryable.Where(s => s.ExecDate >= from);
        }
        if (query.InDateTo.HasValue)
        {
            var to = query.InDateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(s => s.ExecDate < to);
        }

        // 完工日期范围筛选
        if (query.CompleteDateFrom.HasValue)
        {
            var from = query.CompleteDateFrom.Value.Date;
            queryable = queryable.Where(s => s.CompletedDate != null && s.CompletedDate >= from);
        }
        if (query.CompleteDateTo.HasValue)
        {
            var to = query.CompleteDateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(s => s.CompletedDate != null && s.CompletedDate < to);
        }

        // 处理批次导航属性筛选（ProductionRecord 实体无 ProductionBatchNo/WorkOrderNo/SalesOrderNo 属性，ApplyFilters 反射不到）
        if (query.Filters != null)
        {
            var batchNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ProductionBatchNo", StringComparison.OrdinalIgnoreCase));
            if (batchNoFilter != null && batchNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(s => s.ProductionBatch != null
                    && batchNoFilter.Values.Contains(s.ProductionBatch.ProductionBatchNo));
                query.Filters.Remove(batchNoFilter);
            }

            var workOrderNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("WorkOrderNo", StringComparison.OrdinalIgnoreCase));
            if (workOrderNoFilter != null && workOrderNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(s => s.ProductionBatch != null
                    && s.ProductionBatch.WorkOrderNo != null
                    && workOrderNoFilter.Values.Contains(s.ProductionBatch.WorkOrderNo));
                query.Filters.Remove(workOrderNoFilter);
            }

            var salesOrderNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("SalesOrderNo", StringComparison.OrdinalIgnoreCase));
            if (salesOrderNoFilter != null && salesOrderNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(s => s.ProductionBatch != null
                    && s.ProductionBatch.SalesOrderNo != null
                    && salesOrderNoFilter.Values.Contains(s.ProductionBatch.SalesOrderNo));
                query.Filters.Remove(salesOrderNoFilter);
            }

            // 完工日期（CompleteDate）映射到 CompletedDate 列
            var completeDateFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("CompleteDate", StringComparison.OrdinalIgnoreCase));
            if (completeDateFilter != null && completeDateFilter.Values?.Count > 0)
            {
                var dates = completeDateFilter.Values
                    .Select(v => DateTime.TryParse(v, out var d) ? (DateTime?)d.Date : null)
                    .Where(d => d.HasValue)
                    .Select(d => d!.Value)
                    .ToList();
                if (dates.Count > 0)
                {
                    queryable = queryable.Where(s => s.CompletedDate != null && dates.Contains(s.CompletedDate.Value.Date));
                    query.Filters.Remove(completeDateFilter);
                }
            }
        }

        queryable = queryable.ApplyFilters(query.Filters);

        var totalCount = await queryable.CountAsync();

        // 排序
        queryable = (query.SortBy?.ToLower(), query.IsDescending) switch
        {
            ("productionbatchno", false) => queryable.OrderBy(s => s.ProductionBatch.ProductionBatchNo),
            ("productionbatchno", true) => queryable.OrderByDescending(s => s.ProductionBatch.ProductionBatchNo),
            ("workorderno", false) => queryable.OrderBy(s => s.ProductionBatch.WorkOrderNo ?? ""),
            ("workorderno", true) => queryable.OrderByDescending(s => s.ProductionBatch.WorkOrderNo ?? ""),
            ("salesorderno", false) => queryable.OrderBy(s => s.ProductionBatch.SalesOrderNo ?? ""),
            ("salesorderno", true) => queryable.OrderByDescending(s => s.ProductionBatch.SalesOrderNo ?? ""),
            ("processname", false) => queryable.OrderBy(s => s.ProcessName),
            ("processname", true) => queryable.OrderByDescending(s => s.ProcessName),
            ("sectionname", false) => queryable.OrderBy(s => s.SectionName),
            ("sectionname", true) => queryable.OrderByDescending(s => s.SectionName),
            ("indate", false) => queryable.OrderBy(s => s.ExecDate),
            ("indate", true) => queryable.OrderByDescending(s => s.ExecDate),
            ("status", false) => queryable.OrderBy(s => s.CompletedDate != null),
            ("status", true) => queryable.OrderByDescending(s => s.CompletedDate != null),
            ("manufacturingspec", false) => queryable.OrderBy(s => s.ManufacturingSpec ?? ""),
            ("manufacturingspec", true) => queryable.OrderByDescending(s => s.ManufacturingSpec ?? ""),
            ("sequencenumber", false) => queryable.OrderBy(s => s.SequenceNumber),
            ("sequencenumber", true) => queryable.OrderByDescending(s => s.SequenceNumber),
            ("tagno", false) => queryable.OrderBy(s => s.TagNo ?? ""),
            ("tagno", true) => queryable.OrderByDescending(s => s.TagNo ?? ""),
            ("plantgrade", false) => queryable.OrderBy(s => s.PlantGrade ?? ""),
            ("plantgrade", true) => queryable.OrderByDescending(s => s.PlantGrade ?? ""),
            ("remark", false) => queryable.OrderBy(s => s.Remark ?? ""),
            ("remark", true) => queryable.OrderByDescending(s => s.Remark ?? ""),
            ("updatedtime", false) => queryable.OrderBy(s => s.UpdatedTime),
            ("updatedtime", true) => queryable.OrderByDescending(s => s.UpdatedTime),
            ("equipmentname", false) => queryable.OrderBy(s => s.EquipmentName ?? ""),
            ("equipmentname", true) => queryable.OrderByDescending(s => s.EquipmentName ?? ""),
            ("operator", false) => queryable.OrderBy(s => s.Operator ?? ""),
            ("operator", true) => queryable.OrderByDescending(s => s.Operator ?? ""),
            ("shift", false) => queryable.OrderBy(s => s.Shift ?? ""),
            ("shift", true) => queryable.OrderByDescending(s => s.Shift ?? ""),
            ("quantity", false) => queryable.OrderBy(s => s.Quantity ?? 0),
            ("quantity", true) => queryable.OrderByDescending(s => s.Quantity ?? 0),
            ("weight", false) => queryable.OrderBy(s => s.Weight ?? 0),
            ("weight", true) => queryable.OrderByDescending(s => s.Weight ?? 0),
            ("productstatus", false) => queryable.OrderBy(s => s.ProductStatus ?? ""),
            ("productstatus", true) => queryable.OrderByDescending(s => s.ProductStatus ?? ""),
            ("completedate", false) => queryable.OrderBy(s => s.CompletedDate),
            ("completedate", true) => queryable.OrderByDescending(s => s.CompletedDate),
            _ => query.IsDescending
                ? queryable.OrderByDescending(s => s.CreatedTime)
                : queryable.OrderBy(s => s.CreatedTime)
        };

        var rawItems = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(s => new
            {
                Id = s.Id,
                ProductionBatchId = s.ProductionBatchId,
                ProcessGroupId = s.ProcessGroupId,
                ProductionBatchNo = s.ProductionBatch.ProductionBatchNo,
                WorkOrderNo = s.ProductionBatch.WorkOrderNo,
                SalesOrderNo = s.ProductionBatch.SalesOrderNo,
                ProcessName = s.ProcessName,
                ManufacturingSpec = s.ManufacturingSpec,
                SectionName = s.SectionName,
                SequenceNumber = s.SequenceNumber,
                InDate = s.ExecDate,
                Status = s.CompletedDate != null ? PicklingStatus.Completed : PicklingStatus.Soaking,
                EquipmentName = s.EquipmentName,
                Operator = s.Operator,
                Shift = s.Shift,
                Quantity = s.Quantity,
                Weight = s.Weight,
                ProductStatus = s.ProductStatus,
                TagNo = s.TagNo,
                PlantGrade = s.PlantGrade,
                Remark = s.Remark,
                CreatedTime = s.CreatedTime,
                UpdatedTime = s.UpdatedTime,
                CompleteDate = s.CompletedDate,
                CompleteShift = s.CompletedShift,
                CompleteOperator = s.CompletedOperator,
                DataSource = s.DataSource,
                CompletedDataSource = s.CompletedDataSource
            })
            .ToListAsync();

        var items = rawItems.Select(s => new PicklingInRecordDto
        {
            Id = s.Id,
            ProductionBatchId = s.ProductionBatchId,
            ProcessGroupId = s.ProcessGroupId,
            ProductionBatchNo = s.ProductionBatchNo,
            WorkOrderNo = s.WorkOrderNo,
            SalesOrderNo = s.SalesOrderNo,
            ProcessName = s.ProcessName,
            ManufacturingSpec = s.ManufacturingSpec,
            SectionName = s.SectionName,
            SequenceNumber = s.SequenceNumber,
            InDate = s.InDate,
            Status = s.Status,
            EquipmentName = s.EquipmentName,
            Operator = s.Operator,
            Shift = EnumHelper.TryParse<ShiftType>(s.Shift),
            Quantity = s.Quantity,
            Weight = s.Weight,
            ProductStatus = s.ProductStatus,
            TagNo = s.TagNo,
            PlantGrade = s.PlantGrade,
            Remark = s.Remark,
            CreatedTime = s.CreatedTime,
            UpdatedTime = s.UpdatedTime,
            CompleteDate = s.CompleteDate,
            CompleteShift = s.CompleteShift is null ? null : EnumHelper.TryParse<ShiftType>(s.CompleteShift),
            CompleteOperator = s.CompleteOperator,
            DataSource = s.DataSource,
            CompletedDataSource = s.CompletedDataSource
        }).ToList();

        return new PagedResult<PicklingInRecordDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<PicklingInRecordDto> CreateAsync(CreatePicklingInRecordRequest request)
    {
        var sectionPrereqMap = await _processDefService.GetSectionPrerequisiteMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        // 报错文案取配置表显示名（含不在 SectionKeys 内的自定义工段）
        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        var batch = await _context.ProductionBatches
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == request.ProductionBatchNo)
            ?? throw new BusinessException($"批次不存在: {request.ProductionBatchNo}");

        if (!IsPicklingSection(request.SectionName))
            throw new BusinessException($"工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」不是去油/酸洗工段，无法提交");

        // 自动解析 ProcessGroupId 和 SequenceNumber（语义A：序号=工段步骤号，始终对齐生产模式；工段不存在时下方抛错）
        // 2026-11-03：去掉「解析不到兜底为 0」——0 无对应生产模式，落库只会抛底层外键异常（报错不可读）
        var processGroupId = request.ProcessGroupId;
        var sequenceNumber = request.SequenceNumber;
        if (processGroupId == null || processGroupId == 0)
        {
            var candidates = await _context.ProcessGroups
                .Where(pg => pg.ProductionBatchId == batch.Id
                    && pg.ProcessName == request.ProcessName
                    && pg.ManufacturingSpec == request.ManufacturingSpec)
                .Select(pg => pg.Id)
                .ToListAsync();

            if (candidates.Count == 0)
                throw new BusinessException($"未找到匹配的生产模式（{request.ProcessName}／{request.ManufacturingSpec}），请先确认批次已配置该生产模式");
            if (candidates.Count > 1)
                throw new BusinessException($"存在多个同名生产模式（{request.ProcessName}），请指定制造规格后再提交");

            processGroupId = candidates[0];
        }
        else
        {
            var belongsToBatch = await _context.ProcessGroups
                .AnyAsync(pg => pg.Id == processGroupId.Value && pg.ProductionBatchId == batch.Id);
            if (!belongsToBatch)
                throw new BusinessException($"生产模式(Id={processGroupId})不属于批次 {request.ProductionBatchNo}");
        }

        var pg = await _context.ProcessGroups.FindAsync(processGroupId.Value);
        if (pg != null)
            sequenceNumber = pg.GetSectionSequence(request.SectionName) ?? 0;

        if (sequenceNumber == 0)
            throw new BusinessException($"工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」不存在于生产模式「{ProcessDisplayText(request.ProcessName, processNameMap)}」中，无法提交");

        // 校验：加工重量不能大于批次现有效原料重量
        if (request.Weight.HasValue && request.Weight > 0 && request.Weight > (batch.CurrentValidWeight ?? batch.InputWeight))
            throw new BusinessException($"加工重量({request.Weight})不能大于有效原料重量({batch.CurrentValidWeight ?? batch.InputWeight})");

        // 规则⑦：重复记录校验 — 同批次+同生产模式+同工段禁止重复
        var dupExists = await _context.ProductionRecords
            .AnyAsync(pr => pr.ProductionBatchId == batch.Id
                && pr.ProcessGroupId == processGroupId
                && pr.SectionName == request.SectionName);
        if (dupExists)
            throw new BusinessException($"工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」在该批次该生产模式中已存在入缸记录，不能重复创建");

        // 该批次全部生产模式 + 委外（多工段委外按「起始→截止」全局工位区间覆盖判定）
        var batchPgs = await _context.ProcessGroups
            .Where(p => p.ProductionBatchId == batch.Id)
            .ToListAsync();
        var batchOutsources = await _context.SectionOutsources
            .Where(o => o.ProductionBatchId == batch.Id)
            .ToListAsync();
        var rangeMap = batchPgs.BuildGlobalSectionSequenceMap();

        // 某 (生产模式, 工段) 是否落在任一条委外区间内（存量数据 End 为空时回退起始值）
        bool CoveredByOutsource(int? pgId, string? sectionKey)
        {
            var key = SectionKeys.ToKey(sectionKey);
            if (key == null || pgId == null) return false;
            return batchOutsources.Any(o => rangeMap.EnumerateSectionRange(
                    o.ProcessGroupId, o.SectionName,
                    o.EndProcessGroupId > 0 ? o.EndProcessGroupId : o.ProcessGroupId,
                    string.IsNullOrEmpty(o.EndSectionName) ? o.SectionName : o.EndSectionName)
                .Any(k => k.ProcessGroupId == pgId
                    && string.Equals(k.SectionKey, key, StringComparison.OrdinalIgnoreCase)));
        }

        // 去油/酸洗：本厂入缸与委外（SectionOutsource）两种执行形态二选一，禁止并存
        if (CoveredByOutsource(processGroupId, request.SectionName))
            throw new BusinessException($"工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」在该批次该生产模式已登记委外，不能同时登记入缸；请先删除委外记录");

        // 规则④：变形类生产模式必须先有对应前置工段记录
        //   冷轧类 →「冷轧」；拉机（冷拔）类 →「冷拔」；其它变形类（弯管/打波/打翅等）→「其它变形」
        var pgKey = ProcessKeys.ToKey(request.ProcessName) ?? request.ProcessName;
        if (!string.IsNullOrEmpty(pgKey) && sectionPrereqMap.TryGetValue(pgKey, out var requiredSection))
        {
            var hasPrerequisite = await _context.ProductionRecords
                .AnyAsync(r => r.ProductionBatchId == batch.Id
                    && r.ProcessGroupId == processGroupId
                    && r.SectionName == requiredSection)
                || CoveredByOutsource(processGroupId, requiredSection);
            if (!hasPrerequisite)
            {
                var pgDisplay = processNameMap.TryGetValue(pgKey, out var pn) ? pn : ProcessKeys.ToChinese(request.ProcessName);
                throw new BusinessException($"生产模式「{pgDisplay}」必须首先记录「{SectionDisplayText(requiredSection, sectionNameMap)}」工段，才能进行去油/酸洗");
            }
        }

        // 规则③：执行序号跳跃限制 — 对比该批次「该生产模式」在此日期前已执行的最大序号
        //   （合表后生产记录/入缸同表，涵盖生产记录/委外/过程检验3类；生产模式内部序号各自从 1 开始，故按生产模式分组比较）
        if (sequenceNumber > 0)
        {
            var prevMax = 0;
            // 生产记录（含酸洗行）
            var prodMax = await _context.ProductionRecords
                .Where(r => r.ProductionBatchId == batch.Id && r.ProcessGroupId == processGroupId && r.ExecDate.Date < request.InDate.Date)
                .MaxAsync(r => (int?)r.SequenceNumber) ?? 0;
            if (prodMax > prevMax) prevMax = prodMax;
            // 工段委外（多工段按区间覆盖本生产模式内的工位，取组内最大序号）
            foreach (var o in batchOutsources.Where(o => o.SendOutDate.Date < request.InDate.Date))
            {
                foreach (var k in rangeMap.EnumerateSectionRange(
                             o.ProcessGroupId, o.SectionName,
                             o.EndProcessGroupId > 0 ? o.EndProcessGroupId : o.ProcessGroupId,
                             string.IsNullOrEmpty(o.EndSectionName) ? o.SectionName : o.EndSectionName))
                {
                    if (k.ProcessGroupId != processGroupId) continue;
                    var pgEntity = batchPgs.FirstOrDefault(p => p.Id == k.ProcessGroupId);
                    var outsourceSeq = pgEntity?.GetSectionSequence(k.SectionKey) ?? 0;
                    if (outsourceSeq > prevMax) prevMax = outsourceSeq;
                }
            }
            // 全部检验记录（过程 + 成品）：与批次进度三源合一同一口径
            var inspectMax = await _context.QualityInspectionRecords
                .Where(pi => pi.ProductionBatchId == batch.Id && pi.ProcessGroupId == processGroupId && pi.InspectionDate.Date < request.InDate.Date)
                .MaxAsync(pi => (int?)pi.SequenceNumber) ?? 0;
            if (inspectMax > prevMax) prevMax = inspectMax;

            var maxAllowed = prevMax + 7;
            if (sequenceNumber > maxAllowed)
                throw new BusinessException($"执行序号({sequenceNumber})超过该日期前已执行最大值({prevMax})+7={maxAllowed}");
        }

        // 生产模式列表用于计算产类（复用前面已加载的 batchPgs）
        var pgList = batchPgs;

        // 操作人强制实名：非空才校验，未命中启用员工表即拒绝
        await _operatorNameValidator.EnsureValidOrThrowAsync(request.Operator);

        var entity = new ProductionRecord
        {
            ProductionBatchId = batch.Id,
            ProcessGroupId = processGroupId ?? 0,
            ProcessName = request.ProcessName,
            ManufacturingSpec = request.ManufacturingSpec,
            SectionName = request.SectionName,
            SequenceNumber = sequenceNumber,
            ExecDate = request.InDate,
            EquipmentName = request.EquipmentName,
            Operator = request.Operator,
            Shift = (request.Shift ?? ShiftHelper.GetShiftByTime()).ToString(),
            Quantity = request.Quantity ?? 0,
            Weight = request.Weight ?? 0,
            ProductionBatchNo = batch.ProductionBatchNo,
            TagNo = request.TagNo ?? batch.TagNo,
            PlantGrade = string.IsNullOrWhiteSpace(request.PlantGrade) ? batch.PlantGrade : request.PlantGrade,
            Remark = request.Remark,
            DataSource = DataSourceKeys.Normalize(request.DataSource),
            ProductStatus = ProductStatusHelper.Calculate(
                request.ProcessName, request.ManufacturingSpec, batch.ManufacturingItem, pgList, batch.Specification)
        };

        _context.ProductionRecords.Add(entity);
        await _context.SaveChangesAsync();
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(batch.Id);

        return new PicklingInRecordDto
        {
            Id = entity.Id,
            ProductionBatchId = entity.ProductionBatchId,
            ProcessGroupId = entity.ProcessGroupId,
            ProductionBatchNo = batch.ProductionBatchNo,
            ProcessName = entity.ProcessName,
            ManufacturingSpec = entity.ManufacturingSpec,
            SectionName = entity.SectionName,
            SequenceNumber = entity.SequenceNumber,
            InDate = entity.ExecDate,
            Status = PicklingStatus.Soaking,
            EquipmentName = entity.EquipmentName,
            Operator = entity.Operator,
            Shift = EnumHelper.TryParse<ShiftType>(entity.Shift),
            Quantity = entity.Quantity,
            Weight = entity.Weight,
            ProductStatus = entity.ProductStatus,
            TagNo = entity.TagNo,
            PlantGrade = entity.PlantGrade,
            Remark = entity.Remark,
            DataSource = entity.DataSource,
            CompletedDataSource = entity.CompletedDataSource,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime
        };
    }

    public async Task<List<PicklingInRecordDto>> BatchCreateAsync(List<CreatePicklingInRecordRequest> requests)
    {
        if (requests.Count == 0)
            return new List<PicklingInRecordDto>();

        var sectionPrereqMap = await _processDefService.GetSectionPrerequisiteMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();

        // 预加载所有涉及批次
        var batchNos = requests.Select(r => r.ProductionBatchNo).Distinct().ToList();
        var batches = await _context.ProductionBatches
            .Where(b => batchNos.Contains(b.ProductionBatchNo))
            .ToDictionaryAsync(b => b.ProductionBatchNo);
        foreach (var bn in batchNos)
        {
            if (!batches.ContainsKey(bn))
                throw new BusinessException($"批次不存在: {bn}");
        }

        // 预加载所有涉及批次的生产模式
        var allBatchIds = batches.Values.Select(b => b.Id).ToList();
        var allProcessGroups = await _context.ProcessGroups
            .Where(pg => allBatchIds.Contains(pg.ProductionBatchId))
            .ToListAsync();
        var pgByBatch = allProcessGroups
            .GroupBy(pg => pg.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 预查询已有的酸洗记录（用于重复校验和跳跃验证）
        var existingRecords = await _context.ProductionRecords
            .Where(pr => allBatchIds.Contains(pr.ProductionBatchId)
                && (pr.SectionName == SectionKeys.Degrease || pr.SectionName == SectionKeys.Pickle))
            .ToListAsync();
        var recordsByBatch = existingRecords
            .GroupBy(r => r.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 预查询已存在的变形三工段记录（生产记录 + 委外；合表后生产记录已含酸洗行）
        var deformationSectionNames = new[]
        {
            SectionKeys.ColdRolling, SectionKeys.ColdDraw, SectionKeys.OtherDeformation
        };
        var existingDeformation = new HashSet<(int batchId, int pgId, string sectionName)>();
        var prodDeformation = await _context.ProductionRecords
            .Where(r => allBatchIds.Contains(r.ProductionBatchId) && deformationSectionNames.Contains(r.SectionName))
            .Select(r => new { r.ProductionBatchId, r.ProcessGroupId, r.SectionName })
            .ToListAsync();
        foreach (var item in prodDeformation)
            existingDeformation.Add((item.ProductionBatchId, item.ProcessGroupId, item.SectionName));
        // 委外：多工段按「起始→截止」区间覆盖，区间内落在变形三工段的工位同样视为已存在
        var outsourcedDeformation = await _context.SectionOutsources
            .Where(o => allBatchIds.Contains(o.ProductionBatchId))
            .Select(o => new
            {
                o.ProductionBatchId, o.ProcessGroupId, o.SectionName,
                o.EndProcessGroupId, o.EndSectionName
            })
            .ToListAsync();
        foreach (var item in outsourcedDeformation)
        {
            var map = pgByBatch.GetValueOrDefault(item.ProductionBatchId)?.BuildGlobalSectionSequenceMap();
            if (map == null) continue;
            foreach (var k in map.EnumerateSectionRange(
                         item.ProcessGroupId, item.SectionName,
                         item.EndProcessGroupId > 0 ? item.EndProcessGroupId : item.ProcessGroupId,
                         string.IsNullOrEmpty(item.EndSectionName) ? item.SectionName : item.EndSectionName))
            {
                if (deformationSectionNames.Contains(k.SectionKey, StringComparer.OrdinalIgnoreCase))
                    existingDeformation.Add((item.ProductionBatchId, k.ProcessGroupId, k.SectionKey));
            }
        }

        var errors = new List<string>();
        var entities = new List<ProductionRecord>();
        var pendingKeys = new HashSet<(int batchId, int pgId, string section)>();
        // 报错文案取配置表显示名（含不在 SectionKeys 内的自定义工段）
        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();

        // 操作人强制实名：预加载启用员工快照，逐行校验
        var activeEmployees = await _operatorNameValidator.LoadActiveAsync();

        // 收集本次提交中的变形三工段记录
        var pendingDeformation = new HashSet<(int batchId, int pgId, string sectionName)>();
        foreach (var request in requests)
        {
            if (!deformationSectionNames.Contains(request.SectionName)) continue;
            if (!batches.TryGetValue(request.ProductionBatchNo, out var batch)) continue;
            var pgId = request.ProcessGroupId;
            if (pgId == null || pgId == 0)
            {
                var matchedPg = pgByBatch.GetValueOrDefault(batch.Id)?
                    .FirstOrDefault(pg => pg.ProcessName == request.ProcessName && pg.ManufacturingSpec == request.ManufacturingSpec);
                pgId = matchedPg?.Id;
            }
            if (pgId > 0)
                pendingDeformation.Add((batch.Id, pgId.Value, request.SectionName));
        }

        // 逐行验证
        for (int i = 0; i < requests.Count; i++)
        {
            var request = requests[i];

            if (!IsPicklingSection(request.SectionName))
            {
                errors.Add($"第{i + 1}行：工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」不是去油/酸洗工段，无法提交");
                continue;
            }

            // 操作人强制实名：非空才校验，未命中启用员工表收集进 errors
            var opUnmatched = OperatorNameHelper.FindUnmatched(activeEmployees, request.Operator);
            if (opUnmatched.Count > 0)
                errors.Add($"第{i + 1}行：操作人「{string.Join("、", opUnmatched)}」不在启用员工表中，请选择有效操作人");

            if (!batches.TryGetValue(request.ProductionBatchNo, out var batch))
            {
                errors.Add($"第{i + 1}行：批次不存在: {request.ProductionBatchNo}");
                continue;
            }
            var batchId = batch.Id;

            // 解析 ProcessGroupId
            var processGroupId = request.ProcessGroupId;
            var sequenceNumber = request.SequenceNumber;
            if (processGroupId == null || processGroupId == 0)
            {
                var matchedPg = pgByBatch.GetValueOrDefault(batchId)?
                    .FirstOrDefault(pg => pg.ProcessName == request.ProcessName && pg.ManufacturingSpec == request.ManufacturingSpec);
                processGroupId = matchedPg?.Id;
                if (matchedPg != null)
                    sequenceNumber = matchedPg.GetSectionSequence(request.SectionName) ?? 0;
            }
            else
            {
                var pg = allProcessGroups.FirstOrDefault(p => p.Id == processGroupId.Value);
                if (pg != null)
                    sequenceNumber = pg.GetSectionSequence(request.SectionName) ?? 0;
            }

            if (sequenceNumber == 0)
            {
                errors.Add($"第{i + 1}行：工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」不存在于生产模式「{ProcessDisplayText(request.ProcessName, processNameMap)}」中，无法提交");
                continue;
            }
            if (processGroupId == null || processGroupId == 0)
            {
                errors.Add($"第{i + 1}行：未找到匹配的生产模式，无法提交");
                continue;
            }

            // 规则：加工重量不能大于批次现有效原料重量
            if (request.Weight.HasValue && request.Weight > 0 && request.Weight > (batch.CurrentValidWeight ?? batch.InputWeight))
            {
                errors.Add($"第{i + 1}行：加工重量({request.Weight})不能大于有效原料重量({batch.CurrentValidWeight ?? batch.InputWeight})");
                continue;
            }

            // 重复校验：同批次+同生产模式+同工段 → 重复（pendingKeys 模式）
            if (processGroupId > 0)
            {
                var key = (batchId, processGroupId.Value, request.SectionName);
                var dupInDb = recordsByBatch.GetValueOrDefault(batchId, new List<ProductionRecord>())
                    .Any(r => r.ProcessGroupId == processGroupId.Value && r.SectionName == request.SectionName);
                var dupInPending = pendingKeys.Contains(key);
                if (dupInDb || dupInPending)
                {
                    errors.Add($"第{i + 1}行：工段「{SectionDisplayText(request.SectionName, sectionNameMap)}」在该批次该生产模式中已存在入缸记录，不能重复创建");
                    continue;
                }
                pendingKeys.Add(key);
            }

            // 变形类生产模式必须先有对应前置工段记录
            //   冷轧类 →「冷轧」；拉机（冷拔）类 →「冷拔」；其它变形类（弯管/打波/打翅等）→「其它变形」
            var pgName = allProcessGroups.FirstOrDefault(p => p.Id == processGroupId.Value)?.ProcessName ?? request.ProcessName;
            var pgKey = ProcessKeys.ToKey(pgName) ?? pgName;
            if (!string.IsNullOrEmpty(pgKey) && sectionPrereqMap.TryGetValue(pgKey, out var requiredSection))
            {
                var hasPrerequisite = existingDeformation.Contains((batchId, processGroupId.Value, requiredSection))
                    || pendingDeformation.Contains((batchId, processGroupId.Value, requiredSection));
                if (!hasPrerequisite)
                {
                    var pgDisplay = processNameMap.TryGetValue(pgKey, out var pn) ? pn : ProcessKeys.ToChinese(pgName);
                    errors.Add($"第{i + 1}行：生产模式「{pgDisplay}」必须首先记录「{SectionDisplayText(requiredSection, sectionNameMap)}」工段，才能进行去油/酸洗");
                    continue;
                }
            }

            // 「执行序号跳跃」规则已于 2026-11-06 统一废弃（生产报工/去油酸洗/过程检验三条路径一致），
            // 序号只表达工段在生成模式内的步骤位置，不作为跨日期的人为跳号约束

            // 计算产类
            var pgList = pgByBatch.GetValueOrDefault(batchId, new List<ProcessGroup>());

            entities.Add(new ProductionRecord
            {
                ProductionBatchId = batchId,
                ProcessGroupId = processGroupId.Value,
                ProcessName = request.ProcessName,
                ManufacturingSpec = request.ManufacturingSpec,
                SectionName = request.SectionName,
                SequenceNumber = sequenceNumber,
                ExecDate = request.InDate,
                EquipmentName = request.EquipmentName,
                Operator = request.Operator,
                Shift = request.Shift?.ToString(),
                Quantity = request.Quantity ?? 0,
                Weight = request.Weight ?? 0,
                ProductionBatchNo = batch.ProductionBatchNo,
                TagNo = request.TagNo ?? batch.TagNo,
                PlantGrade = string.IsNullOrWhiteSpace(request.PlantGrade) ? batch.PlantGrade : request.PlantGrade,
                Remark = request.Remark,
                DataSource = DataSourceKeys.Normalize(request.DataSource),
                ProductStatus = ProductStatusHelper.Calculate(
                    request.ProcessName, request.ManufacturingSpec, batch.ManufacturingItem, pgList, batch.Specification)
            });
        }

        if (errors.Any())
            throw new BusinessException(string.Join("；", errors));

        _context.ProductionRecords.AddRange(entities);
        await _context.SaveChangesAsync();

        // 批量刷新批次追踪字段
        var distinctBatchIds = entities.Select(e => e.ProductionBatchId).Distinct().ToList();
        foreach (var bid in distinctBatchIds)
            await _productionRecordService.RefreshBatchTrackingFieldsAsync(bid);

        // 构建 DTO
        return entities.Select(e =>
        {
            var batch = batches.Values.FirstOrDefault(b => b.Id == e.ProductionBatchId);
            return new PicklingInRecordDto
            {
                Id = e.Id,
                ProductionBatchId = e.ProductionBatchId,
                ProcessGroupId = e.ProcessGroupId,
                ProductionBatchNo = batch?.ProductionBatchNo ?? "",
                ProcessName = e.ProcessName,
                ManufacturingSpec = e.ManufacturingSpec,
                SectionName = e.SectionName,
                SequenceNumber = e.SequenceNumber,
                InDate = e.ExecDate,
                Status = PicklingStatus.Soaking,
                EquipmentName = e.EquipmentName,
                Operator = e.Operator,
                Shift = EnumHelper.TryParse<ShiftType>(e.Shift),
                Quantity = e.Quantity,
                Weight = e.Weight,
                ProductStatus = e.ProductStatus,
                TagNo = e.TagNo,
                PlantGrade = e.PlantGrade,
                Remark = e.Remark,
                DataSource = e.DataSource,
                CompletedDataSource = e.CompletedDataSource,
                CreatedTime = e.CreatedTime,
                UpdatedTime = e.UpdatedTime
            };
        }).ToList();
    }

    public async Task<PicklingInRecordDto> UpdateAsync(int id, UpdatePicklingInRecordRequest request)
    {
        var entity = await _context.ProductionRecords
            .Include(s => s.ProductionBatch)
            .Where(s => (s.SectionName == SectionKeys.Degrease || s.SectionName == SectionKeys.Pickle) && s.Id == id)
            .FirstOrDefaultAsync()
            ?? throw new BusinessException($"入缸记录不存在: {id}");

        // 操作人强制实名：非空才校验（只校验新传入值）
        await _operatorNameValidator.EnsureValidOrThrowAsync(request.Operator);

        if (request.InDate.HasValue)
            entity.ExecDate = request.InDate.Value;
        if (request.EquipmentName != null)
            entity.EquipmentName = request.EquipmentName;
        if (request.Operator != null)
            entity.Operator = request.Operator;
        if (request.Shift != null)
            entity.Shift = request.Shift.ToString();
        if (request.Quantity.HasValue)
            entity.Quantity = request.Quantity.Value;
        if (request.Weight.HasValue)
        {
            // 校验：编辑重量不能超过批次现有效原料重量
            if (request.Weight > 0 && entity.ProductionBatch != null
                && request.Weight > (entity.ProductionBatch.CurrentValidWeight ?? entity.ProductionBatch.InputWeight))
                throw new BusinessException($"加工重量({request.Weight})不能大于有效原料重量({entity.ProductionBatch.CurrentValidWeight ?? entity.ProductionBatch.InputWeight})");
            entity.Weight = request.Weight.Value;
        }
        if (request.Remark != null)
            entity.Remark = request.Remark;

        // 重算产品状态（产类）：与生产记录行为一致，更新时基于批次最新信息刷新
        if (entity.ProductionBatch != null)
        {
            var pgList = await _context.ProcessGroups
                .Where(pg => pg.ProductionBatchId == entity.ProductionBatchId)
                .ToListAsync();

            // 语义A：更新时重对齐序号 = 工段步骤号（生产模式编辑后纠正漂移；工段不在生产模式时保留原值）
            var inPg = pgList.FirstOrDefault(pg => pg.Id == entity.ProcessGroupId);
            if (inPg != null)
            {
                var inSeq = inPg.GetSectionSequence(entity.SectionName);
                if (inSeq.HasValue)
                    entity.SequenceNumber = inSeq.Value;
            }

            entity.ProductStatus = ProductStatusHelper.Calculate(
                entity.ProcessName, entity.ManufacturingSpec, entity.ProductionBatch.ManufacturingItem, pgList, entity.ProductionBatch.Specification);
        }

        await _context.SaveChangesAsync();
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(entity.ProductionBatchId);

        return new PicklingInRecordDto
        {
            Id = entity.Id,
            ProductionBatchId = entity.ProductionBatchId,
            ProcessGroupId = entity.ProcessGroupId,
            ProductionBatchNo = entity.ProductionBatch!.ProductionBatchNo,
            ProcessName = entity.ProcessName,
            ManufacturingSpec = entity.ManufacturingSpec,
            SectionName = entity.SectionName,
            SequenceNumber = entity.SequenceNumber,
            InDate = entity.ExecDate,
            Status = entity.CompletedDate != null ? PicklingStatus.Completed : PicklingStatus.Soaking,
            EquipmentName = entity.EquipmentName,
            Operator = entity.Operator,
            Shift = EnumHelper.TryParse<ShiftType>(entity.Shift),
            Quantity = entity.Quantity,
            Weight = entity.Weight,
            ProductStatus = entity.ProductStatus,
            TagNo = entity.TagNo,
            PlantGrade = entity.PlantGrade,
            Remark = entity.Remark,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime,
            CompleteDate = entity.CompletedDate,
            CompleteShift = entity.CompletedShift is null ? null : EnumHelper.TryParse<ShiftType>(entity.CompletedShift),
            CompleteOperator = entity.CompletedOperator,
            DataSource = entity.DataSource,
            CompletedDataSource = entity.CompletedDataSource
        };
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.ProductionRecords
            .Where(s => (s.SectionName == SectionKeys.Degrease || s.SectionName == SectionKeys.Pickle) && s.Id == id)
            .FirstOrDefaultAsync()
            ?? throw new BusinessException($"入缸记录不存在: {id}");

        if (entity.CompletedDate != null)
            throw new BusinessException("该入缸记录已有完工记录，无法删除。请先删除完工记录");

        _context.ProductionRecords.Remove(entity);
        await _context.SaveChangesAsync();
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(entity.ProductionBatchId);
    }

    // ========== 完工记录 ==========

    public async Task<PagedResult<PicklingOutRecordDto>> GetOutRecordsPagedAsync(QueryParams query)
    {
        var queryable = PicklingQuery()
            .Include(r => r.ProductionBatch)
            .Where(r => r.CompletedDate != null);

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(r =>
                r.ProductionBatch.ProductionBatchNo.Contains(kw) ||
                r.ProcessName.Contains(kw) ||
                r.SectionName.Contains(kw) ||
                (r.CompletedRemark != null && r.CompletedRemark.Contains(kw)) ||
                (r.EquipmentName != null && r.EquipmentName.Contains(kw)) ||
                (r.Operator != null && r.Operator.Contains(kw)) ||
                (r.CompletedOperator != null && r.CompletedOperator.Contains(kw)) ||
                (r.Shift != null && r.Shift.Contains(kw)) ||
                (r.CompletedShift != null && r.CompletedShift.Contains(kw)) ||
                (r.ManufacturingSpec != null && r.ManufacturingSpec.Contains(kw)) ||
                (r.TagNo != null && r.TagNo.Contains(kw)) ||
                (r.PlantGrade != null && r.PlantGrade.Contains(kw)));
        }

        // 完工日期范围筛选
        if (query.CompleteDateFrom.HasValue)
        {
            var from = query.CompleteDateFrom.Value.Date;
            queryable = queryable.Where(r => r.CompletedDate >= from);
        }
        if (query.CompleteDateTo.HasValue)
        {
            var to = query.CompleteDateTo.Value.Date.AddDays(1);
            queryable = queryable.Where(r => r.CompletedDate < to);
        }

        // 列头筛选：完工侧字段映射到 Completed* 列（实体无同名列，ApplyFilters 反射不到），手工处理后摘除
        if (query.Filters != null)
        {
            var batchNoFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("ProductionBatchNo", StringComparison.OrdinalIgnoreCase));
            if (batchNoFilter != null && batchNoFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => batchNoFilter.Values.Contains(r.ProductionBatch.ProductionBatchNo));
                query.Filters.Remove(batchNoFilter);
            }

            var completeDateFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("CompleteDate", StringComparison.OrdinalIgnoreCase));
            if (completeDateFilter != null && completeDateFilter.Values?.Count > 0)
            {
                var dates = completeDateFilter.Values
                    .Select(v => DateTime.TryParse(v, out var d) ? (DateTime?)d.Date : null)
                    .Where(d => d.HasValue)
                    .Select(d => d!.Value)
                    .ToList();
                if (dates.Count > 0)
                {
                    queryable = queryable.Where(r => r.CompletedDate != null && dates.Contains(r.CompletedDate.Value.Date));
                    query.Filters.Remove(completeDateFilter);
                }
            }

            var remarkFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("Remark", StringComparison.OrdinalIgnoreCase));
            if (remarkFilter != null && remarkFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.CompletedRemark != null && remarkFilter.Values.Contains(r.CompletedRemark));
                query.Filters.Remove(remarkFilter);
            }

            var operatorFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("Operator", StringComparison.OrdinalIgnoreCase));
            if (operatorFilter != null && operatorFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.CompletedOperator != null && operatorFilter.Values.Contains(r.CompletedOperator));
                query.Filters.Remove(operatorFilter);
            }

            var shiftFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("Shift", StringComparison.OrdinalIgnoreCase));
            if (shiftFilter != null && shiftFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(r => r.CompletedShift != null && shiftFilter.Values.Contains(r.CompletedShift));
                query.Filters.Remove(shiftFilter);
            }
        }

        // 其余列头筛选（ProcessName/SectionName/EquipmentName/Quantity/Weight/ProductStatus/TagNo/PlantGrade/ManufacturingSpec）反射可命中
        queryable = queryable.ApplyFilters(query.Filters);

        var totalCount = await queryable.CountAsync();

        queryable = (query.SortBy?.ToLower(), query.IsDescending) switch
        {
            ("productionbatchno", false) => queryable.OrderBy(r => r.ProductionBatch.ProductionBatchNo),
            ("productionbatchno", true) => queryable.OrderByDescending(r => r.ProductionBatch.ProductionBatchNo),
            ("processname", false) => queryable.OrderBy(r => r.ProcessName ?? ""),
            ("processname", true) => queryable.OrderByDescending(r => r.ProcessName ?? ""),
            ("tagno", false) => queryable.OrderBy(r => r.TagNo ?? ""),
            ("tagno", true) => queryable.OrderByDescending(r => r.TagNo ?? ""),
            ("completedate", false) => queryable.OrderBy(r => r.CompletedDate),
            ("completedate", true) => queryable.OrderByDescending(r => r.CompletedDate),
            ("equipmentname", false) => queryable.OrderBy(r => r.EquipmentName ?? ""),
            ("equipmentname", true) => queryable.OrderByDescending(r => r.EquipmentName ?? ""),
            ("operator", false) => queryable.OrderBy(r => r.CompletedOperator ?? ""),
            ("operator", true) => queryable.OrderByDescending(r => r.CompletedOperator ?? ""),
            ("shift", false) => queryable.OrderBy(r => r.CompletedShift ?? ""),
            ("shift", true) => queryable.OrderByDescending(r => r.CompletedShift ?? ""),
            ("quantity", false) => queryable.OrderBy(r => r.Quantity ?? 0),
            ("quantity", true) => queryable.OrderByDescending(r => r.Quantity ?? 0),
            ("weight", false) => queryable.OrderBy(r => r.Weight ?? 0),
            ("weight", true) => queryable.OrderByDescending(r => r.Weight ?? 0),
            ("productstatus", false) => queryable.OrderBy(r => r.ProductStatus ?? ""),
            ("productstatus", true) => queryable.OrderByDescending(r => r.ProductStatus ?? ""),
            ("sectionname", false) => queryable.OrderBy(r => r.SectionName ?? ""),
            ("sectionname", true) => queryable.OrderByDescending(r => r.SectionName ?? ""),
            ("manufacturingspec", false) => queryable.OrderBy(r => r.ManufacturingSpec ?? ""),
            ("manufacturingspec", true) => queryable.OrderByDescending(r => r.ManufacturingSpec ?? ""),
            ("plantgrade", false) => queryable.OrderBy(r => r.PlantGrade ?? ""),
            ("plantgrade", true) => queryable.OrderByDescending(r => r.PlantGrade ?? ""),
            ("remark", false) => queryable.OrderBy(r => r.CompletedRemark ?? ""),
            ("remark", true) => queryable.OrderByDescending(r => r.CompletedRemark ?? ""),
            ("updatedtime", false) => queryable.OrderBy(r => r.UpdatedTime),
            ("updatedtime", true) => queryable.OrderByDescending(r => r.UpdatedTime),
            _ => query.IsDescending
                ? queryable.OrderByDescending(r => r.CreatedTime)
                : queryable.OrderBy(r => r.CreatedTime)
        };

        var rawItems = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(r => new
            {
                Id = r.Id,
                CompleteDate = r.CompletedDate,
                Remark = r.CompletedRemark,
                CreatedTime = r.CreatedTime,
                UpdatedTime = r.UpdatedTime,
                ProductionBatchId = r.ProductionBatchId,
                ProductionBatchNo = r.ProductionBatch.ProductionBatchNo,
                ProcessName = r.ProcessName,
                ManufacturingSpec = r.ManufacturingSpec,
                SectionName = r.SectionName,
                TagNo = r.TagNo,
                PlantGrade = r.PlantGrade,
                EquipmentName = r.EquipmentName,
                Operator = r.CompletedOperator ?? r.Operator,
                Shift = r.CompletedShift ?? r.Shift,
                Quantity = r.Quantity,
                Weight = r.Weight,
                ProductStatus = r.ProductStatus,
                CompletedDataSource = r.CompletedDataSource
            })
            .ToListAsync();

        var items = rawItems.Select(r => new PicklingOutRecordDto
        {
            Id = r.Id,
            PicklingInRecordId = r.Id,
            CompleteDate = r.CompleteDate ?? default,
            Remark = r.Remark,
            CreatedTime = r.CreatedTime,
            UpdatedTime = r.UpdatedTime,
            ProductionBatchId = r.ProductionBatchId,
            ProductionBatchNo = r.ProductionBatchNo,
            ProcessName = r.ProcessName,
            ManufacturingSpec = r.ManufacturingSpec,
            SectionName = r.SectionName,
            TagNo = r.TagNo,
            PlantGrade = r.PlantGrade,
            EquipmentName = r.EquipmentName,
            Operator = r.Operator,
            Shift = EnumHelper.TryParse<ShiftType>(r.Shift),
            Quantity = r.Quantity,
            Weight = r.Weight,
            ProductStatus = r.ProductStatus,
            CompletedDataSource = r.CompletedDataSource
        }).ToList();

        return new PagedResult<PicklingOutRecordDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<PicklingOutRecordDto> CreateOutRecordAsync(CreatePicklingOutRecordRequest request)
    {
        var entity = await _context.ProductionRecords
            .Include(p => p.ProductionBatch)
            .Where(p => (p.SectionName == SectionKeys.Degrease || p.SectionName == SectionKeys.Pickle)
                && p.Id == request.PicklingInRecordId)
            .FirstOrDefaultAsync()
            ?? throw new BusinessException($"入缸记录不存在: {request.PicklingInRecordId}");

        if (entity.CompletedDate != null)
            throw new BusinessException("该入缸记录已完工，不能重复完工");

        // 出缸操作人必填且实名（不得沿用入缸操作人，避免把入缸人员静默登记为出缸人员）
        if (string.IsNullOrWhiteSpace(request.Operator))
            throw new BusinessException("出缸操作人不能为空");
        await _operatorNameValidator.EnsureValidOrThrowAsync(request.Operator);

        // 入缸-出缸 1:1：出缸只补完工列，数量/重量/设备等继续沿用同一行（不另存快照）
        entity.CompletedDate = request.CompleteDate;
        entity.CompletedRemark = request.Remark;
        entity.CompletedOperator = request.Operator.Trim();
        entity.CompletedShift = (request.Shift ?? ShiftHelper.GetShiftByTime()).ToString();
        entity.CompletedDataSource = DataSourceKeys.Normalize(request.DataSource);

        await _context.SaveChangesAsync();
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(entity.ProductionBatchId);

        return new PicklingOutRecordDto
        {
            Id = entity.Id,
            PicklingInRecordId = entity.Id,
            CompleteDate = entity.CompletedDate.Value,
            Remark = entity.CompletedRemark,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime,
            ProductionBatchId = entity.ProductionBatchId,
            ManufacturingSpec = entity.ManufacturingSpec,
            SectionName = entity.SectionName,
            PlantGrade = entity.PlantGrade,
            ProductionBatchNo = entity.ProductionBatch.ProductionBatchNo,
            ProcessName = entity.ProcessName,
            TagNo = entity.TagNo,
            EquipmentName = entity.EquipmentName,
            Operator = entity.CompletedOperator ?? entity.Operator,
            Shift = EnumHelper.TryParse<ShiftType>(entity.CompletedShift ?? entity.Shift),
            Quantity = entity.Quantity,
            Weight = entity.Weight,
            ProductStatus = entity.ProductStatus,
            CompletedDataSource = entity.CompletedDataSource
        };
    }

    public async Task<PicklingOutRecordDto> UpdateOutRecordAsync(int id, UpdatePicklingOutRecordRequest request)
    {
        var entity = await _context.ProductionRecords
            .Include(r => r.ProductionBatch)
            .Where(r => (r.SectionName == SectionKeys.Degrease || r.SectionName == SectionKeys.Pickle)
                && r.CompletedDate != null && r.Id == id)
            .FirstOrDefaultAsync()
            ?? throw new BusinessException($"完工记录不存在: {id}");

        // 出缸操作人必填且实名，不允许更新时清空
        if (string.IsNullOrWhiteSpace(request.Operator))
            throw new BusinessException("出缸操作人不能为空");
        await _operatorNameValidator.EnsureValidOrThrowAsync(request.Operator);

        if (request.CompleteDate.HasValue)
            entity.CompletedDate = request.CompleteDate.Value;
        if (request.Remark != null)
            entity.CompletedRemark = request.Remark;
        entity.CompletedOperator = request.Operator.Trim();
        if (request.Shift != null)
            entity.CompletedShift = request.Shift.ToString();

        await _context.SaveChangesAsync();
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(entity.ProductionBatchId);

        return new PicklingOutRecordDto
        {
            Id = entity.Id,
            PicklingInRecordId = entity.Id,
            CompleteDate = entity.CompletedDate ?? default,
            Remark = entity.CompletedRemark,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime,
            ProductionBatchId = entity.ProductionBatchId,
            ManufacturingSpec = entity.ManufacturingSpec,
            SectionName = entity.SectionName,
            PlantGrade = entity.PlantGrade,
            ProductionBatchNo = entity.ProductionBatch.ProductionBatchNo,
            ProcessName = entity.ProcessName,
            TagNo = entity.TagNo,
            EquipmentName = entity.EquipmentName,
            Operator = entity.CompletedOperator ?? entity.Operator,
            Shift = EnumHelper.TryParse<ShiftType>(entity.CompletedShift ?? entity.Shift),
            Quantity = entity.Quantity,
            Weight = entity.Weight,
            ProductStatus = entity.ProductStatus,
            CompletedDataSource = entity.CompletedDataSource
        };
    }

    public async Task DeleteOutRecordAsync(int id)
    {
        var entity = await _context.ProductionRecords
            .Where(r => (r.SectionName == SectionKeys.Degrease || r.SectionName == SectionKeys.Pickle)
                && r.CompletedDate != null && r.Id == id)
            .FirstOrDefaultAsync()
            ?? throw new BusinessException($"完工记录不存在: {id}");

        var batchId = entity.ProductionBatchId;

        // 恢复为浸泡中（清除完工列）
        entity.CompletedDate = null;
        entity.CompletedOperator = null;
        entity.CompletedShift = null;
        entity.CompletedRemark = null;
        entity.CompletedDataSource = null;

        await _context.SaveChangesAsync();
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(batchId);
    }

    // ========== 打印 ==========

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var items = await PicklingQuery()
            .Include(s => s.ProductionBatch)
            .Where(s => ids.Contains(s.Id))
            .ToListAsync();

        if (items.Count == 0)
            throw new BusinessException("未找到选中的数据");

        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        var data = items.Select(s => new Dictionary<string, object>
        {
            ["ProductionBatchNo"] = s.ProductionBatch.ProductionBatchNo,
            ["WorkOrderNo"] = s.ProductionBatch.WorkOrderNo ?? "",
            ["SalesOrderNo"] = s.ProductionBatch.SalesOrderNo ?? "",
            ["ProcessName"] = ProcessDisplayText(s.ProcessName, processNameMap),
            ["ManufacturingSpec"] = s.ManufacturingSpec ?? "",
            ["SequenceNumber"] = s.SequenceNumber,
            ["InDate"] = s.ExecDate.ToString("yyyy-MM-dd"),
            ["SectionName"] = SectionDisplayText(s.SectionName, sectionNameMap),
            ["EquipmentName"] = s.EquipmentName ?? "",
            ["Operator"] = s.Operator ?? "",
            ["Shift"] = EnumHelper.GetDisplayName<ShiftType>(s.Shift),
            ["Quantity"] = s.Quantity ?? 0,
            ["Weight"] = s.Weight ?? 0,
            ["ProductStatus"] = DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, s.ProductStatus) ?? "在制",
            ["TagNo"] = s.TagNo ?? "",
            ["PlantGrade"] = s.PlantGrade ?? "",
            ["Status"] = EnumHelper.GetDisplayName(s.CompletedDate != null ? PicklingStatus.Completed : PicklingStatus.Soaking),
            ["CompleteDate"] = s.CompletedDate?.ToString("yyyy-MM-dd") ?? "",
            ["CompleteShift"] = EnumHelper.TryParse<ShiftType>(s.CompletedShift) is { } cs ? EnumHelper.GetDisplayName(cs) : "",
            ["CompleteOperator"] = s.CompletedOperator ?? "",
            ["Remark"] = s.Remark ?? "",
            ["UpdatedTime"] = s.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")
        }).ToList();

        return TablePrintHelper.GeneratePdf("去油/酸洗入缸记录", data, columns);
    }

    // ========== 完工记录打印 ==========

    public async Task<byte[]> PrintOutBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var items = await PicklingQuery()
            .Include(s => s.ProductionBatch)
            .Where(s => s.CompletedDate != null && ids.Contains(s.Id))
            .ToListAsync();

        if (items.Count == 0)
            throw new BusinessException("未找到选中的数据");

        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        var data = items.Select(s => new Dictionary<string, object>
        {
            ["ProductionBatchNo"] = s.ProductionBatch.ProductionBatchNo,
            ["ProcessName"] = ProcessDisplayText(s.ProcessName, processNameMap),
            ["SectionName"] = SectionDisplayText(s.SectionName, sectionNameMap),
            ["ManufacturingSpec"] = s.ManufacturingSpec ?? "",
            ["CompleteDate"] = s.CompletedDate?.ToString("yyyy-MM-dd") ?? "",
            ["EquipmentName"] = s.EquipmentName ?? "",
            ["Operator"] = s.CompletedOperator ?? s.Operator ?? "",
            ["Shift"] = EnumHelper.GetDisplayName<ShiftType>(s.CompletedShift ?? s.Shift),
            ["Quantity"] = s.Quantity ?? 0,
            ["Weight"] = s.Weight ?? 0,
            ["ProductStatus"] = DictValueDisplayHelper.GetText(DictValueDefaults.ProductStatus, s.ProductStatus) ?? "在制",
            ["TagNo"] = s.TagNo ?? "",
            ["PlantGrade"] = s.PlantGrade ?? "",
            ["Remark"] = s.CompletedRemark ?? "",
            ["UpdatedTime"] = s.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")
        }).ToList();

        return TablePrintHelper.GeneratePdf("去油/酸洗完工记录", data, columns);
    }

    /// <summary>工段 Key/中文 → 打印显示中文（配置表优先，SectionKeys 兜底）</summary>
    private static string SectionDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? sectionNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && sectionNameMap != null && sectionNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return SectionKeys.ToChinese(keyOrName) ?? "";
    }

    /// <summary>生产模式 Key/中文 → 打印显示中文（配置表优先，ProcessKeys 兜底）</summary>
    private static string ProcessDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? processNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && processNameMap != null && processNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return ProcessKeys.ToChinese(keyOrName) ?? "";
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.PicklingFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            var dict = new Dictionary<string, List<string>>();
            var baseQuery = PicklingQuery();

            // 从酸洗记录获取各列去重值
            var processNames = await baseQuery
                .Where(s => s.ProcessName != null)
                .Select(s => s.ProcessName)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (processNames.Count > 0) dict["ProcessName"] = processNames;

            var sectionNames = await baseQuery
                .Where(s => s.SectionName != null)
                .Select(s => s.SectionName)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (sectionNames.Count > 0) dict["SectionName"] = sectionNames;

            var specs = await baseQuery
                .Where(s => s.ManufacturingSpec != null)
                .Select(s => s.ManufacturingSpec!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (specs.Count > 0) dict["ManufacturingSpec"] = specs;

            var tagNos = await baseQuery
                .Where(s => s.TagNo != null)
                .Select(s => s.TagNo!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (tagNos.Count > 0) dict["TagNo"] = tagNos;

            var plantGrades = await baseQuery
                .Where(s => s.PlantGrade != null)
                .Select(s => s.PlantGrade!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (plantGrades.Count > 0) dict["PlantGrade"] = plantGrades;

            var equipmentNames = await baseQuery
                .Where(s => s.EquipmentName != null)
                .Select(s => s.EquipmentName!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (equipmentNames.Count > 0) dict["EquipmentName"] = equipmentNames;

            var operators = await baseQuery
                .Where(s => s.Operator != null)
                .Select(s => s.Operator!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (operators.Count > 0) dict["Operator"] = operators;

            var shifts = await baseQuery
                .Where(s => s.Shift != null)
                .Select(s => s.Shift!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (shifts.Count > 0) dict["Shift"] = shifts;

            var sequenceNumbers = await baseQuery
                .Select(s => s.SequenceNumber.ToString())
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (sequenceNumbers.Count > 0) dict["SequenceNumber"] = sequenceNumbers;

            // ProductionBatchNo / 工单三字段来自导航属性
            var batchNos = await baseQuery
                .Include(s => s.ProductionBatch)
                .Where(s => s.ProductionBatch.ProductionBatchNo != null)
                .Select(s => s.ProductionBatch.ProductionBatchNo)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (batchNos.Count > 0) dict["ProductionBatchNo"] = batchNos;

            var workOrderNos = await baseQuery
                .Include(s => s.ProductionBatch)
                .Where(s => s.ProductionBatch.WorkOrderNo != null)
                .Select(s => s.ProductionBatch.WorkOrderNo)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (workOrderNos.Count > 0) dict["WorkOrderNo"] = workOrderNos;

            var salesOrderNos = await baseQuery
                .Include(s => s.ProductionBatch)
                .Where(s => s.ProductionBatch.SalesOrderNo != null)
                .Select(s => s.ProductionBatch.SalesOrderNo)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (salesOrderNos.Count > 0) dict["SalesOrderNo"] = salesOrderNos;

            var remarks = await baseQuery
                .Where(r => r.Remark != null)
                .Select(r => r.Remark!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (remarks.Count > 0) dict["Remark"] = remarks;

            var productStatusValues = await baseQuery
                .Where(r => r.ProductStatus != null)
                .Select(r => r.ProductStatus!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (productStatusValues.Count > 0) dict["ProductStatus"] = productStatusValues;

            // 入缸/完工日期候选（列头筛选 date 漏斗使用；取整天去重后于内存格式化 yyyy-MM-dd）
            var inDates = await baseQuery
                .Select(s => s.ExecDate.Date)
                .Distinct()
                .ToListAsync();
            if (inDates.Count > 0)
                dict["InDate"] = inDates.Select(d => d.ToString("yyyy-MM-dd")).OrderBy(x => x).ToList();

            var completeDates = await baseQuery
                .Where(s => s.CompletedDate != null)
                .Select(s => s.CompletedDate!.Value.Date)
                .Distinct()
                .ToListAsync();
            if (completeDates.Count > 0)
                dict["CompleteDate"] = completeDates.Select(d => d.ToString("yyyy-MM-dd")).OrderBy(x => x).ToList();

            return dict;
        }) ?? new Dictionary<string, List<string>>();
    }

    public async Task<List<PicklingInRecordDto>> GetByBatchAsync(string batchNo)
    {
        var rawItems = await PicklingQuery()
            .Include(s => s.ProductionBatch)
            .Where(s => s.ProductionBatch.ProductionBatchNo == batchNo)
            .OrderByDescending(s => s.ExecDate)
            .Select(s => new
            {
                Id = s.Id,
                ProductionBatchId = s.ProductionBatchId,
                ProcessGroupId = s.ProcessGroupId,
                ProductionBatchNo = s.ProductionBatch.ProductionBatchNo,
                ProcessName = s.ProcessName,
                ManufacturingSpec = s.ManufacturingSpec,
                SectionName = s.SectionName,
                SequenceNumber = s.SequenceNumber,
                InDate = s.ExecDate,
                Status = s.CompletedDate != null ? PicklingStatus.Completed : PicklingStatus.Soaking,
                EquipmentName = s.EquipmentName,
                Operator = s.Operator,
                Shift = s.Shift,
                Quantity = s.Quantity,
                Weight = s.Weight,
                ProductStatus = s.ProductStatus,
                TagNo = s.TagNo,
                PlantGrade = s.PlantGrade,
                Remark = s.Remark,
                CreatedTime = s.CreatedTime,
                UpdatedTime = s.UpdatedTime,
                DataSource = s.DataSource,
                CompletedDataSource = s.CompletedDataSource
            })
            .ToListAsync();

        return rawItems.Select(s => new PicklingInRecordDto
        {
            Id = s.Id,
            ProductionBatchId = s.ProductionBatchId,
            ProcessGroupId = s.ProcessGroupId,
            ProductionBatchNo = s.ProductionBatchNo,
            ProcessName = s.ProcessName,
            ManufacturingSpec = s.ManufacturingSpec,
            SectionName = s.SectionName,
            SequenceNumber = s.SequenceNumber,
            InDate = s.InDate,
            Status = s.Status,
            EquipmentName = s.EquipmentName,
            Operator = s.Operator,
            Shift = EnumHelper.TryParse<ShiftType>(s.Shift),
            Quantity = s.Quantity,
            Weight = s.Weight,
            ProductStatus = s.ProductStatus,
            TagNo = s.TagNo,
            PlantGrade = s.PlantGrade,
            Remark = s.Remark,
            CreatedTime = s.CreatedTime,
            UpdatedTime = s.UpdatedTime,
            DataSource = s.DataSource,
            CompletedDataSource = s.CompletedDataSource
        }).ToList();
    }

    public async Task<Dictionary<string, List<string>>> GetOutRecordFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.PicklingOutRecordFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            var dict = new Dictionary<string, List<string>>();
            var baseQuery = PicklingQuery().Where(r => r.CompletedDate != null);

            var processNames = await baseQuery
                .Where(r => r.ProcessName != null)
                .Select(r => r.ProcessName!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (processNames.Count > 0) dict["ProcessName"] = processNames;

            var sectionNames = await baseQuery
                .Where(r => r.SectionName != null)
                .Select(r => r.SectionName)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (sectionNames.Count > 0) dict["SectionName"] = sectionNames;

            var batchNos = await baseQuery
                .Include(r => r.ProductionBatch)
                .Where(r => r.ProductionBatch.ProductionBatchNo != null)
                .Select(r => r.ProductionBatch.ProductionBatchNo)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (batchNos.Count > 0) dict["ProductionBatchNo"] = batchNos;

            var equipmentNames = await baseQuery
                .Where(r => r.EquipmentName != null)
                .Select(r => r.EquipmentName!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (equipmentNames.Count > 0) dict["EquipmentName"] = equipmentNames;

            var operators = await baseQuery
                .Where(r => r.CompletedOperator != null)
                .Select(r => r.CompletedOperator!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (operators.Count > 0) dict["Operator"] = operators;

            var shifts = await baseQuery
                .Where(r => r.CompletedShift != null)
                .Select(r => r.CompletedShift!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (shifts.Count > 0) dict["Shift"] = shifts;

            var productStatusValues = await baseQuery
                .Where(r => r.ProductStatus != null).Select(r => r.ProductStatus!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (productStatusValues.Count > 0) dict["ProductStatus"] = productStatusValues;

            // 补充滤网：Remark / PlantGrade / TagNo / ManufacturingSpec（完工侧）
            var remarks = await baseQuery
                .Where(r => r.CompletedRemark != null)
                .Select(r => r.CompletedRemark!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (remarks.Count > 0) dict["Remark"] = remarks;

            var plantGrades = await baseQuery
                .Where(r => r.PlantGrade != null)
                .Select(r => r.PlantGrade!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (plantGrades.Count > 0) dict["PlantGrade"] = plantGrades;

            var tagNos = await baseQuery
                .Where(r => r.TagNo != null)
                .Select(r => r.TagNo!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (tagNos.Count > 0) dict["TagNo"] = tagNos;

            var mfSpecs = await baseQuery
                .Where(r => r.ManufacturingSpec != null)
                .Select(r => r.ManufacturingSpec!)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync();
            if (mfSpecs.Count > 0) dict["ManufacturingSpec"] = mfSpecs;

            // 完工日期候选（列头筛选 date 漏斗使用）
            var completeDates = await baseQuery
                .Select(r => r.CompletedDate!.Value.Date)
                .Distinct()
                .ToListAsync();
            if (completeDates.Count > 0)
                dict["CompleteDate"] = completeDates.Select(d => d.ToString("yyyy-MM-dd")).OrderBy(x => x).ToList();

            return dict;
        }) ?? new Dictionary<string, List<string>>();
    }
}
