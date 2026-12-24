using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Configuration;
using MES.Data.Entities.Quality;
using MES.Services.Extensions;
using MES.Services.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.Quality;

/// <summary>
/// 成品检验服务实现
/// </summary>
public class QualityInspectionRecordService : IQualityInspectionRecordService
{
    private readonly AppDbContext _context;
    private readonly ILogger<QualityInspectionRecordService> _logger;
    private readonly IWorkOrderExecutionService _workOrderExecutionService;
    private readonly IFixedLengthWorkOrderService _fixedLengthWorkOrderService;
    private readonly IMemoryCache _cache;
    private readonly IOperatorNameValidator _operatorNameValidator;
    private readonly IAttachmentStorage _storage;
    private readonly IProductionRecordService _productionRecordService;
    private readonly IConfigParameterService _configService;
    private readonly IProcessDefinitionService _processDefService;
    private readonly IOperationLogService? _operationLogService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();

    public QualityInspectionRecordService(
        AppDbContext context,
        ILogger<QualityInspectionRecordService> logger,
        IWorkOrderExecutionService workOrderExecutionService,
        IFixedLengthWorkOrderService fixedLengthWorkOrderService,
        IMemoryCache cache,
        IOperatorNameValidator operatorNameValidator,
        IAttachmentStorage storage,
        IProductionRecordService productionRecordService,
        IConfigParameterService configService,
        IProcessDefinitionService processDefService,
        IOperationLogService? operationLogService = null)
    {
        _context = context;
        _logger = logger;
        _workOrderExecutionService = workOrderExecutionService;
        _fixedLengthWorkOrderService = fixedLengthWorkOrderService;
        _cache = cache;
        _operatorNameValidator = operatorNameValidator;
        _storage = storage;
        _productionRecordService = productionRecordService;
        _configService = configService;
        _processDefService = processDefService;
        _operationLogService = operationLogService;
    }

    /// <summary>写操作日志（失败不影响业务，仅记警告）</summary>
    private async Task LogOperationAsync(int entityId, string operationType, string? detail, string? entityNo)
    {
        if (_operationLogService == null) return;
        try
        {
            await _operationLogService.AddLogAsync("QualityInspectionRecord", entityId, operationType, detail, entityNo);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "写操作日志失败（QualityInspectionRecord, {OperationType}, {EntityId}）", operationType, entityId);
        }
    }

    /// <summary>读取配置参数（进程内按类别缓存）</summary>
    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        if (!_configMaps.TryGetValue(category, out var map))
        {
            map = await _configService.GetConfigMapAsync(category);
            _configMaps[category] = map;
        }
        return map.GetValueOrDefault(key, defaultValue);
    }

    /// <summary>
    /// 本生产模式「检验单支重」（kg/支）—— 检验记录自动折算用（2026-12-14 修订）。
    /// <para>
    /// 口径（用户 2026-12-14 拍板）：
    /// </para>
    /// <list type="bullet">
    /// <item>成检（含未指定生产模式）= 成品单支重（定尺取产品单支量，否则取理论单支重）；</item>
    /// <item>非成检 = 锚点合格单支重 × (1 − 加工损耗率)：锚点只认「断切 / 定尺」（支数变化点位）
    /// 与「过程检流转支数」（2026-12-14 第 5 类锚点），<b>不与称重、投料关联</b>；
    /// <b>同模式前序过程检锚点</b>的单支重已含本道次加工损耗 → 直接采用，<b>不再乘 (1 − 加工损耗率)</b>（2026-12-14 修订）；</item>
    /// <item>无可用的断切/定尺锚点 → 理论兜底 = 本道次做完后理论重量 ÷ 本道次支数
    /// （本道次支数 = 现有效支数 × 截至本模式含本模式断切倍率；在制检不扣自身损耗）。</item>
    /// </list>
    /// <para>批次或生产模式缺失、现有效重量/支数缺失且无锚点时返回 null（前端回落手工填写）。</para>
    /// </summary>
    private async Task<decimal?> ResolveSectionUnitWeightAsync(
        ProductionBatch? batch,
        IReadOnlyCollection<ProcessGroup> processGroups,
        IReadOnlyCollection<ProductionRecord> records,
        IReadOnlyCollection<BatchWeighing> weighings,
        int? processGroupId,
        string? processName,
        IReadOnlyCollection<QualityInspectionRecord>? inspections = null)
    {
        // 成检（含未指定生产模式 → 按成检保守）：成品单支重
        if (InspectionModeHelper.IsFinalInspectionMode(processName))
            return batch?.ProductUnitWeight ?? batch?.TheoreticalUnitWeight;

        if (batch == null || !processGroupId.HasValue) return null;

        var groups = processGroups as IReadOnlyCollection<ProcessGroup> ?? processGroups.ToList();
        if (groups.Count == 0) return null;

        // 1) 锚点优先（2026-12-14）：只认本模式末尾的断切/定尺累计与过程检流转支数（含同模式前序过程检），不关联称重/投料
        var anchor = QuantityAnchorResolver.Resolve(
            batch, groups, records, weighings, processGroupId.Value,
            targetSectionName: null, quantityChangeOnly: true, inspections: inspections);
        if (anchor.UnitWeight is > 0)
        {
            // 同模式前序过程检锚点：单支重已含本道次加工损耗，不再二次扣减（2026-12-14 修订）
            if (anchor.IsSameModeInspectionAnchor)
                return Math.Round(anchor.UnitWeight.Value, 4, MidpointRounding.AwayFromZero);

            var rate = await GetConfigAsync("ProcessingDiscount", "GroupDiscountRate", 0.025m);
            return Math.Round(anchor.UnitWeight.Value * (1m - rate), 4, MidpointRounding.AwayFromZero);
        }

        // 2) 无锚点 → 理论兜底：本道次支数 & 本道次做完后重量
        int? sectionQuantity = null;
        if (batch.CurrentValidQty.HasValue)
        {
            decimal ratio = 1;
            foreach (var pg in groups
                .Where(p => p.GetNonEmptySections().Count > 0)
                .OrderBy(p => p.SequenceNumber)
                .ThenBy(p => p.Id))
            {
                ratio *= pg.CuttingTreatment ?? 1;
                if (pg.Id == processGroupId.Value)
                {
                    sectionQuantity = (int)Math.Round(
                        batch.CurrentValidQty.Value * (decimal)ratio, MidpointRounding.AwayFromZero);
                    break;
                }
            }
        }

        int? sectionWeight = null;
        if (batch.CurrentValidWeight.HasValue)
        {
            var discountRate = await GetConfigAsync("ProcessingDiscount", "GroupDiscountRate", 0.025m);
            var completed = ProcessDiscountCalculator.ComputeCompletedWeights(
                groups, batch.CurrentValidWeight.Value, discountRate);
            if (completed.TryGetValue(processGroupId.Value, out var weight))
                sectionWeight = weight;
        }

        if (sectionQuantity is not > 0 || sectionWeight is not > 0) return null;

        // 中间单支重保留 4 位，落库重量仍按 1 位小数收敛
        return Math.Round((decimal)sectionWeight.Value / sectionQuantity.Value, 4, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 是否过程检验记录：所选生产模式**不是**「成检」模式（与 SectionName 无关）。
    /// <para>
    /// ⚠️ 2026-11-03 起检验项与生产工段并级，表检 / 内窥 / 水压 … 都可能挂在过程生产模式行，
    /// 记录类型只看生产模式（「穿孔/冷轧…」= 过程检验；「成检」= 成品检验）。
    /// 统一口径见 <see cref="InspectionRecordFilters"/>。
    /// </para>
    /// </summary>
    private static bool IsProcessInspectionRecord(string? processName) =>
        InspectionRecordFilters.IsProcess(processName);

    /// <summary>
    /// 解析定尺长度字符串为数值，无法解析返回 null。
    /// <para>
    /// 2026-11-06 口径：<b>不再接受 "mm" 后缀</b>（"6000mm" 视为格式非法）——定尺长度只填纯数值。
    /// 存量数据里的 "6000mm" 由 <see cref="NormalizeFixedLength"/> 在写入时兼容归一。
    /// </para>
    /// </summary>
    private static decimal? ParseFixedLength(string? fixedLength)
    {
        if (string.IsNullOrWhiteSpace(fixedLength)) return null;
        return decimal.TryParse(fixedLength.Trim(), out var value) ? value : null;
    }

    /// <summary>
    /// 定尺长度写入归一（2026-11-06）：容忍存量 "6000mm"，统一存纯数值字符串（去尾零，"6000.0" → "6000"），
    /// 避免同值不同串导致下游按字符串比对失配。无法解析返回 null（调用方已完成格式校验）。
    /// </summary>
    private static string? NormalizeFixedLength(string? fixedLength)
    {
        if (string.IsNullOrWhiteSpace(fixedLength)) return null;
        var s = fixedLength.Trim();
        if (s.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
            s = s[..^2].Trim();
        return decimal.TryParse(s, out var value) ? value.ToString("G29") : null;
    }

    /// <summary>
    /// 定尺长度校验（2026-12-07 改为只认工单，新建 / 批量新建 / 列表内联编辑统一口径）。
    /// <para>
    /// 「定尺」= 否 → 完全不校验，定尺长度由写入侧清空。<br/>
    /// 「定尺」= 是 → 定尺长度必填（硬阻断，过程检验同样生效）；格式非法硬阻断。
    /// </para>
    /// <para>
    /// 仅<b>成检</b>生产模式行继续做归属校验：定尺长度必须属于该批次工单的定尺长度集合；
    /// 工单无定尺明细 → 硬阻断；「非工单」批次无可比对源 → 不阻断。
    /// </para>
    /// 返回 null 表示通过，否则返回提示文案（不含行号前缀，由调用方补充）。
    /// </summary>
    private static string? CheckFixedLength(
        string? workOrderNo,
        bool isFixedLength, string? fixedLength,
        HashSet<decimal> workOrderLengths,
        bool isFinalInspection)
    {
        // ① 定尺 = 否 → 定尺长度不参与任何校验（写入侧统一清空）
        if (!isFixedLength) return null;

        // ② 定尺 = 是 → 定尺长度必填（硬阻断，过程检验同样生效）
        if (string.IsNullOrWhiteSpace(fixedLength))
            return "定尺为「是」，定尺长度不能为空";

        // ③ 格式非法 → 硬阻断
        var parsed = ParseFixedLength(fixedLength);
        if (parsed == null) return $"定尺长度格式不正确({fixedLength})";

        // ④ 过程检验：不做归属校验
        if (!isFinalInspection) return null;

        // ⑤ 无真实工单（空 / 「非工单」）→ 无可比对源，不阻断
        if (string.IsNullOrWhiteSpace(workOrderNo)
            || string.Equals(workOrderNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.OrdinalIgnoreCase))
            return null;

        // ⑥ 工单无定尺明细 → 硬阻断
        if (workOrderLengths.Count == 0)
            return $"工单({workOrderNo})无定尺长度明细，不允许提交定尺长度";

        // ⑦ 必须属于该工单的定尺长度
        if (!workOrderLengths.Contains(parsed.Value))
            return $"定尺长度({fixedLength})不符合工单({workOrderNo})的定尺长度";

        return null;
    }

    /// <summary>
    /// 推导「定尺」默认值（2026-11-13）：批次所属工单的长度状态是否定尺族（定尺 / 多种定尺）。
    /// 「非工单」批次无工单可查，恒为 false。
    /// </summary>
    private async Task<bool> ResolveDefaultIsFixedLengthAsync(string? workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo)
            || string.Equals(workOrderNo, WorkOrderNoSentinel.NotWorkOrder, StringComparison.OrdinalIgnoreCase))
            return false;
        var status = await _context.WorkOrders.AsNoTracking()
            .Where(w => w.WorkOrderNo == workOrderNo)
            .Select(w => (LengthStatus?)w.LengthStatus)
            .FirstOrDefaultAsync();
        return status?.IsFixedFamily() == true;
    }

    /// <summary>
    /// 支数平衡（2026-12-14 P3 抽取）：检验支数 = 流转支数 + 严重次品支；让步支数含在流转支数内。
    /// 返回 null 表示通过，否则返回提示文案（不含行号前缀）。
    /// </summary>
    private static string? CheckQuantityBalance(int? quantity, int? qualifiedQuantity, int? defectTotalQuantity)
    {
        if (!quantity.HasValue)
            return null;
        var sum = (qualifiedQuantity ?? 0) + (defectTotalQuantity ?? 0);
        return quantity.Value != sum
            ? $"检验支数({quantity}) ≠ 流转支数({qualifiedQuantity ?? 0}) + 严重次品支({defectTotalQuantity ?? 0}) = {sum}"
            : null;
    }

    /// <summary>让步支数不得超过流转支数。返回 null 表示通过。</summary>
    private static string? CheckConcessionQuantity(int? concessionQuantity, int? qualifiedQuantity)
        => (concessionQuantity ?? 0) > (qualifiedQuantity ?? 0)
            ? $"让步支数({concessionQuantity})不能大于流转支数({qualifiedQuantity ?? 0})"
            : null;

    /// <summary>检验重量不得大于批次现有效原料重量（重量为空或 ≤0 时不校验）。返回 null 表示通过。</summary>
    private static string? CheckInspectionWeight(decimal? weight, decimal? maxWeight)
        => weight.HasValue && weight.Value > 0 && maxWeight.HasValue && weight.Value > maxWeight.Value
            ? $"检验重量({weight})不能大于现有效原料重量({maxWeight})"
            : null;

    private async Task TryRefreshBatchExecutionSummaryAsync(List<string> workOrderNos)
    {
        try
        {
            await _workOrderExecutionService.RefreshByWorkOrderNosAsync(workOrderNos);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "工单执行状况批量刷新失败（不影响主流程）: Count={Count}", workOrderNos.Count);
        }
    }

    public async Task<QualityInspectionRecordDto?> GetByIdAsync(int id)
    {
        var entity = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Include(r => r.ProductionBatch)
            .FirstOrDefaultAsync(r => r.Id == id);

        if (entity == null) return null;
        var pb = entity.ProductionBatch;

        return new QualityInspectionRecordDto
        {
            Id = entity.Id,
            SectionName = entity.SectionName,
            SequenceNumber = entity.SequenceNumber,
            ManufacturingSpec = entity.ManufacturingSpec,
            ProductStatus = entity.ProductStatus,
            ManufacturingItem = pb?.ManufacturingItem,
            InspectionDate = entity.InspectionDate,
            ProductionBatchNo = entity.ProductionBatchNo ?? "",
            ProductionBatchId = entity.ProductionBatchId,
            TagNo = entity.TagNo,
            WorkOrderNo = pb?.WorkOrderNo,
            SalesOrderNo = pb?.SalesOrderNo,
            SourceUnit = entity.SourceUnit,
            FurnaceNo = pb?.SourceHeatNo,
            PlantGrade = entity.PlantGrade,
            Specification = entity.Specification,
            IsFixedLength = entity.IsFixedLength,
            FixedLength = entity.FixedLength,
            Shift = entity.Shift,
            EquipmentName = entity.EquipmentName,
            Inspector = entity.Inspector,
            Quantity = entity.Quantity,
            Weight = entity.Weight,
            QualifiedQuantity = entity.QualifiedQuantity,
            ConcessionQuantity = entity.ConcessionQuantity,
            ConcessionDescription = entity.ConcessionDescription,
            DefectTotalQuantity = entity.DefectTotalQuantity,
            DefectDescription = entity.DefectDescription,
            Remark = entity.Remark,
            ProcessGroupId = entity.ProcessGroupId,
            ProcessName = entity.ProcessName,
            OuterDiameterRange = entity.OuterDiameterRange,
            WallThicknessRange = entity.WallThicknessRange,
            Pressure = entity.Pressure,
            HoldTime = entity.HoldTime,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime
        };
    }

    /// <summary>
    /// 列表查询过滤（关键字/日期/自定义筛选），分页查询与健康汇总共用
    /// </summary>
    private IQueryable<QualityInspectionRecord> ApplyListQueryFilters(IQueryable<QualityInspectionRecord> queryable, QueryParams query)
    {
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(r =>
                (r.ProductionBatchNo != null && r.ProductionBatchNo.Contains(kw)) ||
                (r.PlantGrade != null && r.PlantGrade.Contains(kw)) ||
                (r.Specification != null && r.Specification.Contains(kw)) ||
                (r.TagNo != null && r.TagNo.Contains(kw)) ||
                r.ProductionBatch.WorkOrderNo.Contains(kw) ||
                r.ProductionBatch.SalesOrderNo.Contains(kw) ||
                (r.SourceUnit != null && r.SourceUnit.Contains(kw)) ||
                (r.ProductionBatch.SourceHeatNo != null && r.ProductionBatch.SourceHeatNo.Contains(kw)) ||
                (r.ProcessName != null && r.ProcessName.Contains(kw)) ||
                r.SectionName.Contains(kw) ||
                (r.ManufacturingSpec != null && r.ManufacturingSpec.Contains(kw)) ||
                (r.ProductStatus != null && r.ProductStatus.Contains(kw)) ||
                (r.EquipmentName != null && r.EquipmentName.Contains(kw)) ||
                (r.Inspector != null && r.Inspector.Contains(kw)) ||
                (r.DefectDescription != null && r.DefectDescription.Contains(kw)) ||
                (r.OuterDiameterRange != null && r.OuterDiameterRange.Contains(kw)) ||
                (r.WallThicknessRange != null && r.WallThicknessRange.Contains(kw)));
        }

        if (query.InspectionDateFrom.HasValue)
            queryable = queryable.Where(r => r.InspectionDate >= query.InspectionDateFrom.Value);

        if (query.InspectionDateTo.HasValue)
            queryable = queryable.Where(r => r.InspectionDate < query.InspectionDateTo.Value.AddDays(1));

        // 自定义筛选：批量派生字段不在实体上，需通过 ProductionBatch 导航属性处理
        if (query.Filters != null && query.Filters.Count > 0)
        {
            var remainingFilters = new List<FilterDescriptor>();
            foreach (var filter in query.Filters)
            {
                if (filter.Operator != "in" || filter.Values == null || filter.Values.Count == 0)
                {
                    remainingFilters.Add(filter);
                    continue;
                }
                switch (filter.Field)
                {
                    case "PlantGrade":
                        queryable = queryable.Where(r => r.PlantGrade != null && filter.Values.Contains(r.PlantGrade));
                        break;
                    case "Specification":
                        queryable = queryable.Where(r => r.Specification != null && filter.Values.Contains(r.Specification));
                        break;
                    case "TagNo":
                        queryable = queryable.Where(r => r.TagNo != null && filter.Values.Contains(r.TagNo));
                        break;
                    case "EquipmentName":
                        queryable = queryable.Where(r => r.EquipmentName != null && filter.Values.Contains(r.EquipmentName));
                        break;
                    case "WorkOrderNo":
                        queryable = queryable.Where(r => filter.Values.Contains(r.ProductionBatch.WorkOrderNo));
                        break;
                    case "SalesOrderNo":
                        queryable = queryable.Where(r => filter.Values.Contains(r.ProductionBatch.SalesOrderNo));
                        break;
                    case "FurnaceNo":
                        queryable = queryable.Where(r => r.ProductionBatch.SourceHeatNo != null && filter.Values.Contains(r.ProductionBatch.SourceHeatNo));
                        break;
                    case "SourceUnit":
                        queryable = queryable.Where(r => r.SourceUnit != null && filter.Values.Contains(r.SourceUnit));
                        break;
                    case "ProcessName":
                        queryable = queryable.Where(r => r.ProcessName != null && filter.Values.Contains(r.ProcessName));
                        break;
                    case "ManufacturingItem":
                    {
                        // 制造物品（2026-12-06）：仅「成检」生产模式行有意义，非成检行一律不参与筛选
                        var matchItems = new List<OrderMatch>();
                        foreach (var v in filter.Values)
                        {
                            if (Enum.TryParse<OrderMatch>(v, true, out var m)) matchItems.Add(m);
                        }
                        if (matchItems.Count == 0)
                        {
                            queryable = queryable.Where(r => false);
                        }
                        else
                        {
                            queryable = queryable.Where(r =>
                                (r.ProcessName == null || r.ProcessName == "" || r.ProcessName == ProcessKeys.AdditionalFinalInspection)
                                && matchItems.Contains(r.ProductionBatch.ManufacturingItem));
                        }
                        break;
                    }
                    default:
                        remainingFilters.Add(filter);
                        break;
                }
            }
            query.Filters = remainingFilters;
        }

        return queryable.ApplyFilters(query.Filters);
    }

    public async Task<PagedResult<QualityInspectionRecordDto>> GetAllAsync(QueryParams query)
    {
        var queryable = ApplyListQueryFilters(_context.QualityInspectionRecords.AsNoTracking().AsQueryable(), query);
        var totalCount = await queryable.CountAsync();

        queryable = ApplySorting(queryable, query.SortBy ?? "inspectiondate", query.IsDescending);

        // 先查询实体（含 ProductionBatch），再在内存中映射 DTO
        // 附件为集合 Include，与分页同查询会放大行数 → 拆分查询
        queryable = queryable.Include(r => r.ProductionBatch).Include(r => r.Attachments).AsSplitQuery();

        var entities = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .ToListAsync();

        var items = entities.Select(r =>
        {
            var pb = r.ProductionBatch;
            return new QualityInspectionRecordDto
            {
                Id = r.Id,
                SectionName = r.SectionName,
                SequenceNumber = r.SequenceNumber,
                ManufacturingSpec = r.ManufacturingSpec,
                ProductStatus = r.ProductStatus,
                ManufacturingItem = pb?.ManufacturingItem,
                InspectionDate = r.InspectionDate,
                ProcessGroupId = r.ProcessGroupId,
                ProcessName = r.ProcessName,
                ProductionBatchNo = r.ProductionBatchNo ?? "",
                ProductionBatchId = r.ProductionBatchId,
                TagNo = r.TagNo,
                WorkOrderNo = pb?.WorkOrderNo,
                SalesOrderNo = pb?.SalesOrderNo,
                SourceUnit = r.SourceUnit,
                FurnaceNo = pb?.SourceHeatNo,
                PlantGrade = r.PlantGrade,
                Specification = r.Specification,
                IsFixedLength = r.IsFixedLength,
                FixedLength = r.FixedLength,
                Shift = r.Shift,
                EquipmentName = r.EquipmentName,
                Inspector = r.Inspector,
                Quantity = r.Quantity,
                Weight = r.Weight,
                QualifiedQuantity = r.QualifiedQuantity,
                ConcessionQuantity = r.ConcessionQuantity,
                ConcessionDescription = r.ConcessionDescription,
                DefectTotalQuantity = r.DefectTotalQuantity,
                DefectDescription = r.DefectDescription,
                Remark = r.Remark,
                OuterDiameterRange = r.OuterDiameterRange,
                WallThicknessRange = r.WallThicknessRange,
                Pressure = r.Pressure,
                HoldTime = r.HoldTime,
                DataSource = r.DataSource,
                AttachmentCount = r.Attachments.Count,
                CreatedTime = r.CreatedTime,
                UpdatedTime = r.UpdatedTime
            };
        }).ToList();

        return new PagedResult<QualityInspectionRecordDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 实时健康汇总（按当前筛选条件统计「未关联生产模式」的生产批号）
    /// </summary>
    public async Task<QualityInspectionRecordHealthSummaryDto> GetHealthSummaryAsync(QueryParams query)
    {
        var queryable = ApplyListQueryFilters(_context.QualityInspectionRecords.AsNoTracking().AsQueryable(), query);

        var raw = await queryable
            .Select(r => new { r.ProductionBatchId, r.ProcessGroupId, r.ProductionBatchNo })
            .ToListAsync();
        if (raw.Count == 0)
            return new QualityInspectionRecordHealthSummaryDto { TotalCount = 0 };

        var batchIds = raw.Select(r => r.ProductionBatchId).Distinct().ToList();
        var pgIds = (await _context.ProcessGroups
                .AsNoTracking()
                .Where(pg => batchIds.Contains(pg.ProductionBatchId))
                .Select(pg => pg.Id)
                .ToListAsync())
            .ToHashSet();

        // 记录未挂生产模式行，或该行已不存在 → 未关联生产模式
        var missingModeBatchNos = raw
            .Where(r => !r.ProcessGroupId.HasValue || !pgIds.Contains(r.ProcessGroupId.Value))
            .Select(r => r.ProductionBatchNo ?? "")
            .ToList();

        return new QualityInspectionRecordHealthSummaryDto
        {
            TotalCount = raw.Count,
            MissingProcessModeBatchNos = missingModeBatchNos
        };
    }

    /// <summary>
    /// 解析生产模式行（2026-10-18 起为成检记录唯一归属）
    /// 成检类型由生产模式名称推导，不落库。
    /// </summary>
    private async Task<(int ProcessGroupId, string ProcessName)> ResolveProcessModeAsync(
        int productionBatchId, int processGroupId)
    {
        var pg = await _context.ProcessGroups
            .AsNoTracking()
            .Where(p => p.Id == processGroupId && p.ProductionBatchId == productionBatchId)
            .Select(p => new { p.Id, p.ProcessName })
            .FirstOrDefaultAsync();

        if (pg == null)
            throw new BusinessException($"生产模式行不存在或不属于该批次 (Id={processGroupId})");

        return (pg.Id, pg.ProcessName);
    }

    public async Task<QualityInspectionRecordDto> CreateAsync(CreateQualityInspectionRecordRequest request)
    {
        // 如果ProductionBatchId为0，尝试根据ProductionBatchNo解析
        if (request.ProductionBatchId == 0 || request.ProductionBatchId == default)
        {
            var batch = await _context.ProductionBatches
                .AsNoTracking()
                .Where(b => b.ProductionBatchNo == request.ProductionBatchNo)
                .Select(b => new { b.Id })
                .FirstOrDefaultAsync();

            if (batch != null)
                request.ProductionBatchId = batch.Id;
        }

        // 解析批次获取工单号等信息
        var prodBatch = await _context.ProductionBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == request.ProductionBatchId);

        // 生产模式解析：落在非「成检」模式行即过程检验（任意检验项同理），必须显式指定生产模式；
        // 成品检验可指定（仅「成检」行 → 正式成检），不指定时优先「成检」行
        int? processGroupId = null;
        string? processName = null;
        var processGroups = new List<ProcessGroup>();
        var isProcessInspection = false;
        if (prodBatch != null)
        {
            processGroups = await _context.ProcessGroups
                .AsNoTracking()
                .Where(pg => pg.ProductionBatchId == prodBatch.Id)
                .OrderBy(pg => pg.SequenceNumber)
                .ThenBy(pg => pg.Id)
                .ToListAsync();
            if (processGroups.Count == 0)
                throw new BusinessException($"批次 {request.ProductionBatchNo} 无生产模式，不能提交检验记录");

            if (request.ProcessGroupId.HasValue && request.ProcessGroupId.Value > 0)
            {
                var mode = await ResolveProcessModeAsync(prodBatch.Id, request.ProcessGroupId.Value);
                processGroupId = mode.ProcessGroupId;
                processName = mode.ProcessName;
            }
            else
            {
                // 未指定时优先「成检」行（落成检模式 = 成品检验）；
                // 无「成检」行 → 落到任何行都是过程检验，必须显式指定生产模式
                var chosen = processGroups.FirstOrDefault(pg => InspectionModeHelper.IsFinalInspectionMode(pg.ProcessName))
                    ?? throw new BusinessException("未指定生产模式，且该批次无「成检」生产模式：过程检验必须指定生产模式");
                processGroupId = chosen.Id;
                processName = chosen.ProcessName;
            }

            isProcessInspection = IsProcessInspectionRecord(processName);
        }
        else
        {
            // 2026-11-06：批号不存在一律硬阻断（原先仅「表检」工段提示，其它工段会静默建出孤儿记录）
            throw new BusinessException($"生产批号 {request.ProductionBatchNo} 不存在");
        }

        // 工段类型守卫（2026-12-14 P0）：检验记录只收「3检验 / 4检验备用」类工段；
        // 生产工段（1生产/2生产备用）在「报工」登记，包装入库（5类）在对应模块登记。
        {
            var categoryKey = InspectionItemDefs.ToSectionKey(SectionKeys.ToKey(request.SectionName) ?? request.SectionName) ?? request.SectionName;
            if (!SectionCategoryHelper.IsInspectionSection(categoryKey, null))
                throw new BusinessException($"工段「{SectionKeys.ToChinese(request.SectionName)}」不属于检验工段（3检验/4检验备用），请在对应模块登记，不能作为检验记录提交");
        }

        // 生产模式必须包含当前检验项（2026-12-15）：与扫码端「生产模式不含该检验项不能报工」同口径，
        // 过程检验与成品检验一律限定（含未指定生产模式时回退到的「成检」行）。
        {
            var selectedMode = processGroupId.HasValue
                ? processGroups.FirstOrDefault(pg => pg.Id == processGroupId.Value)
                : null;
            if (selectedMode != null && !ModeContainsInspectionItem(selectedMode, request.SectionName))
            {
                var processNameMap = await _processDefService.GetProcessNameMapAsync();
                throw new BusinessException(BuildModeMissingInspectionItemMessage(processName, request.SectionName, processNameMap));
            }
        }

        // 过程检验：制造规格未填时按所选生产模式自动带出
        if (isProcessInspection && string.IsNullOrWhiteSpace(request.ManufacturingSpec) && processGroupId.HasValue)
            request.ManufacturingSpec = processGroups.FirstOrDefault(pg => pg.Id == processGroupId.Value)?.ManufacturingSpec;

        // 检验支数强制必填（2026-12-14 用户拍板）
        if (!request.Quantity.HasValue)
            throw new BusinessException("检验支数不能为空");

        // ===== 记录类型分支校验 =====
        // 执行序号：一律取当前生产模式中该工段/检验项的步骤号（检验项已与生产工段并级，
        // 与报工侧、DataFixService 修复口径一致）；生产模式行无该列时回退前端值，再回退 0
        var processSequenceNumber = request.SequenceNumber ?? 0;
        if (processGroupId.HasValue)
        {
            var sequenceGroup = processGroups.FirstOrDefault(p => p.Id == processGroupId.Value);
            processSequenceNumber = sequenceGroup?.GetSectionSequence(request.SectionName) ?? request.SequenceNumber ?? 0;
        }

        string? productStatus = null;
        // 制造规格（实体快照）：过程检验已在上面按生产模式自动带出；成品检验取所选生产模式的制造规格
        string? effectiveManufacturingSpec = request.ManufacturingSpec;

        if (isProcessInspection)
        {
            if (string.IsNullOrWhiteSpace(request.ManufacturingSpec))
                throw new BusinessException("制造规格不能为空");

            // 重复校验：同批次 + 同生产模式 + 同工段
            // 2026-11-02：存量记录可能存老枚举名（VisualInspection）→ 归一为工段 Key 后比较，
            // 否则同一「表检」工段的新旧写法会各存一条（ToSectionKey 不能进 SQL，故先取同组记录的工段名再内存比对）
            var requestSectionKey = InspectionItemDefs.ToSectionKey(request.SectionName);
            var sameGroupSections = await _context.QualityInspectionRecords
                .Where(r => r.ProductionBatchId == prodBatch!.Id
                    && r.ProcessGroupId == processGroupId)
                .Select(r => r.SectionName)
                .ToListAsync();
            if (sameGroupSections.Any(s => string.Equals(
                    InspectionItemDefs.ToSectionKey(s), requestSectionKey, StringComparison.OrdinalIgnoreCase)))
                throw new BusinessException($"工段「{SectionKeys.ToChinese(request.SectionName)}」在该批次该生产模式中已存在过程检验记录，不能重复创建");

            // 前置工段校验：冷轧类 →「冷轧」、冷拔类 →「冷拔」。
            // 委外区间覆盖到该工段同样视为已执行（与报工侧前置判定同口径）。
            var sectionPrereqMap = await _processDefService.GetSectionPrerequisiteMapAsync();
            var pgKey = ProcessKeys.ToKey(processName) ?? processName;
            if (!string.IsNullOrEmpty(pgKey) && sectionPrereqMap.TryGetValue(pgKey!, out var requiredSection)
                && (string.Equals(requiredSection, SectionKeys.ColdRolling, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(requiredSection, SectionKeys.ColdDraw, StringComparison.OrdinalIgnoreCase)))
            {
                var hasPrerequisite = await _context.ProductionRecords.AnyAsync(r =>
                    r.ProductionBatchId == prodBatch!.Id
                    && r.ProcessGroupId == processGroupId
                    && r.SectionName == requiredSection);

                if (!hasPrerequisite)
                {
                    var batchOutsources = await _context.SectionOutsources
                        .AsNoTracking()
                        .Where(o => o.ProductionBatchId == prodBatch!.Id)
                        .ToListAsync();
                    var rangeMap = processGroups.BuildGlobalSectionSequenceMap();
                    hasPrerequisite = batchOutsources.Any(o => rangeMap.EnumerateSectionRange(
                            o.ProcessGroupId, o.SectionName,
                            o.EndProcessGroupId > 0 ? o.EndProcessGroupId : o.ProcessGroupId,
                            string.IsNullOrEmpty(o.EndSectionName) ? o.SectionName : o.EndSectionName)
                        .Any(k => k.ProcessGroupId == processGroupId
                            && string.Equals(k.SectionKey, requiredSection, StringComparison.OrdinalIgnoreCase)));
                }

                if (!hasPrerequisite)
                {
                    var processNameMap = await _processDefService.GetProcessNameMapAsync();
                    throw new BusinessException(
                        $"工序「{ProcessDisplayText(processName, processNameMap)}」必须首先存在「{SectionKeys.ToChinese(requiredSection)}」生产记录，才能进行过程检验");
                }
            }

            // 支数平衡 + 让步支数（2026-12-14 抽取公共单行校验）
            if (CheckQuantityBalance(request.Quantity, request.QualifiedQuantity, request.DefectTotalQuantity) is { } balanceErr)
                throw new BusinessException(balanceErr);
            if (CheckConcessionQuantity(request.ConcessionQuantity, request.QualifiedQuantity) is { } concessionErr)
                throw new BusinessException(concessionErr);

        }
        else
        {
            // 生产模式顺序校验（2026-12-14 用户拍板，模式级）：
            // 成检模式之前（按批次内顺序）的每个生产模式都必须「已执行」——
            // 该模式任一工段有生产记录 / 有检验记录（含过程检）/ 被委外区间覆盖。
            // 不要求整模式完工，只要求该模式已开始，防止「跳生产模式」直接做成品检验。
            // 只把「严格更小序号」视为前序：并列号（异常存量）按同一道处理，不互相前置
            var finalGroup = processGroups.FirstOrDefault(p => p.Id == processGroupId!.Value);
            var priorGroups = finalGroup == null
                ? new List<ProcessGroup>()
                : processGroups
                    .Where(p => p.SequenceNumber < finalGroup.SequenceNumber)
                    .OrderBy(p => p.SequenceNumber).ThenBy(p => p.Id)
                    .ToList();
            if (priorGroups.Count > 0)
            {
                var executedPgIds = (await _context.ProductionRecords
                        .AsNoTracking()
                        .Where(r => r.ProductionBatchId == prodBatch.Id)
                        .Select(r => r.ProcessGroupId)
                        .Distinct()
                        .ToListAsync())
                    .ToHashSet();

                executedPgIds.UnionWith(await _context.QualityInspectionRecords
                    .AsNoTracking()
                    .Where(r => r.ProductionBatchId == prodBatch.Id && r.ProcessGroupId != null)
                    .Select(r => r.ProcessGroupId!.Value)
                    .Distinct()
                    .ToListAsync());

                var batchOutsources = await _context.SectionOutsources
                    .AsNoTracking()
                    .Where(o => o.ProductionBatchId == prodBatch.Id)
                    .ToListAsync();
                var rangeMap = processGroups.BuildGlobalSectionSequenceMap();
                foreach (var o in batchOutsources)
                {
                    foreach (var k in rangeMap.EnumerateSectionRange(
                                 o.ProcessGroupId, o.SectionName,
                                 o.EndProcessGroupId > 0 ? o.EndProcessGroupId : o.ProcessGroupId,
                                 string.IsNullOrEmpty(o.EndSectionName) ? o.SectionName : o.EndSectionName))
                        executedPgIds.Add(k.ProcessGroupId);
                }

                var processNameMap = await _processDefService.GetProcessNameMapAsync();
                var missing = priorGroups
                    .Where(pg => !executedPgIds.Contains(pg.Id))
                    .Select(pg => $"第{pg.SequenceNumber}道「{ProcessDisplayText(pg.ProcessName, processNameMap)}」")
                    .ToList();
                if (missing.Count > 0)
                    throw new BusinessException(
                        $"生产模式{string.Join("、", missing)}尚未执行，不能提交成品检验记录；请先完成该模式报工、过程检验或委外登记");
            }

            // 支数平衡 + 让步支数（2026-12-14 抽取公共单行校验，与过程检/批量/更新同口径）
            if (CheckQuantityBalance(request.Quantity, request.QualifiedQuantity, request.DefectTotalQuantity) is { } finalBalanceErr)
                throw new BusinessException(finalBalanceErr);
            if (CheckConcessionQuantity(request.ConcessionQuantity, request.QualifiedQuantity) is { } finalConcessionErr)
                throw new BusinessException(finalConcessionErr);

            // 唯一性（2026-12-14 P1）：同批次 + 同日期 + 同检验项目 + 同操作人 + 同定尺长度 视为重复
            // （与批量创建同口径；定尺长度仅在「定尺=是」时参与，归一后串比较；检验员为空交由后续必填校验拦截）
            if (!string.IsNullOrWhiteSpace(request.Inspector))
            {
                var finalSectionKey = InspectionItemDefs.ToSectionKey(request.SectionName);
                var finalFixedLength = request.IsFixedLength ? NormalizeFixedLength(request.FixedLength) : null;
                var finalDate = request.InspectionDate.Date;
                var finalCandidates = await _context.QualityInspectionRecords
                    .AsNoTracking()
                    .Where(r => r.ProductionBatchId == prodBatch.Id)
                    .Select(r => new
                    {
                        r.ProcessName,
                        r.SectionName,
                        r.Inspector,
                        r.IsFixedLength,
                        r.FixedLength,
                        r.InspectionDate
                    })
                    .ToListAsync();
                var finalDup = finalCandidates.Any(r =>
                    r.InspectionDate.Date == finalDate &&
                    !IsProcessInspectionRecord(r.ProcessName) &&
                    string.Equals(InspectionItemDefs.ToSectionKey(r.SectionName), finalSectionKey, StringComparison.OrdinalIgnoreCase) &&
                    r.Inspector == request.Inspector &&
                    string.Equals(
                        r.IsFixedLength ? NormalizeFixedLength(r.FixedLength) : null,
                        finalFixedLength, StringComparison.Ordinal));
                if (finalDup)
                    throw new BusinessException("该批次已存在相同日期/检验项目/操作人/定尺长度的检验记录，不能重复创建");
            }
        }

        // 定尺长度校验（2026-12-07 改为只认工单）：
        // 「定尺」= 是 → 定尺长度必填（过程检 / 成检一律生效）；仅成检做归属工单校验；
        // 「定尺」= 否 → 不校验，写入侧清空定尺长度。
        if (request.IsFixedLength)
        {
            HashSet<decimal> workOrderLengths = new();
            if (!isProcessInspection && !string.IsNullOrWhiteSpace(prodBatch.WorkOrderNo))
                workOrderLengths = await _fixedLengthWorkOrderService
                    .GetLengthsByWorkOrderNoAsync(prodBatch.WorkOrderNo);

            var fixedLengthError = CheckFixedLength(
                prodBatch.WorkOrderNo,
                isFixedLength: true, request.FixedLength,
                workOrderLengths, !isProcessInspection);
            if (fixedLengthError != null)
                throw new BusinessException(fixedLengthError);
        }

        // 检验重量不能大于批次现有效原料重量（2026-11-06：上提为过程检/成检两分支共用）
        if (CheckInspectionWeight(request.Weight, prodBatch.CurrentValidWeight ?? prodBatch.InputWeight) is { } weightErr)
            throw new BusinessException(weightErr);

        // 成品检验：制造规格取所选生产模式的制造规格（2026-11-03：原先仅过程检验冗余，成检行两列恒空）
        if (!isProcessInspection)
            effectiveManufacturingSpec ??= processGroups.FirstOrDefault(pg => pg.Id == processGroupId)?.ManufacturingSpec;

        // 产类（荒管/在制/成品）统一由生产模式推导：
        // 过程检验按中间规格判定；成品检验制造规格 == 批次成品规格 → 判为「成品」
        if (prodBatch != null)
        {
            productStatus = ProductStatusHelper.Calculate(
                processName!, effectiveManufacturingSpec, prodBatch.ManufacturingItem,
                processGroups, prodBatch.Specification);
        }

        // 单支重（2026-12-14 按所选生产模式）：成检=成品单支重；
        // 非成检=断切/定尺/流转锚点单支重×(1−损耗率)，无锚点回落本道次做完后理论重量÷本道次支数。
        // 锚点需已落库生产记录/称重/过程检记录，仅非成检行加载（成检不参与）。
        var batchRecords = Array.Empty<ProductionRecord>();
        var batchWeighings = Array.Empty<BatchWeighing>();
        var batchInspections = Array.Empty<QualityInspectionRecord>();
        if (isProcessInspection && processGroupId.HasValue && prodBatch != null)
        {
            batchRecords = (await _context.ProductionRecords
                .AsNoTracking()
                .Where(r => r.ProductionBatchId == prodBatch.Id)
                .ToListAsync()).ToArray();
            batchWeighings = (await _context.BatchWeighings
                .AsNoTracking()
                .Where(w => w.ProductionBatchId == prodBatch.Id)
                .ToListAsync()).ToArray();
            batchInspections = (await _context.QualityInspectionRecords
                .AsNoTracking()
                .Where(q => q.ProductionBatchId == prodBatch.Id)
                .ToListAsync()).ToArray();
        }

        var unitWeight = await ResolveSectionUnitWeightAsync(
            prodBatch,
            processGroups,
            batchRecords,
            batchWeighings,
            processGroupId,
            processName,
            batchInspections);

        // 检验员必填（2026-11-06）：原「空值直接通过」会让记录没有责任人
        if (string.IsNullOrWhiteSpace(request.Inspector))
            throw new BusinessException("检验员不能为空");

        // 操作人实名校验
        await _operatorNameValidator.EnsureValidOrThrowAsync(request.Inspector);

        var entity = new QualityInspectionRecord
        {
            SectionName = request.SectionName,
            SequenceNumber = processSequenceNumber,
            ManufacturingSpec = effectiveManufacturingSpec,
            ProductStatus = productStatus,
            InspectionDate = request.InspectionDate,
            ProductionBatchNo = request.ProductionBatchNo,
            ProductionBatchId = request.ProductionBatchId,
            TagNo = prodBatch?.TagNo,
            PlantGrade = prodBatch?.PlantGrade,
            SourceUnit = prodBatch?.SourceName,
            Specification = prodBatch?.Specification,
            ProcessGroupId = processGroupId,
            ProcessName = processName,
            IsFixedLength = request.IsFixedLength,
            FixedLength = request.IsFixedLength ? NormalizeFixedLength(request.FixedLength) : null,
            Shift = request.Shift ?? ShiftHelper.GetShiftByTime(),
            EquipmentName = request.EquipmentName,
            Inspector = request.Inspector,
            Quantity = request.Quantity ?? 0,
            // 重量兜底（2026-12-14）：成检/非成检统一「本道次单支重 × 检验支数」
            Weight = request.Weight ?? (unitWeight.HasValue && request.Quantity.HasValue
                ? WeightRoundingHelper.Round(unitWeight.Value * request.Quantity.Value)
                : 0m),
            QualifiedQuantity = request.QualifiedQuantity ?? 0,
            ConcessionQuantity = request.ConcessionQuantity ?? 0,
            ConcessionDescription = request.ConcessionDescription,
            DefectTotalQuantity = request.DefectTotalQuantity ?? 0,
            DefectDescription = request.DefectDescription,
            Remark = request.Remark,
            OuterDiameterRange = request.OuterDiameterRange,
            WallThicknessRange = request.WallThicknessRange,
            Pressure = request.Pressure,
            HoldTime = request.HoldTime,
            DataSource = request.DataSource ?? "MANUAL"
        };

        _context.QualityInspectionRecords.Add(entity);
        await _context.SaveChangesAsync();

        // 操作日志：实体自带检验员字段，创建不记录，仅记录变更/删除

        // 正式成检（表检项目 + 正式类型 + 定尺长度有值，参与定尺联通视图聚合）→ 主动失效其列表缓存（2026-09-08）
        if (string.Equals(entity.SectionName, nameof(SectionKeys.Inspection), StringComparison.OrdinalIgnoreCase)
            && InspectionModeHelper.IsFinalInspectionMode(entity.ProcessName)
            && !string.IsNullOrWhiteSpace(entity.FixedLength))
            _fixedLengthWorkOrderService.InvalidateCaches();

        await _context.Entry(entity).Reference(e => e.ProductionBatch).LoadAsync();

        // 统一刷新批次跟踪字段（内部已含工单执行摘要刷新）
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(entity.ProductionBatchId);

        return new QualityInspectionRecordDto
        {
            Id = entity.Id,
            SectionName = entity.SectionName,
            SequenceNumber = entity.SequenceNumber,
            ManufacturingSpec = entity.ManufacturingSpec,
            ProductStatus = entity.ProductStatus,
            ManufacturingItem = entity.ProductionBatch?.ManufacturingItem,
            InspectionDate = entity.InspectionDate,
            ProductionBatchNo = entity.ProductionBatchNo ?? "",
            ProductionBatchId = entity.ProductionBatchId,
            TagNo = entity.TagNo,
            WorkOrderNo = entity.ProductionBatch?.WorkOrderNo,
            SalesOrderNo = entity.ProductionBatch?.SalesOrderNo,
            SourceUnit = entity.SourceUnit,
            FurnaceNo = entity.ProductionBatch?.SourceHeatNo,
            PlantGrade = entity.PlantGrade,
            Specification = entity.Specification,
            IsFixedLength = entity.IsFixedLength,
            FixedLength = entity.FixedLength,
            Shift = entity.Shift,
            EquipmentName = entity.EquipmentName,
            Inspector = entity.Inspector,
            Quantity = entity.Quantity,
            Weight = entity.Weight,
            QualifiedQuantity = entity.QualifiedQuantity,
            ConcessionQuantity = entity.ConcessionQuantity,
            ConcessionDescription = entity.ConcessionDescription,
            DefectTotalQuantity = entity.DefectTotalQuantity,
            DefectDescription = entity.DefectDescription,
            Remark = entity.Remark,
            ProcessGroupId = entity.ProcessGroupId,
            ProcessName = entity.ProcessName,
            OuterDiameterRange = entity.OuterDiameterRange,
            WallThicknessRange = entity.WallThicknessRange,
            Pressure = entity.Pressure,
            HoldTime = entity.HoldTime,
            DataSource = entity.DataSource,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime
        };
    }

    public async Task<QualityInspectionRecordDto> UpdateAsync(int id, UpdateQualityInspectionRecordRequest request)
    {
        var entity = await _context.QualityInspectionRecords.FindAsync(id)
            ?? throw new BusinessException($"检验记录不存在(Id={id})");

        // 合并值：前端传了就用新值，否则保留原值（与下方 ?? 赋值逻辑一致）
        var qty = request.Quantity ?? entity.Quantity;
        var qualifiedQty = request.QualifiedQuantity ?? entity.QualifiedQuantity;
        var defectTotalQty = request.DefectTotalQuantity ?? entity.DefectTotalQuantity;

        // 检验支数强制必填（2026-12-14 用户拍板）
        if (!qty.HasValue)
            throw new BusinessException("检验支数不能为空");

        // ① 支数平衡 + 让步支数（2026-12-14 抽取公共单行校验）
        if (CheckQuantityBalance(qty, qualifiedQty, defectTotalQty) is { } balanceErr)
            throw new BusinessException(balanceErr);
        var concessionQty = request.ConcessionQuantity ?? entity.ConcessionQuantity;
        if (CheckConcessionQuantity(concessionQty, qualifiedQty) is { } concessionErr)
            throw new BusinessException(concessionErr);

        // ② 批次信息
        var batchInfo = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => b.Id == entity.ProductionBatchId)
            .Select(b => new
            {
                b.WorkOrderNo, b.SalesOrderNo, b.CurrentValidWeight, b.InputWeight,
                b.LengthStatus, b.TheoreticalOutputQty
            })
            .FirstOrDefaultAsync();

        // 生产模式（2026-10-18 起唯一归属）：传了则解析；不传保留原值。
        // ⚠️ 合并后必须排在「记录类型判定」之前：过程/成品检验只由生效生产模式决定（2026-11-03）
        int? processGroupId = entity.ProcessGroupId;
        string? processName = entity.ProcessName;
        if (request.ProcessGroupId.HasValue)
        {
            var mode = await ResolveProcessModeAsync(entity.ProductionBatchId, request.ProcessGroupId.Value);
            processGroupId = mode.ProcessGroupId;
            processName = mode.ProcessName;
        }
        // 存量 ProcessName 为空时按已归属的生产模式反查补全（2026-12-14 P1）：
        // 否则空值被判为「非过程检」→ 误当成成品检验，套用成检口径校验/判重。
        if (string.IsNullOrWhiteSpace(processName) && processGroupId.HasValue)
        {
            processName = await _context.ProcessGroups
                .AsNoTracking()
                .Where(p => p.Id == processGroupId.Value && p.ProductionBatchId == entity.ProductionBatchId)
                .Select(p => p.ProcessName)
                .FirstOrDefaultAsync();
        }
        var isProcessInspection = IsProcessInspectionRecord(processName);

        // 生产模式必须包含当前检验项（2026-12-15）：过程检验与成品检验一律硬校验，旧错配记录更新时同样拦截
        if (processGroupId.HasValue)
        {
            var selectedMode = await _context.ProcessGroups
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == processGroupId.Value && p.ProductionBatchId == entity.ProductionBatchId);
            if (selectedMode != null && !ModeContainsInspectionItem(selectedMode, entity.SectionName))
            {
                var processNameMap = await _processDefService.GetProcessNameMapAsync();
                throw new BusinessException(BuildModeMissingInspectionItemMessage(processName, entity.SectionName, processNameMap));
            }
        }

        // ③ 检验重量不能大于批次现有效原料重量（过程检/成检同口径）
        if (batchInfo != null
            && CheckInspectionWeight(request.Weight, batchInfo.CurrentValidWeight ?? batchInfo.InputWeight) is { } weightErr)
            throw new BusinessException(weightErr);

        // ④ 定尺长度校验（2026-12-07 改为只认工单，与新建 / 批量新建同口径）：
        //    「定尺」= 是 → 定尺长度必填（过程检 / 成检一律生效）；仅成检做归属工单校验；
        //    「定尺」= 否 → 不校验，定尺长度落空。
        //    存量值先归一（容忍历史 "6000mm"），避免编辑旧记录时被格式校验卡住；新传值原样送校验以照实报格式错误。
        var isFixedLength = request.IsFixedLength ?? entity.IsFixedLength;
        var fixedLengthValue = request.FixedLength != null
            ? request.FixedLength
            : NormalizeFixedLength(entity.FixedLength);
        if (isFixedLength)
        {
            HashSet<decimal> workOrderLengths = new();
            if (!isProcessInspection && !string.IsNullOrWhiteSpace(batchInfo?.WorkOrderNo))
                workOrderLengths = await _fixedLengthWorkOrderService
                    .GetLengthsByWorkOrderNoAsync(batchInfo.WorkOrderNo);

            var fixedLengthError = CheckFixedLength(
                batchInfo?.WorkOrderNo,
                isFixedLength: true, fixedLengthValue,
                workOrderLengths, !isProcessInspection);
            if (fixedLengthError != null)
                throw new BusinessException(fixedLengthError);
        }

        // ④b 唯一性校验（2026-12-14 P0）：编辑路径补齐重复判定（排除自身），
        //    口径与新建/批量新建一致：过程检=同批次+同生产模式+同工段；成检=同批次+同日期+同检验项目+同操作人+同定尺长度。
        var effectiveInspector = request.Inspector ?? entity.Inspector;
        var updateSectionKey = InspectionItemDefs.ToSectionKey(entity.SectionName);
        var updateFixedLength = isFixedLength ? NormalizeFixedLength(fixedLengthValue) : null;
        var siblingRecords = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Where(r => r.ProductionBatchId == entity.ProductionBatchId && r.Id != entity.Id)
            .Select(r => new
            {
                r.ProcessGroupId,
                r.ProcessName,
                r.SectionName,
                r.InspectionDate,
                r.Inspector,
                r.IsFixedLength,
                r.FixedLength
            })
            .ToListAsync();

        if (isProcessInspection)
        {
            if (processGroupId.HasValue && siblingRecords.Any(r =>
                r.ProcessGroupId == processGroupId.Value &&
                string.Equals(InspectionItemDefs.ToSectionKey(r.SectionName), updateSectionKey, StringComparison.OrdinalIgnoreCase)))
                throw new BusinessException($"工段「{SectionKeys.ToChinese(entity.SectionName)}」在该批次该生产模式中已存在过程检验记录，不能重复保存");
        }
        else
        {
            var duplicated = siblingRecords.Any(r =>
                !IsProcessInspectionRecord(r.ProcessName) &&
                r.InspectionDate.Date == request.InspectionDate.Date &&
                string.Equals(InspectionItemDefs.ToSectionKey(r.SectionName), updateSectionKey, StringComparison.OrdinalIgnoreCase) &&
                r.Inspector == effectiveInspector &&
                string.Equals(
                    r.IsFixedLength ? NormalizeFixedLength(r.FixedLength) : null,
                    updateFixedLength, StringComparison.Ordinal));
            if (duplicated)
                throw new BusinessException("该批次已存在相同日期/检验项目/操作人/定尺长度的检验记录，不能重复保存");
        }

        // 变更检测基准值（覆写前捕获）
        var oldInspectionDate = entity.InspectionDate;
        var oldProcessName = entity.ProcessName;
        var oldInspector = entity.Inspector;
        var oldQuantity = entity.Quantity;
        var oldWeight = entity.Weight;
        var oldQualifiedQuantity = entity.QualifiedQuantity;
        var oldConcessionQuantity = entity.ConcessionQuantity;
        var oldDefectTotalQuantity = entity.DefectTotalQuantity;
        var oldRemark = entity.Remark;
        var oldFixedLength = entity.FixedLength;
        var oldEquipmentName = entity.EquipmentName;

        entity.InspectionDate = request.InspectionDate;
        entity.ProcessGroupId = processGroupId;
        entity.ProcessName = processName;
        entity.IsFixedLength = isFixedLength;
        entity.FixedLength = isFixedLength ? NormalizeFixedLength(fixedLengthValue) : null;
        entity.Shift = request.Shift ?? entity.Shift;
        entity.EquipmentName = request.EquipmentName ?? entity.EquipmentName;
        // 检验员必填（2026-11-06）：显式传空白即拒绝；不传（null）表示保留原值
        if (request.Inspector != null && string.IsNullOrWhiteSpace(request.Inspector))
            throw new BusinessException("检验员不能为空");

        // 操作人实名校验（仅校验新传入值，非空才校验）
        await _operatorNameValidator.EnsureValidOrThrowAsync(request.Inspector);
        entity.Inspector = request.Inspector ?? entity.Inspector;
        entity.Quantity = request.Quantity ?? entity.Quantity;
        entity.Weight = request.Weight ?? entity.Weight;
        entity.QualifiedQuantity = request.QualifiedQuantity ?? entity.QualifiedQuantity;
        entity.ConcessionQuantity = request.ConcessionQuantity ?? entity.ConcessionQuantity;
        entity.ConcessionDescription = request.ConcessionDescription ?? entity.ConcessionDescription;
        entity.DefectTotalQuantity = request.DefectTotalQuantity ?? entity.DefectTotalQuantity;
        entity.DefectDescription = request.DefectDescription ?? entity.DefectDescription;
        entity.Remark = request.Remark ?? entity.Remark;
        entity.OuterDiameterRange = request.OuterDiameterRange ?? entity.OuterDiameterRange;
        entity.WallThicknessRange = request.WallThicknessRange ?? entity.WallThicknessRange;
        entity.Pressure = request.Pressure ?? entity.Pressure;
        entity.HoldTime = request.HoldTime ?? entity.HoldTime;

        // 制造规格 + 产类：按批次最新信息重算（2026-11-03：过程/成品统一口径；成品检验取生产模式制造规格）
        {
            var batch = await _context.ProductionBatches
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.Id == entity.ProductionBatchId);
            if (batch != null)
            {
                var batchProcessGroups = await _context.ProcessGroups
                    .Where(pg => pg.ProductionBatchId == entity.ProductionBatchId)
                    .ToListAsync();
                var currentPg = processGroupId.HasValue ? batchProcessGroups.FirstOrDefault(p => p.Id == processGroupId.Value) : null;
                var spec = currentPg?.ManufacturingSpec ?? entity.ManufacturingSpec;
                entity.ManufacturingSpec = spec;
                entity.ProductStatus = ProductStatusHelper.Calculate(
                    processName ?? entity.ProcessName ?? "", spec, batch.ManufacturingItem, batchProcessGroups, batch.Specification);
            }
        }

        await _context.SaveChangesAsync();

        // 操作日志：汇总本次实际变更的字段
        var updateChanges = new List<string>();
        if (oldInspectionDate != entity.InspectionDate)
            updateChanges.Add($"检验日期: {oldInspectionDate:yyyy-MM-dd} → {entity.InspectionDate:yyyy-MM-dd}");
        if (!string.Equals(oldProcessName, entity.ProcessName, StringComparison.Ordinal))
            updateChanges.Add($"生产模式: {oldProcessName} → {entity.ProcessName}");
        if (!string.Equals(oldInspector, entity.Inspector, StringComparison.Ordinal))
            updateChanges.Add($"检验员: {oldInspector} → {entity.Inspector}");
        if (oldQuantity != entity.Quantity)
            updateChanges.Add($"支数: {oldQuantity?.ToString() ?? "-"} → {entity.Quantity?.ToString() ?? "-"}");
        if (oldWeight != entity.Weight)
            updateChanges.Add($"重量: {oldWeight?.ToString("G29") ?? "-"} → {entity.Weight?.ToString("G29") ?? "-"}");
        if (oldQualifiedQuantity != entity.QualifiedQuantity)
            updateChanges.Add($"合格支数: {oldQualifiedQuantity?.ToString() ?? "-"} → {entity.QualifiedQuantity?.ToString() ?? "-"}");
        if (oldConcessionQuantity != entity.ConcessionQuantity)
            updateChanges.Add($"让步支数: {oldConcessionQuantity?.ToString() ?? "-"} → {entity.ConcessionQuantity?.ToString() ?? "-"}");
        if (oldDefectTotalQuantity != entity.DefectTotalQuantity)
            updateChanges.Add($"不合格支数: {oldDefectTotalQuantity?.ToString() ?? "-"} → {entity.DefectTotalQuantity?.ToString() ?? "-"}");
        if (!string.Equals(oldFixedLength, entity.FixedLength, StringComparison.Ordinal))
            updateChanges.Add($"定尺长度: {oldFixedLength} → {entity.FixedLength}");
        if (!string.Equals(oldEquipmentName, entity.EquipmentName, StringComparison.Ordinal))
            updateChanges.Add($"设备: {oldEquipmentName} → {entity.EquipmentName}");
        if (!string.Equals(oldRemark, entity.Remark, StringComparison.Ordinal))
            updateChanges.Add($"备注: {oldRemark} → {entity.Remark}");
        if (updateChanges.Count > 0)
            await LogOperationAsync(entity.Id, "变更",
                $"生产批号={entity.ProductionBatchNo}, 检验项目={SectionKeys.ToChinese(entity.SectionName) ?? entity.SectionName}, " + string.Join("; ", updateChanges),
                entity.ProductionBatchNo);

        // 正式成检变更（表检项目 + 正式类型 + 定尺长度有值，参与定尺联通视图聚合）→ 主动失效其列表缓存（2026-09-08）
        if (string.Equals(entity.SectionName, nameof(SectionKeys.Inspection), StringComparison.OrdinalIgnoreCase)
            && InspectionModeHelper.IsFinalInspectionMode(entity.ProcessName)
            && !string.IsNullOrWhiteSpace(entity.FixedLength))
            _fixedLengthWorkOrderService.InvalidateCaches();

        await _context.Entry(entity).Reference(e => e.ProductionBatch).LoadAsync();

        // 统一刷新批次跟踪字段（内部已含工单执行摘要刷新）
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(entity.ProductionBatchId);

        return new QualityInspectionRecordDto
        {
            Id = entity.Id,
            SectionName = entity.SectionName,
            SequenceNumber = entity.SequenceNumber,
            ManufacturingSpec = entity.ManufacturingSpec,
            ProductStatus = entity.ProductStatus,
            ManufacturingItem = entity.ProductionBatch?.ManufacturingItem,
            InspectionDate = entity.InspectionDate,
            ProductionBatchNo = entity.ProductionBatchNo ?? "",
            ProductionBatchId = entity.ProductionBatchId,
            TagNo = entity.TagNo,
            WorkOrderNo = entity.ProductionBatch?.WorkOrderNo,
            SalesOrderNo = entity.ProductionBatch?.SalesOrderNo,
            SourceUnit = entity.SourceUnit,
            FurnaceNo = entity.ProductionBatch?.SourceHeatNo,
            PlantGrade = entity.PlantGrade,
            Specification = entity.Specification,
            IsFixedLength = entity.IsFixedLength,
            FixedLength = entity.FixedLength,
            Shift = entity.Shift,
            EquipmentName = entity.EquipmentName,
            Inspector = entity.Inspector,
            Quantity = entity.Quantity,
            Weight = entity.Weight,
            QualifiedQuantity = entity.QualifiedQuantity,
            ConcessionQuantity = entity.ConcessionQuantity,
            ConcessionDescription = entity.ConcessionDescription,
            DefectTotalQuantity = entity.DefectTotalQuantity,
            DefectDescription = entity.DefectDescription,
            Remark = entity.Remark,
            ProcessGroupId = entity.ProcessGroupId,
            ProcessName = entity.ProcessName,
            OuterDiameterRange = entity.OuterDiameterRange,
            WallThicknessRange = entity.WallThicknessRange,
            Pressure = entity.Pressure,
            HoldTime = entity.HoldTime,
            DataSource = entity.DataSource,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime
        };
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.QualityInspectionRecords
            .Include(r => r.Attachments)
            .FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new BusinessException("检验记录不存在");

        // 先删磁盘文件（文件不存在则忽略），再删主记录（附件行级联删除）
        foreach (var att in entity.Attachments)
            await _storage.DeleteAsync(att.StoredName);

        var productionBatchId = entity.ProductionBatchId;
        // 正式成检删除（表检项目，参与定尺联通视图聚合）→ 主动失效其列表缓存（2026-09-08）
        var affectsFixedLengthView = string.Equals(entity.SectionName, nameof(SectionKeys.Inspection), StringComparison.OrdinalIgnoreCase)
            && InspectionModeHelper.IsFinalInspectionMode(entity.ProcessName)
            && !string.IsNullOrWhiteSpace(entity.FixedLength);
        _context.QualityInspectionRecords.Remove(entity);
        await _context.SaveChangesAsync();

        await LogOperationAsync(id, "删除",
            $"生产批号={entity.ProductionBatchNo}, 检验项目={SectionKeys.ToChinese(entity.SectionName) ?? entity.SectionName}, 生产模式={entity.ProcessName}, 检验日期={entity.InspectionDate:yyyy-MM-dd}, 检验员={entity.Inspector}, 支数={entity.Quantity}, 重量={entity.Weight?.ToString("G29") ?? "-"}kg",
            entity.ProductionBatchNo);

        if (affectsFixedLengthView)
            _fixedLengthWorkOrderService.InvalidateCaches();

        // 2026-11-03：全部检验记录都参与批次跟踪三源并流，删除后一律重算（内部已含工单执行摘要刷新）
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(productionBatchId);
    }

    public async Task<List<QualityInspectionRecordDto>> BatchCreateAsync(List<CreateQualityInspectionRecordRequest> requests)
    {
        if (requests.Count == 0)
            return new List<QualityInspectionRecordDto>();

        // 生产模式显示名映射（配置表 ProcessDefinitions，校验文案用）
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

        // 预取：各批次所属工单号的定尺长度集合（定尺长度校验用，避免循环内 N+1 查询）
        var fixedLengthSets = new Dictionary<string, HashSet<decimal>>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in batchLookup.Values)
        {
            if (string.IsNullOrWhiteSpace(b.WorkOrderNo)) continue;
            var key = b.WorkOrderNo.Trim();
            if (fixedLengthSets.ContainsKey(key)) continue;
            fixedLengthSets[key] = await _fixedLengthWorkOrderService
                .GetLengthsByWorkOrderNoAsync(b.WorkOrderNo);
        }

        // 预查询：各批次已有的成品检验记录（用于重复校验）
        var allBatchIds = batchLookup.Values.Select(b => b.Id).ToList();
        var existingRecords = await _context.QualityInspectionRecords
            .Where(f => allBatchIds.Contains(f.ProductionBatchId))
            .ToListAsync();
        var existingByBatch = existingRecords
            .GroupBy(f => f.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 预查询：各批次的生产模式行（默认归属行）
        var batchProcessGroups = await _context.ProcessGroups
            .AsNoTracking()
            .Where(p => allBatchIds.Contains(p.ProductionBatchId))
            .OrderBy(p => p.SequenceNumber)
            .ThenBy(p => p.Id)
            .ToListAsync();
        var processGroupsByBatchId = batchProcessGroups
            .GroupBy(p => p.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 预查询：各批次生产记录与轧拉坯称重（2026-12-14，非成检单支重仅用断切/定尺锚点，成检不参与）
        var allProductionRecords = await _context.ProductionRecords
            .AsNoTracking()
            .Where(r => allBatchIds.Contains(r.ProductionBatchId))
            .ToListAsync();
        var productionRecordsByBatchId = allProductionRecords
            .GroupBy(r => r.ProductionBatchId)
            .ToDictionary(g => g.Key, g => (IReadOnlyCollection<ProductionRecord>)g.ToList());
        var allWeighings = await _context.BatchWeighings
            .AsNoTracking()
            .Where(w => allBatchIds.Contains(w.ProductionBatchId))
            .ToListAsync();
        var weighingsByBatchId = allWeighings
            .GroupBy(w => w.ProductionBatchId)
            .ToDictionary(g => g.Key, g => (IReadOnlyCollection<BatchWeighing>)g.ToList());
        // 各批次已有检验记录（2026-12-14 第 5 类锚点：过程检流转支数）——复用上方「已有成品检验记录」查询结果
        var inspectionsByBatchId = existingByBatch.ToDictionary(
            g => g.Key, g => (IReadOnlyCollection<QualityInspectionRecord>)g.Value);

        // 预查询：本次提交指定的生产模式行（2026-10-18 起为成检记录唯一归属）
        var requestedPgIds = requests
            .Where(r => r.ProcessGroupId.HasValue)
            .Select(r => r.ProcessGroupId!.Value)
            .Distinct()
            .ToList();
        var processGroupsById = requestedPgIds.Count == 0
            ? new List<ProcessGroup>()
            : batchProcessGroups.Where(p => requestedPgIds.Contains(p.Id)).ToList();

        // 预查询：前置工段所需生产记录
        var sectionPrereqMap = await _processDefService.GetSectionPrerequisiteMapAsync();
        var prereqSectionKeySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in allProductionRecords.Where(r =>
                     string.Equals(r.SectionName, SectionKeys.ColdRolling, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(r.SectionName, SectionKeys.ColdDraw, StringComparison.OrdinalIgnoreCase)))
            prereqSectionKeySet.Add($"{r.ProductionBatchId}|{r.ProcessGroupId}|{r.SectionName}");

        // 预查询：委外区间（前置工段「委外覆盖算已执行」+ 成检门「模式已执行」共用）
        var allOutsources = await _context.SectionOutsources
            .AsNoTracking()
            .Where(o => allBatchIds.Contains(o.ProductionBatchId))
            .ToListAsync();
        var outsourcesByBatchId = allOutsources
            .GroupBy(o => o.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 已执行证据（生产记录 / 检验记录 / 委外区间覆盖）→ 各批次已执行的生产模式 Id 集合
        var executedPgIdsByBatchId = allProductionRecords
            .GroupBy(r => r.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.ProcessGroupId).ToHashSet());
        foreach (var kv in existingRecords.Where(f => f.ProcessGroupId.HasValue)
                     .GroupBy(f => f.ProductionBatchId))
        {
            if (!executedPgIdsByBatchId.TryGetValue(kv.Key, out var set))
                executedPgIdsByBatchId[kv.Key] = set = new HashSet<int>();
            set.UnionWith(kv.Select(f => f.ProcessGroupId!.Value));
        }
        var outsourcedSectionKeySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in batchProcessGroups.GroupBy(p => p.ProductionBatchId))
        {
            if (!executedPgIdsByBatchId.TryGetValue(group.Key, out var executedSet))
                executedPgIdsByBatchId[group.Key] = executedSet = new HashSet<int>();

            var rangeMap = group.BuildGlobalSectionSequenceMap();
            foreach (var o in outsourcesByBatchId.GetValueOrDefault(group.Key, new List<SectionOutsource>()))
            {
                foreach (var (pgId, sectionKey) in rangeMap.EnumerateSectionRange(
                             o.ProcessGroupId, o.SectionName,
                             o.EndProcessGroupId > 0 ? o.EndProcessGroupId : o.ProcessGroupId,
                             string.IsNullOrEmpty(o.EndSectionName) ? o.SectionName : o.EndSectionName))
                {
                    executedSet.Add(pgId);
                    outsourcedSectionKeySet.Add($"{group.Key}|{pgId}|{sectionKey}");
                }
            }
        }

        // 各批次默认生产模式行（未显式指定时使用）：优先「成检」行，其次最后一条生产模式（预成检）
        var defaultModeByBatchId = processGroupsByBatchId.ToDictionary(
            kv => kv.Key,
            kv =>
            {
                var chosen = kv.Value.FirstOrDefault(x => InspectionModeHelper.IsFinalInspectionMode(x.ProcessName))
                    ?? kv.Value[^1];
                return (PgId: (int?)chosen.Id, chosen.ProcessName);
            });

        // 重复校验：日期 + 批次 + 检验项目 + 操作人 → 重复
        var errors = new List<string>();
        var activeEmployees = await _operatorNameValidator.LoadActiveAsync();
        var seenKeys = new HashSet<string>(); // 本次提交内去重（成品检验）
        var pendingProcessKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // 本次提交内去重（过程检验：批次|模式|工段）

        // 生产模式行解析（2026-10-18：成检记录唯一归属；成检类型由生产模式名称推导）
        // ⚠️ 2026-11-02 起「表检」同时承担过程表检与成品表检，是否过程检验必须结合生产模式判定
        (int? PgId, string? ProcessName, bool IsProcessRow) ResolveEffectiveMode(
            CreateQualityInspectionRecordRequest r, int batchId, int rowIndex)
        {
            if (r.ProcessGroupId.HasValue && r.ProcessGroupId.Value > 0)
            {
                var pg = processGroupsById.FirstOrDefault(p => p.Id == r.ProcessGroupId.Value);
                if (pg == null || pg.ProductionBatchId != batchId)
                {
                    errors.Add($"第{rowIndex + 1}行：生产模式行不存在或不属于批次 {r.ProductionBatchNo} (Id={r.ProcessGroupId})");
                    return (null, null, false);
                }
                return (pg.Id, pg.ProcessName, IsProcessInspectionRecord(pg.ProcessName));
            }

            if (defaultModeByBatchId.TryGetValue(batchId, out var fallback))
            {
                var isProcessRow = IsProcessInspectionRecord(fallback.ProcessName);
                // 回退模式为「成检」时表检即成品表检；回退到最后一条生产模式时表检即过程表检 → 必须显式指定
                if (isProcessRow)
                {
                    errors.Add($"第{rowIndex + 1}行：过程检验必须指定生产模式");
                    return (null, null, false);
                }
                return (fallback.PgId, fallback.ProcessName, isProcessRow);
            }

            errors.Add($"第{rowIndex + 1}行：批次 {r.ProductionBatchNo} 无生产模式，不能提交检验记录");
            return (null, null, false);
        }

        var effectiveModes = requests
            .Select((r, i) => ResolveEffectiveMode(r, batchLookup[r.ProductionBatchNo].Id, i))
            .ToList();

        foreach (var (request, i) in requests.Select((r, idx) => (r, idx)))
        {
            var batch = batchLookup[request.ProductionBatchNo];
            var batchId = batch.Id;
            var effectiveMode = effectiveModes[i];
            var isProcessRow = effectiveMode.IsProcessRow;

            var inspectorName = request.Inspector;

            // 检验员必填（2026-11-06）：原「空值直接通过」会让记录没有责任人
            if (string.IsNullOrWhiteSpace(request.Inspector))
                errors.Add($"第{i + 1}行：检验员不能为空");

            // 工段类型守卫（2026-12-14 P0）：检验记录只收「3检验 / 4检验备用」类工段
            var categoryKey = InspectionItemDefs.ToSectionKey(SectionKeys.ToKey(request.SectionName) ?? request.SectionName) ?? request.SectionName;
            if (!SectionCategoryHelper.IsInspectionSection(categoryKey, null))
                errors.Add($"第{i + 1}行：工段「{SectionKeys.ToChinese(request.SectionName)}」不属于检验工段（3检验/4检验备用），请在对应模块登记，不能作为检验记录提交");

            // 生产模式必须包含当前检验项（2026-12-15）：与扫码端「生产模式不含该检验项不能报工」同口径，
            // 过程检验与成品检验一律限定
            if (effectiveMode.PgId.HasValue)
            {
                var selectedMode = processGroupsByBatchId.GetValueOrDefault(batchId)?
                    .FirstOrDefault(p => p.Id == effectiveMode.PgId.Value);
                if (selectedMode != null && !ModeContainsInspectionItem(selectedMode, request.SectionName))
                    errors.Add($"第{i + 1}行：{BuildModeMissingInspectionItemMessage(effectiveMode.ProcessName, request.SectionName, processNameMap)}");
            }

            // 检验支数强制必填（2026-12-14 用户拍板）
            if (!request.Quantity.HasValue)
                errors.Add($"第{i + 1}行：检验支数不能为空");

            // 操作人实名校验（非空才校验，逐行收集进 errors 末尾汇总抛）
            var unmatched = OperatorNameHelper.FindUnmatched(activeEmployees, request.Inspector);
            if (unmatched.Count > 0)
                errors.Add($"第{i + 1}行：操作人「{string.Join("、", unmatched)}」不在启用员工表中，请选择有效操作人");

            var existing = existingByBatch.GetValueOrDefault(batchId, new List<QualityInspectionRecord>());

            if (isProcessRow)
            {
                // ===== 过程检验：制造规格 / 重复 / 执行序号跳跃 / 冷轧拔前置 =====
                // 制造规格未填时按所选生产模式自动带出
                if (string.IsNullOrWhiteSpace(request.ManufacturingSpec) && effectiveMode.PgId.HasValue)
                    request.ManufacturingSpec = processGroupsById
                        .FirstOrDefault(p => p.Id == effectiveMode.PgId.Value)?.ManufacturingSpec;
                if (string.IsNullOrWhiteSpace(request.ManufacturingSpec))
                    errors.Add($"第{i + 1}行：制造规格不能为空");

                // 2026-11-02：归一比较 —— 存量记录可能存老枚举名（VisualInspection）
                var requestSectionKey = InspectionItemDefs.ToSectionKey(request.SectionName);
                var processExisting = existing
                    .Where(f => string.Equals(
                        InspectionItemDefs.ToSectionKey(f.SectionName), requestSectionKey, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                // 重复校验：同批次 + 同生产模式 + 同工段（库内）
                if (effectiveMode.PgId.HasValue
                    && processExisting.Any(f => f.ProcessGroupId == effectiveMode.PgId.Value))
                    errors.Add($"第{i + 1}行：工段「{SectionKeys.ToChinese(request.SectionName)}」在该批次该生产模式中已存在过程检验记录，不能重复创建");

                // 本次提交内去重：同批次 + 同生产模式 + 同工段（键归一为小写英文 Key）
                if (effectiveMode.PgId.HasValue)
                {
                    var processKey = $"{batchId}|{effectiveMode.PgId.Value}|{requestSectionKey}";
                    if (!pendingProcessKeys.Add(processKey))
                        errors.Add($"第{i + 1}行：工段「{SectionKeys.ToChinese(request.SectionName)}」与本次提交中其他行重复（同批次同生产模式同工段）");
                }

                // 前置工段校验：冷轧类 →「冷轧」、冷拔类 →「冷拔」；
                // 委外区间覆盖到该工段同样视为已执行（与报工侧前置判定同口径）。
                if (effectiveMode.PgId.HasValue && effectiveMode.ProcessName != null)
                {
                    var pgKey = ProcessKeys.ToKey(effectiveMode.ProcessName) ?? effectiveMode.ProcessName;
                    if (!string.IsNullOrEmpty(pgKey)
                        && sectionPrereqMap.TryGetValue(pgKey, out var requiredSection)
                        && (string.Equals(requiredSection, SectionKeys.ColdRolling, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(requiredSection, SectionKeys.ColdDraw, StringComparison.OrdinalIgnoreCase)))
                    {
                        var hasPrerequisite = prereqSectionKeySet.Contains(
                                $"{batchId}|{effectiveMode.PgId.Value}|{requiredSection}")
                            || outsourcedSectionKeySet.Contains(
                                $"{batchId}|{effectiveMode.PgId.Value}|{requiredSection}");
                        if (!hasPrerequisite)
                            errors.Add($"第{i + 1}行：工序「{ProcessDisplayText(effectiveMode.ProcessName, processNameMap)}」必须首先存在「{SectionKeys.ToChinese(requiredSection)}」生产记录，才能进行过程检验");
                    }
                }
            }
            else
            {
                // 生产模式顺序校验（2026-12-14 用户拍板，模式级）：
                // 成检模式之前的每个生产模式都必须「已执行」（生产记录 / 检验记录 / 委外区间覆盖任一），
                // 不要求整模式完工，防止「跳生产模式」直接做成品检验。
                if (effectiveMode.PgId.HasValue)
                {
                    var batchGroups = processGroupsByBatchId.GetValueOrDefault(batchId) ?? new List<ProcessGroup>();
                    // 只把「严格更小序号」视为前序：并列号（异常存量）按同一道处理，不互相前置
                    var finalGroup = batchGroups.FirstOrDefault(p => p.Id == effectiveMode.PgId.Value);
                    var priorGroups = finalGroup == null
                        ? new List<ProcessGroup>()
                        : batchGroups.Where(p => p.SequenceNumber < finalGroup.SequenceNumber).ToList();
                    if (priorGroups.Count > 0)
                    {
                        var executedPgIds = executedPgIdsByBatchId.GetValueOrDefault(batchId);
                        var missing = priorGroups
                            .Where(pg => executedPgIds == null || !executedPgIds.Contains(pg.Id))
                            .Select(pg => $"第{pg.SequenceNumber}道「{ProcessDisplayText(pg.ProcessName, processNameMap)}」")
                            .ToList();
                        if (missing.Count > 0)
                            errors.Add($"第{i + 1}行：生产模式{string.Join("、", missing)}尚未执行，不能提交成品检验记录；请先完成该模式报工、过程检验或委外登记");
                    }
                }

                // ===== 成品检验：日期 + 检验项目 + 操作人 + 定尺长度 去重 =====
                // 2026-11-02：归一比较 —— 存量记录可能存老枚举名（VisualInspection）
                // 2026-11-13：「定尺长度」并入判重键 —— 同批次/同日期/同项目/同操作人下不同定尺长度
                //             属不同检验批次，允许并存；定尺=否 统一归 null；存量带 "mm" 按归一后串比较。
                var requestSectionKey = InspectionItemDefs.ToSectionKey(request.SectionName);
                var requestFixedLength = request.IsFixedLength ? NormalizeFixedLength(request.FixedLength) : null;
                var dup = existing.Any(f =>
                    !IsProcessInspectionRecord(f.ProcessName) &&
                    f.InspectionDate.Date == request.InspectionDate.Date &&
                    string.Equals(InspectionItemDefs.ToSectionKey(f.SectionName), requestSectionKey, StringComparison.OrdinalIgnoreCase) &&
                    f.Inspector == inspectorName &&
                    string.Equals(
                        f.IsFixedLength ? NormalizeFixedLength(f.FixedLength) : null,
                        requestFixedLength, StringComparison.Ordinal));
                if (dup)
                    errors.Add($"第{i + 1}行：该批次已存在相同日期/检验项目/操作人/定尺长度的检验记录，不能重复创建");

                var key = $"{request.InspectionDate:yyyy-MM-dd}|{request.ProductionBatchNo}|{requestSectionKey}|{inspectorName}|{requestFixedLength}";
                if (!seenKeys.Add(key))
                    errors.Add($"第{i + 1}行：与本次提交中其他行的日期/批次/检验项目/操作人/定尺长度重复");
            }

            // 支数平衡 + 让步支数 + 检验重量（2026-12-14 抽取公共单行校验）
            if (CheckQuantityBalance(request.Quantity, request.QualifiedQuantity, request.DefectTotalQuantity) is { } balanceErr)
                errors.Add($"第{i + 1}行：{balanceErr}");
            if (CheckConcessionQuantity(request.ConcessionQuantity, request.QualifiedQuantity) is { } concessionErr)
                errors.Add($"第{i + 1}行：{concessionErr}");
            if (CheckInspectionWeight(request.Weight, batch.CurrentValidWeight ?? batch.InputWeight) is { } weightErr)
                errors.Add($"第{i + 1}行：{weightErr}");

            // 定尺长度校验（2026-12-07 改为只认工单）：「定尺」= 是 → 必填（过程检 / 成检一律生效）；
            // 仅成检做归属工单校验；「定尺」= 否 → 不校验（写入侧清空定尺长度）。
            if (request.IsFixedLength)
            {
                HashSet<decimal> workOrderLengths = new();
                if (!isProcessRow)
                {
                    workOrderLengths = fixedLengthSets.GetValueOrDefault(
                        batch.WorkOrderNo?.Trim() ?? "", new HashSet<decimal>());
                }

                var fixedLengthErr = CheckFixedLength(
                    batch.WorkOrderNo,
                    isFixedLength: true, request.FixedLength,
                    workOrderLengths, !isProcessRow);
                if (fixedLengthErr != null)
                    errors.Add($"第{i + 1}行：{fixedLengthErr}");
            }
        }
        if (errors.Any())
            throw new BusinessException(string.Join("；", errors));

        // 单支重按行生产模式预算（2026-12-14）：成检=成品单支重；非成检=断切/定尺锚点×(1−损耗率)，
        // 无锚点回落本道次做完后理论重量÷本道次支数。lambda 内不能 await，故先按行算好再进 Select。
        var sectionUnitWeights = new decimal?[requests.Count];
        var sectionAutoWeights = new decimal?[requests.Count];
        for (var i = 0; i < requests.Count; i++)
        {
            var batchOfRow = batchLookup[requests[i].ProductionBatchNo];
            var modeOfRow = effectiveModes[i];
            sectionUnitWeights[i] = await ResolveSectionUnitWeightAsync(
                batchOfRow,
                processGroupsByBatchId.GetValueOrDefault(batchOfRow.Id) ?? new List<ProcessGroup>(),
                productionRecordsByBatchId.GetValueOrDefault(batchOfRow.Id) ?? Array.Empty<ProductionRecord>(),
                weighingsByBatchId.GetValueOrDefault(batchOfRow.Id) ?? Array.Empty<BatchWeighing>(),
                modeOfRow.PgId,
                modeOfRow.ProcessName,
                inspectionsByBatchId.GetValueOrDefault(batchOfRow.Id) ?? Array.Empty<QualityInspectionRecord>());

            // 自动重量（2026-12-14）：成检/非成检统一「本道次单支重 × 检验支数」
            var quantityOfRow = requests[i].Quantity;
            sectionAutoWeights[i] = sectionUnitWeights[i].HasValue && quantityOfRow.HasValue
                ? WeightRoundingHelper.Round(sectionUnitWeights[i]!.Value * quantityOfRow.Value)
                : null;
        }

        var entities = requests.Select((r, idx) =>
        {
            var batch = batchLookup[r.ProductionBatchNo];

            // 生产模式快照（2026-10-18 起唯一归属；校验阶段已确保行存在且归属该批次）
            var effectiveMode = effectiveModes[idx];
            var isProcessRow = effectiveMode.IsProcessRow;

            // 执行序号取自生产模式快照（过程 + 成品一律取，检验项已与生产工段并级）
            var seqPg = effectiveMode.PgId.HasValue
                ? processGroupsByBatchId.GetValueOrDefault(batch.Id)?.FirstOrDefault(p => p.Id == effectiveMode.PgId.Value)
                : null;
            var seqNumber = seqPg?.GetSectionSequence(r.SectionName) ?? r.SequenceNumber ?? 0;
            // 制造规格 + 产类：过程/成品统一口径（2026-11-03：成品检验取生产模式制造规格，产类判为「成品」）
            var manufacturingSpec = isProcessRow ? r.ManufacturingSpec : seqPg?.ManufacturingSpec;
            var productStatus = ProductStatusHelper.Calculate(
                effectiveMode.ProcessName!, manufacturingSpec, batch.ManufacturingItem,
                processGroupsByBatchId.GetValueOrDefault(batch.Id) ?? new List<ProcessGroup>(), batch.Specification);

            return new QualityInspectionRecord
            {
                SectionName = r.SectionName,
                SequenceNumber = seqNumber,
                ManufacturingSpec = manufacturingSpec,
                ProductStatus = productStatus,
                InspectionDate = r.InspectionDate,
                ProductionBatchNo = r.ProductionBatchNo ?? "",
                ProductionBatchId = batch.Id,
                ProcessGroupId = effectiveMode.PgId,
                ProcessName = effectiveMode.ProcessName,
                IsFixedLength = r.IsFixedLength,
                FixedLength = r.IsFixedLength ? NormalizeFixedLength(r.FixedLength) : null,
                Shift = r.Shift ?? ShiftHelper.GetShiftByTime(),
                EquipmentName = r.EquipmentName,
                Inspector = r.Inspector,
                Quantity = r.Quantity ?? 0,
                // 重量兜底（2026-12-13）：非成检称重优先 → 本道次理论兜底；成检仍为成品单支重 × 检验支数
                Weight = r.Weight ?? (sectionAutoWeights[idx] ?? 0m),
                QualifiedQuantity = r.QualifiedQuantity ?? 0,
                ConcessionQuantity = r.ConcessionQuantity ?? 0,
                ConcessionDescription = r.ConcessionDescription,
                DefectTotalQuantity = r.DefectTotalQuantity ?? 0,
                DefectDescription = r.DefectDescription,
                Remark = r.Remark,
                OuterDiameterRange = r.OuterDiameterRange,
                WallThicknessRange = r.WallThicknessRange,
                Pressure = r.Pressure,
                HoldTime = r.HoldTime,
                TagNo = batch.TagNo,
                PlantGrade = batch.PlantGrade,
                SourceUnit = batch.SourceName,
                Specification = batch.Specification,
                DataSource = r.DataSource ?? "MANUAL"
            };
        }).ToList();

        _context.QualityInspectionRecords.AddRange(entities);
        await _context.SaveChangesAsync();

        // 操作日志：实体自带检验员字段，创建不记录，仅记录变更/删除

        // 批量含正式成检（表检项目，参与定尺联通视图聚合）→ 主动失效其列表缓存（2026-09-08）
        if (entities.Any(e => string.Equals(e.SectionName, nameof(SectionKeys.Inspection), StringComparison.OrdinalIgnoreCase)
                && InspectionModeHelper.IsFinalInspectionMode(e.ProcessName)
                && !string.IsNullOrWhiteSpace(e.FixedLength)))
            _fixedLengthWorkOrderService.InvalidateCaches();

        // 批量创建后触发增量刷新（全部检验记录都参与批次跟踪三源并流，按批次去重刷新）
        foreach (var batchId in entities.Select(e => e.ProductionBatchId).Distinct())
        {
            await _productionRecordService.RefreshBatchTrackingFieldsAsync(batchId);
        }

        var batchIdToWorkOrder = batchLookup.ToDictionary(b => b.Value.Id, b => b.Value.WorkOrderNo);
        var workOrderNos = entities
            .Select(e => batchIdToWorkOrder.GetValueOrDefault(e.ProductionBatchId))
            .Where(w => !string.IsNullOrWhiteSpace(w) && w != WorkOrderNoSentinel.NotWorkOrder)
            .Select(w => w!)
            .Distinct()
            .ToList();
        if (workOrderNos.Count > 0)
        {
            _ = TryRefreshBatchExecutionSummaryAsync(workOrderNos);
        }

        return entities.Select(e => new QualityInspectionRecordDto
        {
            Id = e.Id,
            SectionName = e.SectionName,
            SequenceNumber = e.SequenceNumber,
            ManufacturingSpec = e.ManufacturingSpec,
            ProductStatus = e.ProductStatus,
            InspectionDate = e.InspectionDate,
            ProductionBatchNo = e.ProductionBatchNo ?? "",
            ProductionBatchId = e.ProductionBatchId,
            TagNo = e.TagNo,
            WorkOrderNo = batchLookup.TryGetValue(e.ProductionBatchNo ?? "", out var bl) ? bl.WorkOrderNo : null,
            SalesOrderNo = batchLookup.TryGetValue(e.ProductionBatchNo ?? "", out bl) ? bl.SalesOrderNo : null,
            SourceUnit = e.SourceUnit,
            FurnaceNo = batchLookup.TryGetValue(e.ProductionBatchNo ?? "", out bl) ? bl.SourceHeatNo : null,
            PlantGrade = e.PlantGrade,
            Specification = e.Specification,
            IsFixedLength = e.IsFixedLength,
            FixedLength = e.FixedLength,
            Shift = e.Shift,
            EquipmentName = e.EquipmentName,
            Inspector = e.Inspector,
            Quantity = e.Quantity,
            Weight = e.Weight,
            QualifiedQuantity = e.QualifiedQuantity,
            ConcessionQuantity = e.ConcessionQuantity,
            ConcessionDescription = e.ConcessionDescription,
            DefectTotalQuantity = e.DefectTotalQuantity,
            DefectDescription = e.DefectDescription,
            Remark = e.Remark,
            ProcessGroupId = e.ProcessGroupId,
            ProcessName = e.ProcessName,
            OuterDiameterRange = e.OuterDiameterRange,
            WallThicknessRange = e.WallThicknessRange,
            Pressure = e.Pressure,
            HoldTime = e.HoldTime,
            DataSource = e.DataSource,
            CreatedTime = e.CreatedTime,
            UpdatedTime = e.UpdatedTime
        }).ToList();
    }

    /// <summary>
    /// 近日检验汇总（实时查询）：检验记录按「检验项目 + 生产模式」统计前6日/前3日（均不含今日）/今日（实时）检验重量(kg，前端 /1000 显示 t)。
    /// 行 = 「检验项目（SectionName 归行）+ 生产模式（ProcessName）」组合；检验项目按路线顺序、同项目内按生产模式配置顺序（DisplayOrder）。
    /// 统计口径：每条检验记录按其检验重量 Weight 计入所属组合（成品检验 8 项 + 表检/过程检验一并统计）；
    /// 前3日 = [今天−3, 今天)、前6日 = [今天−6, 今天)（均不含今日，今日单独实时统计）。
    /// 整行全 0 的组合默认隐藏；「合计」由前端按当前展示行求和（支持按生产模式筛选），后端不返回合计行。
    /// </summary>
    public async Task<List<QualityInspectionRecentSummaryRowDto>> GetRecentSummaryAsync()
    {
        var today = DateTime.Today;
        var start = today.AddDays(SummaryWindows.Last7DaysStartOffset);
        var end = today.AddDays(SummaryWindows.EndExclusiveOffset);

        // ===== 1. 加载 [今天−6, 今天+1) 窗口内检验记录（投影仅取归行所需列） =====
        var inspections = await _context.Set<QualityInspectionRecord>()
            .Where(f => f.InspectionDate >= start && f.InspectionDate < end)
            .Select(f => new { f.InspectionDate, f.SectionName, f.ProcessName, f.Weight })
            .ToListAsync();

        // ===== 2. 按「检验项目 + 生产模式」组合归行 =====
        var itemOrder = BuildInspectionItemOrder();
        var itemLabels = InspectionItemDefs.Ordered.ToDictionary(x => x.Key, x => x.Label, StringComparer.OrdinalIgnoreCase);
        var modeOrder = await LoadProcessOrderMapAsync();
        var rowByKey = new Dictionary<string, QualityInspectionRecentSummaryRowDto>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<QualityInspectionRecentSummaryRowDto>();

        void Accumulate(QualityInspectionRecentSummaryRowDto row, DateTime date, decimal weight)
        {
            if (date >= today) row.TodayWeight += weight;
            if (date >= today.AddDays(SummaryWindows.Last3DaysStartOffset) && date < today) row.Last3DaysWeight += weight;
            if (date >= today.AddDays(SummaryWindows.Last7DaysStartOffset) && date < today) row.Last7DaysWeight += weight;
        }

        foreach (var f in inspections)
        {
            var itemKey = InspectionItemDefs.ToSectionKey(f.SectionName);
            if (itemKey == null || !itemLabels.TryGetValue(itemKey, out var label)) continue;
            var weight = f.Weight ?? 0m;
            if (weight <= 0) continue;

            var mode = f.ProcessName?.Trim() ?? string.Empty;
            var key = itemKey + "\u0001" + mode.ToUpperInvariant();
            if (!rowByKey.TryGetValue(key, out var row))
            {
                row = new QualityInspectionRecentSummaryRowDto
                {
                    InspectionItem = label,
                    ProcessName = mode,
                };
                rowByKey[key] = row;
                rows.Add(row);
            }
            Accumulate(row, f.InspectionDate, weight);
        }

        // ===== 3. 排序（检验项目路线顺序 → 生产模式配置顺序 → 模式名兜底）+ 隐藏全 0 组合 =====
        return rows
            .Where(r => r.Last7DaysWeight > 0 || r.Last3DaysWeight > 0 || r.TodayWeight > 0)
            .OrderBy(r => itemOrder.GetValueOrDefault(r.InspectionItem, int.MaxValue))
            .ThenBy(r => GetProcessOrder(r.ProcessName, modeOrder))
            .ThenBy(r => r.ProcessName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 月度检验汇总（实时查询）：检验记录按「检验项目 + 生产模式」统计本年 1月~12月各月检验重量(kg，前端 /1000 显示 t)。
    /// 行 = 「检验项目 + 生产模式」组合，列 = MonthlyWeights 索引 0=1月…11=12月。
    /// 统计口径与 GetRecentSummaryAsync 一致，仅日期窗口改为 [本年1月1日, 次年1月1日)；「合计」由前端求和。
    /// </summary>
    public async Task<List<QualityInspectionMonthlySummaryRowDto>> GetMonthlySummaryAsync()
    {
        var year = DateTime.Today.Year;
        var start = new DateTime(year, 1, 1);
        var end = start.AddYears(1);

        // ===== 1. 加载 [本年1月1日, 次年1月1日) 窗口内检验记录 =====
        var inspections = await _context.Set<QualityInspectionRecord>()
            .Where(f => f.InspectionDate >= start && f.InspectionDate < end)
            .Select(f => new { f.InspectionDate, f.SectionName, f.ProcessName, f.Weight })
            .ToListAsync();

        // ===== 2. 按「检验项目 + 生产模式」组合归行（各月索引 0=1月…11=12月） =====
        var itemOrder = BuildInspectionItemOrder();
        var itemLabels = InspectionItemDefs.Ordered.ToDictionary(x => x.Key, x => x.Label, StringComparer.OrdinalIgnoreCase);
        var modeOrder = await LoadProcessOrderMapAsync();
        var rowByKey = new Dictionary<string, QualityInspectionMonthlySummaryRowDto>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<QualityInspectionMonthlySummaryRowDto>();

        foreach (var f in inspections)
        {
            var itemKey = InspectionItemDefs.ToSectionKey(f.SectionName);
            if (itemKey == null || !itemLabels.TryGetValue(itemKey, out var label)) continue;
            var weight = f.Weight ?? 0m;
            if (weight <= 0) continue;

            var mode = f.ProcessName?.Trim() ?? string.Empty;
            var key = itemKey + "\u0001" + mode.ToUpperInvariant();
            if (!rowByKey.TryGetValue(key, out var row))
            {
                row = new QualityInspectionMonthlySummaryRowDto
                {
                    InspectionItem = label,
                    ProcessName = mode,
                    MonthlyWeights = Enumerable.Repeat(0m, 12).ToList(),
                };
                rowByKey[key] = row;
                rows.Add(row);
            }
            row.MonthlyWeights[f.InspectionDate.Month - 1] += weight;
        }

        // ===== 3. 排序（检验项目路线顺序 → 生产模式配置顺序 → 模式名兜底）+ 隐藏全 0 组合 =====
        return rows
            .Where(r => r.MonthlyWeights.Any(m => m > 0))
            .OrderBy(r => itemOrder.GetValueOrDefault(r.InspectionItem, int.MaxValue))
            .ThenBy(r => GetProcessOrder(r.ProcessName, modeOrder))
            .ThenBy(r => r.ProcessName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>检验项目路线顺序（中文标签 → 序号，与 InspectionItemDefs.Ordered 同序）</summary>
    private static Dictionary<string, int> BuildInspectionItemOrder()
        => InspectionItemDefs.Ordered
            .Select((x, i) => (x.Label, Index: i))
            .ToDictionary(x => x.Label, x => x.Index, StringComparer.OrdinalIgnoreCase);

    /// <summary>生产模式配置顺序映射（ProcessKey / ProcessName → DisplayOrder）</summary>
    private async Task<Dictionary<string, int>> LoadProcessOrderMapAsync()
    {
        var defs = await _context.Set<ProcessDefinition>()
            .Select(p => new { p.ProcessKey, p.ProcessName, p.DisplayOrder })
            .ToListAsync();
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in defs)
        {
            if (!string.IsNullOrWhiteSpace(d.ProcessKey)) map.TryAdd(d.ProcessKey, d.DisplayOrder);
            if (!string.IsNullOrWhiteSpace(d.ProcessName)) map.TryAdd(d.ProcessName, d.DisplayOrder);
        }
        return map;
    }

    /// <summary>生产模式排序号：未登记/未知模式排最后</summary>
    private static int GetProcessOrder(string mode, IReadOnlyDictionary<string, int> map)
    {
        if (string.IsNullOrEmpty(mode)) return int.MaxValue;
        if (map.TryGetValue(mode, out var order)) return order;
        var key = ProcessKeys.ToKey(mode);
        return key != null && map.TryGetValue(key, out order) ? order : int.MaxValue;
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.QualityInspectionFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var all = await _context.QualityInspectionRecords
                .AsNoTracking()
                .Select(r => new
                {
                    r.ProductionBatchNo,
                    r.TagNo,
                    WorkOrderNo = r.ProductionBatch.WorkOrderNo,
                    SalesOrderNo = r.ProductionBatch.SalesOrderNo,
                    r.SourceUnit,
                    FurnaceNo = r.ProductionBatch.SourceHeatNo,
                    r.PlantGrade,
                    r.Specification,
                    r.IsFixedLength,
                    r.FixedLength,
                    r.Shift,
                    r.EquipmentName,
                    r.Inspector,
                    r.ProcessName,
                    r.SectionName,
                    r.SequenceNumber,
                    r.ManufacturingSpec,
                    r.ProductStatus,
                    ManufacturingItem = r.ProductionBatch.ManufacturingItem,
                    r.DefectDescription,
                    r.OuterDiameterRange,
                    r.WallThicknessRange,
                    r.InspectionDate,
                    r.DataSource,
                    r.Remark,
                    r.ConcessionDescription
                })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["ProductionBatchNo"] = all.Select(x => x.ProductionBatchNo).Where(v => !string.IsNullOrEmpty(v)).Select(v => v!).Distinct().OrderBy(v => v).ToList(),
                ["TagNo"] = all.Select(x => x.TagNo ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["WorkOrderNo"] = all.Select(x => x.WorkOrderNo ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["SalesOrderNo"] = all.Select(x => x.SalesOrderNo ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["SourceUnit"] = all.Select(x => x.SourceUnit ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["FurnaceNo"] = all.Select(x => x.FurnaceNo ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["PlantGrade"] = all.Select(x => x.PlantGrade ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["Specification"] = all.Select(x => x.Specification ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["FixedLength"] = all.Select(x => x.FixedLength ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["Shift"] = all.Select(x => x.Shift?.ToString() ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["EquipmentName"] = all.Select(x => x.EquipmentName ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["Inspector"] = all.Select(x => x.Inspector ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                // 只有挂在「成检」生产模式行的记录才有成检类型
                ["InspectionType"] = all
                    .Where(x => !IsProcessInspectionRecord(x.ProcessName)
                        && InspectionModeHelper.IsFinalInspectionMode(x.ProcessName))
                    .Select(_ => nameof(InspectionStage.FormalInspection))
                    .Distinct().OrderBy(v => v).ToList(),
                ["ProcessName"] = all.Select(x => x.ProcessName ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["SectionName"] = all.Select(x => x.SectionName ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["ManufacturingSpec"] = all.Select(x => x.ManufacturingSpec ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["ProductStatus"] = all.Select(x => x.ProductStatus ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                // 制造物品（2026-12-06）：仅「成检」行有意义 → 只取成检行，按枚举值序
                ["ManufacturingItem"] = all
                    .Where(x => !IsProcessInspectionRecord(x.ProcessName))
                    .Select(x => x.ManufacturingItem)
                    .Distinct().OrderBy(v => v).Select(v => v.ToString()).ToList(),
                ["IsFixedLength"] = all.Select(x => x.IsFixedLength ? "True" : "False").Distinct().OrderBy(v => v).ToList(),
                ["DefectDescription"] = all.Select(x => x.DefectDescription ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["OuterDiameterRange"] = all.Select(x => x.OuterDiameterRange ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["WallThicknessRange"] = all.Select(x => x.WallThicknessRange ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["InspectionDate"] = all.Select(x => x.InspectionDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList(),
                ["DataSource"] = all.Select(x => x.DataSource ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["Remark"] = all.Select(x => x.Remark ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["ConcessionDescription"] = all.Select(x => x.ConcessionDescription ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList()
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    public async Task<BatchLookupResultDto?> LookupBatchAsync(string batchNo)
    {
        if (string.IsNullOrWhiteSpace(batchNo))
            return null;

        var raw = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => b.ProductionBatchNo == batchNo)
            .Select(b => new
            {
                ProductionBatchId = b.Id,
                b.TagNo,
                b.WorkOrderNo,
                b.SalesOrderNo,
                SourceUnit = b.SourceName,
                FurnaceNo = b.SourceHeatNo,
                b.PlantGrade,
                b.Specification,
                b.LengthStatus,
                b.MinLength,
                // 单支重（与 CreateAsync 自动填充逻辑一致）：定尺=产品单支量（1位小数），非定尺=理论单支重
                UnitWeight = b.ProductUnitWeight ?? b.TheoreticalUnitWeight,
                b.ProductUnitWeight,
                b.TheoreticalUnitWeight,
                // 道次折算基数（2026-11-06：非成检行按本道次算单支重）
                b.CurrentValidWeight,
                b.CurrentValidQty
            })
            .FirstOrDefaultAsync();

        if (raw == null) return null;

        // 该批次所属工单的定尺长度集合（2026-11-06）：集合非空 = 工单为「定尺 / 多种定尺」。
        // 新建页据此做提交前提醒校验；定尺长度本身已改为纯手工填写，不再自动带出。
        HashSet<decimal>? workOrderLengths = null;
        if (!string.IsNullOrWhiteSpace(raw.WorkOrderNo))
            workOrderLengths = await _fixedLengthWorkOrderService
                .GetLengthsByWorkOrderNoAsync(raw.WorkOrderNo);

        // 「定尺」默认值（2026-11-13）：
        // 默认值 = 批次所属工单的长度状态是否定尺族（定尺 / 多种定尺）。
        var isFixedLengthDefault = await ResolveDefaultIsFixedLengthAsync(raw.WorkOrderNo);

        var batch = new BatchLookupResultDto
        {
            ProductionBatchId = raw.ProductionBatchId,
            TagNo = raw.TagNo,
            WorkOrderNo = raw.WorkOrderNo,
            SalesOrderNo = raw.SalesOrderNo,
            SourceUnit = raw.SourceUnit,
            FurnaceNo = raw.FurnaceNo,
            PlantGrade = raw.PlantGrade,
            Specification = raw.Specification,
            FixedLength = raw.LengthStatus.IsFixedFamily() && raw.MinLength.HasValue
                ? raw.MinLength.Value.ToString("G29")
                : null,
            FixedLengths = workOrderLengths?.OrderBy(x => x).ToList() ?? new List<decimal>(),
            IsFixedLengthDefault = isFixedLengthDefault,
            UnitWeight = raw.UnitWeight
        };

        // 可选生产模式（2026-10-18 新建页「生产模式」下拉，成检记录唯一归属）：按执行顺序；
        // 仅「成检」行属成检，其它生产模式行无成检类型
        // 生产模式需完整实体（工段判定 + 断切倍率），故整批加载后再映射
        var lookupGroups = await _context.ProcessGroups
            .AsNoTracking()
            .Where(p => p.ProductionBatchId == batch.ProductionBatchId)
            .ToListAsync();

        batch.ProcessModes = lookupGroups
            .OrderBy(p => p.SequenceNumber)
            .ThenBy(p => p.Id)
            .Select(p => new BatchProcessModeOptionDto
            {
                ProcessGroupId = p.Id,
                ProcessName = p.ProcessName,
                ManufacturingSpec = p.ManufacturingSpec,
                IsFinalInspectionMode = InspectionModeHelper.IsFinalInspectionMode(p.ProcessName),
                // 本模式包含的检验项（2026-12-15）：新建页据此按检验项目过滤生产模式下拉
                InspectionItemKeys = InspectionItemDefs.Keys
                    .Where(k => p.GetSectionSequence(k).HasValue)
                    .ToList()
            })
            .ToList();

        // 支数锚点（2026-12-13）：全批生产记录 + 全部称重（解析「距本模式末尾最近的可实测锚点」用）
        var batchRecords = await _context.ProductionRecords
            .AsNoTracking()
            .Where(r => r.ProductionBatchId == batch.ProductionBatchId)
            .ToListAsync();
        var batchWeighings = await _context.BatchWeighings
            .AsNoTracking()
            .Where(w => w.ProductionBatchId == batch.ProductionBatchId)
            .ToListAsync();
        // 过程检流转支数（2026-12-14 第 5 类锚点）——成检记录由解析器内部排除
        var batchInspections = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Where(q => q.ProductionBatchId == batch.ProductionBatchId)
            .ToListAsync();
        var batchEntity = await _context.ProductionBatches
            .AsNoTracking()
            .FirstAsync(b => b.Id == batch.ProductionBatchId);

        // 每个生产模式各带一个「检验单支重」（2026-12-14）：
        // 成检=成品单支重；非成检=断切/定尺锚点×(1−损耗率)，无锚点回落本道次做完后重量÷本道次支数
        foreach (var mode in batch.ProcessModes)
        {
            mode.SectionUnitWeight = await ResolveSectionUnitWeightAsync(
                batchEntity,
                lookupGroups,
                batchRecords,
                batchWeighings,
                mode.ProcessGroupId,
                mode.ProcessName,
                batchInspections);

            // 「检验支数」参考锚点 = 本生产模式末尾最近的可实测点位（本模式断切/定尺累计 + 过程检流转支数，
            // 含同模式前序过程检；同模式锚点单支重已含本道次损耗、不再二次扣减 —— 2026-12-14 修订）。
            // 无可实测锚点 → 理论兜底（本模式投入支数 × 本模式断切倍率）+ 提示核对。
            var pg = lookupGroups.FirstOrDefault(g => g.Id == mode.ProcessGroupId);
            var anchor = QuantityAnchorResolver.Resolve(
                batchEntity, lookupGroups, batchRecords, batchWeighings, mode.ProcessGroupId, null,
                quantityChangeOnly: true, inspections: batchInspections);

            if (anchor.HasAnchor && pg != null)
            {
                mode.AnchorQuantity = anchor.Quantity;
                mode.AnchorWeight = anchor.Weight;
                mode.AnchorUnitWeight = anchor.UnitWeight;
                mode.AnchorSource = anchor.Source;
                mode.SuggestedUnitWeight = QuantityAnchorResolver.ResolveSuggestedUnitWeight(
                    batchEntity, anchor.UnitWeight);
            }
            else if (pg != null)
            {
                var theoreticalInputQty = raw.CurrentValidQty is > 0
                    ? ProcessDiscountCalculator.ComputeTheoreticalQuantity(lookupGroups, pg, raw.CurrentValidQty.Value)
                    : (int?)null;
                int? theoreticalQty = theoreticalInputQty;
                if (theoreticalInputQty is > 0)
                {
                    var ratio = pg.CuttingTreatment ?? 1;
                    if (ratio <= 0) ratio = 1;
                    theoreticalQty = (int)Math.Round(
                        theoreticalInputQty.Value * (decimal)ratio, MidpointRounding.AwayFromZero);
                }

                var theoreticalWeight = theoreticalQty is > 0 && mode.SectionUnitWeight is > 0
                    ? WeightRoundingHelper.Round(theoreticalQty.Value * mode.SectionUnitWeight.Value)
                    : (decimal?)null;

                mode.AnchorQuantity = theoreticalQty;
                mode.AnchorWeight = theoreticalWeight;
                mode.AnchorUnitWeight = theoreticalQty is > 0 && theoreticalWeight.HasValue
                    ? theoreticalWeight.Value / theoreticalQty.Value
                    : null;
                mode.AnchorSource = "理论";
                mode.IsTheoreticalFallback = true;
                mode.SuggestedUnitWeight = QuantityAnchorResolver.ResolveSuggestedUnitWeight(
                    batchEntity, mode.AnchorUnitWeight);
            }
        }

        return batch;
    }

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var query = new QueryParams { PageIndex = 1, PageSize = int.MaxValue };
        var result = await GetAllAsync(query);
        var selected = result.Items.Where(i => ids.Contains(i.Id)).ToList();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        return QualityInspectionRecordPrintHelper.GenerateBatchPdf(selected, columns, processNameMap);
    }

    public async Task<byte[]> PrintSelectedDocAsync(int[] ids)
    {
        if (ids.Length == 0) throw new BusinessException("请至少选择一条记录");

        var loaded = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Include(r => r.Attachments)
            .Where(r => ids.Contains(r.Id))
            .ToListAsync();

        if (loaded.Count == 0) throw new BusinessException("选中的记录不存在");

        // 按前端选中顺序输出（SQL IN 不保序）
        var orderMap = ids.Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        var records = loaded
            .OrderBy(r => orderMap.TryGetValue(r.Id, out var idx) ? idx : int.MaxValue)
            .ToList();

        var imagesByRecord = new Dictionary<int, IReadOnlyList<QualityInspectionRecordPrintHelper.PrintImage>>();
        foreach (var record in records)
        {
            var images = new List<QualityInspectionRecordPrintHelper.PrintImage>();
            foreach (var att in record.Attachments.OrderBy(a => a.SortOrder).ThenBy(a => a.Id))
            {
                var bytes = await _storage.ReadAsync(att.StoredName);
                if (bytes is not { Length: > 0 }) continue;
                images.Add(new QualityInspectionRecordPrintHelper.PrintImage { FileName = att.FileName, Data = bytes });
            }
            if (images.Count > 0) imagesByRecord[record.Id] = images;
        }

        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        return QualityInspectionRecordPrintHelper.GeneratePagePdf(records, imagesByRecord, processNameMap);
    }

    // ========== 照片附件 ==========

    public int MaxAttachmentCount => QualityPhotoLimits.PerRecord;

    /// <summary>照片张数上限（按记录计数，QualityThreshold.PhotoMaxPerRecord，默认 4）</summary>
    private async Task<int> GetPhotoMaxPerRecordAsync()
        => QualityPhotoLimits.ResolvePerRecord(await GetConfigAsync(
            QualityThresholdKeys.Category,
            QualityThresholdKeys.PhotoMaxPerRecordKey,
            QualityThresholdKeys.PhotoMaxPerRecordDefault));

    public long MaxAttachmentSizeBytes => _storage.MaxFileSizeBytes;

    public async Task<List<QualityInspectionRecordAttachmentDto>> GetAttachmentsAsync(int id)
    {
        return await _context.QualityInspectionRecordAttachments
            .AsNoTracking()
            .Where(a => a.QualityInspectionRecordId == id)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
            .Select(a => new QualityInspectionRecordAttachmentDto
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

    public async Task<QualityInspectionRecordAttachmentDto> AddAttachmentAsync(
        int id, Stream content, string fileName, string contentType)
    {
        var exists = await _context.QualityInspectionRecords.AnyAsync(r => r.Id == id);
        if (!exists) throw new BusinessException($"成品检验记录不存在(Id={id})");

        var count = await _context.QualityInspectionRecordAttachments.CountAsync(a => a.QualityInspectionRecordId == id);
        var maxCount = await GetPhotoMaxPerRecordAsync();
        if (count >= maxCount)
            throw new BusinessException($"照片数量已达上限（{maxCount} 张）");

        // IFormFile 流可寻址，直接取长度；不可寻址时由后端兜底为 0（仅展示用途）
        var sizeBytes = content.CanSeek ? content.Length : 0L;
        var storedName = await _storage.SaveAsync(content, fileName);

        var entity = new QualityInspectionRecordAttachment
        {
            QualityInspectionRecordId = id,
            FileName = Path.GetFileName(fileName),
            StoredName = storedName,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
            SizeBytes = sizeBytes,
            SortOrder = count
        };

        try
        {
            _context.QualityInspectionRecordAttachments.Add(entity);
            await _context.SaveChangesAsync();
        }
        catch
        {
            // 文件已落盘但落库失败 → 回收磁盘文件并脱离变更跟踪，避免孤儿文件与下次 SaveChanges 重试
            _context.Entry(entity).State = EntityState.Detached;
            await _storage.DeleteAsync(storedName);
            throw;
        }

        return new QualityInspectionRecordAttachmentDto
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
        var att = await _context.QualityInspectionRecordAttachments
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.QualityInspectionRecordId == id);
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
        var att = await _context.QualityInspectionRecordAttachments
            .FirstOrDefaultAsync(a => a.Id == attachmentId && a.QualityInspectionRecordId == id)
            ?? throw new BusinessException("照片不存在");

        _context.QualityInspectionRecordAttachments.Remove(att);
        await _context.SaveChangesAsync();
        await _storage.DeleteAsync(att.StoredName);
    }

    private static IQueryable<QualityInspectionRecord> ApplySorting(IQueryable<QualityInspectionRecord> queryable, string sortBy, bool isDescending)
    {
        return (sortBy?.ToLower(), isDescending) switch
        {
            // 附件计数为派生列（实体无此属性），通用 ApplySort 反射不到 → 特判
            ("attachmentcount", false) => queryable.OrderBy(r => r.Attachments.Count),
            ("attachmentcount", true) => queryable.OrderByDescending(r => r.Attachments.Count),
            ("productionbatchno", false) => queryable.OrderBy(r => r.ProductionBatchNo ?? ""),
            ("productionbatchno", true) => queryable.OrderByDescending(r => r.ProductionBatchNo ?? ""),
            ("inspectiondate", false) => queryable.OrderBy(r => r.InspectionDate),
            ("inspectiondate", true) => queryable.OrderByDescending(r => r.InspectionDate),
            ("sectionname", false) => queryable.OrderBy(r => r.SectionName),
            ("sectionname", true) => queryable.OrderByDescending(r => r.SectionName),
            ("sequencenumber", false) => queryable.OrderBy(r => r.SequenceNumber),
            ("sequencenumber", true) => queryable.OrderByDescending(r => r.SequenceNumber),
            ("manufacturingspec", false) => queryable.OrderBy(r => r.ManufacturingSpec ?? ""),
            ("manufacturingspec", true) => queryable.OrderByDescending(r => r.ManufacturingSpec ?? ""),
            ("productstatus", false) => queryable.OrderBy(r => r.ProductStatus ?? ""),
            ("productstatus", true) => queryable.OrderByDescending(r => r.ProductStatus ?? ""),
            // 制造物品（2026-12-06）：仅成检行有意义 → 成检行整体排在非成检行之前（组内按枚举序）
            ("manufacturingitem", false) => queryable
                .OrderBy(r => r.ProcessName == null || r.ProcessName == "" || r.ProcessName == ProcessKeys.AdditionalFinalInspection ? 0 : 1)
                .ThenBy(r => r.ProductionBatch.ManufacturingItem),
            ("manufacturingitem", true) => queryable
                .OrderByDescending(r => r.ProcessName == null || r.ProcessName == "" || r.ProcessName == ProcessKeys.AdditionalFinalInspection ? 0 : 1)
                .ThenByDescending(r => r.ProductionBatch.ManufacturingItem),
            ("shift", false) => queryable.OrderBy(r => r.Shift),
            ("shift", true) => queryable.OrderByDescending(r => r.Shift),
            ("equipmentname", false) => queryable.OrderBy(r => r.EquipmentName ?? ""),
            ("equipmentname", true) => queryable.OrderByDescending(r => r.EquipmentName ?? ""),
            ("inspector", false) => queryable.OrderBy(r => r.Inspector ?? ""),
            ("inspector", true) => queryable.OrderByDescending(r => r.Inspector ?? ""),
            // 批次冗余快照（2026-11-01 起统一取实体快照列）
            ("tagno", false) => queryable.OrderBy(r => r.TagNo ?? ""),
            ("tagno", true) => queryable.OrderByDescending(r => r.TagNo ?? ""),
            ("sourceunit", false) => queryable.OrderBy(r => r.SourceUnit ?? ""),
            ("sourceunit", true) => queryable.OrderByDescending(r => r.SourceUnit ?? ""),
            ("plantgrade", false) => queryable.OrderBy(r => r.PlantGrade ?? ""),
            ("plantgrade", true) => queryable.OrderByDescending(r => r.PlantGrade ?? ""),
            // 批次实时字段：通过 ProductionBatch 导航属性排序
            ("workorderno", false) => queryable.OrderBy(r => r.ProductionBatch.WorkOrderNo ?? ""),
            ("workorderno", true) => queryable.OrderByDescending(r => r.ProductionBatch.WorkOrderNo ?? ""),
            ("salesorderno", false) => queryable.OrderBy(r => r.ProductionBatch.SalesOrderNo ?? ""),
            ("salesorderno", true) => queryable.OrderByDescending(r => r.ProductionBatch.SalesOrderNo ?? ""),
            ("furnaceno", false) => queryable.OrderBy(r => r.ProductionBatch.SourceHeatNo ?? ""),
            ("furnaceno", true) => queryable.OrderByDescending(r => r.ProductionBatch.SourceHeatNo ?? ""),
            ("specification", false) => queryable.OrderBy(r => r.Specification ?? ""),
            ("specification", true) => queryable.OrderByDescending(r => r.Specification ?? ""),
            ("isfixedlength", false) => queryable.OrderBy(r => r.IsFixedLength),
            ("isfixedlength", true) => queryable.OrderByDescending(r => r.IsFixedLength),
            ("fixedlength", false) => queryable.OrderBy(r => r.FixedLength ?? ""),
            ("fixedlength", true) => queryable.OrderByDescending(r => r.FixedLength ?? ""),
            // 成检附加：按生产模式名称推导排序，0=成检 1=非成检
            ("inspectiontype", false) => queryable.OrderBy(r =>
                r.ProcessName == null || r.ProcessName == "" || r.ProcessName == ProcessKeys.AdditionalFinalInspection ? 0 : 1),
            ("inspectiontype", true) => queryable.OrderByDescending(r =>
                r.ProcessName == null || r.ProcessName == "" || r.ProcessName == ProcessKeys.AdditionalFinalInspection ? 0 : 1),
            ("processname", false) => queryable.OrderBy(r => r.ProcessName ?? ""),
            ("processname", true) => queryable.OrderByDescending(r => r.ProcessName ?? ""),
            // 检验结果排序
            ("quantity", false) => queryable.OrderBy(r => r.Quantity),
            ("quantity", true) => queryable.OrderByDescending(r => r.Quantity),
            ("weight", false) => queryable.OrderBy(r => r.Weight),
            ("weight", true) => queryable.OrderByDescending(r => r.Weight),
            ("qualifiedquantity", false) => queryable.OrderBy(r => r.QualifiedQuantity),
            ("qualifiedquantity", true) => queryable.OrderByDescending(r => r.QualifiedQuantity),
            ("concessionquantity", false) => queryable.OrderBy(r => r.ConcessionQuantity),
            ("concessionquantity", true) => queryable.OrderByDescending(r => r.ConcessionQuantity),
            ("concessiondescription", false) => queryable.OrderBy(r => r.ConcessionDescription ?? ""),
            ("concessiondescription", true) => queryable.OrderByDescending(r => r.ConcessionDescription ?? ""),
            ("defecttotalquantity", false) => queryable.OrderBy(r => r.DefectTotalQuantity),
            ("defecttotalquantity", true) => queryable.OrderByDescending(r => r.DefectTotalQuantity),
            ("defectdescription", false) => queryable.OrderBy(r => r.DefectDescription ?? ""),
            ("defectdescription", true) => queryable.OrderByDescending(r => r.DefectDescription ?? ""),
            ("remark", false) => queryable.OrderBy(r => r.Remark ?? ""),
            ("remark", true) => queryable.OrderByDescending(r => r.Remark ?? ""),
            ("outerdiameterrange", false) => queryable.OrderBy(r => r.OuterDiameterRange ?? ""),
            ("outerdiameterrange", true) => queryable.OrderByDescending(r => r.OuterDiameterRange ?? ""),
            ("wallthicknessrange", false) => queryable.OrderBy(r => r.WallThicknessRange ?? ""),
            ("wallthicknessrange", true) => queryable.OrderByDescending(r => r.WallThicknessRange ?? ""),
            ("pressure", false) => queryable.OrderBy(r => r.Pressure),
            ("pressure", true) => queryable.OrderByDescending(r => r.Pressure),
            ("holdtime", false) => queryable.OrderBy(r => r.HoldTime),
            ("holdtime", true) => queryable.OrderByDescending(r => r.HoldTime),
            ("datasource", false) => queryable.OrderBy(r => r.DataSource ?? ""),
            ("datasource", true) => queryable.OrderByDescending(r => r.DataSource ?? ""),
            ("createdtime", false) => queryable.OrderBy(r => r.CreatedTime),
            ("createdtime", true) => queryable.OrderByDescending(r => r.CreatedTime),
            ("updatedtime", false) => queryable.OrderBy(r => r.UpdatedTime),
            ("updatedtime", true) => queryable.OrderByDescending(r => r.UpdatedTime),
            _ => isDescending
                ? queryable.OrderByDescending(r => r.CreatedTime)
                : queryable.OrderBy(r => r.CreatedTime)
        };
    }

    /// <summary>生产模式 Key → 显示名：配置表 map 优先，兜底 ProcessKeys 规范中文（未知值原样返回）</summary>
    private static string ProcessDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? processNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && processNameMap != null && processNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return ProcessKeys.ToChinese(keyOrName) ?? "";
    }

    /// <summary>
    /// 检验项归一为规范工段 Key（2026-12-15）：兼容工段 Key / 历史枚举名（VisualInspection）/ 中文名。
    /// </summary>
    private static string? NormalizeInspectionSectionKey(string? sectionName)
        => SectionKeys.ToKey(sectionName) ?? InspectionItemDefs.ToSectionKey(sectionName);

    /// <summary>
    /// 所选生产模式是否包含指定检验项（2026-12-15）：与扫码端「生产模式不含该检验项不能报工」同口径，
    /// 过程检验与成品检验一律适用。
    /// </summary>
    private static bool ModeContainsInspectionItem(ProcessGroup pg, string? sectionName)
    {
        var itemKey = NormalizeInspectionSectionKey(sectionName);
        return itemKey != null && pg.GetSectionSequence(itemKey).HasValue;
    }

    /// <summary>构造「生产模式不包含检验项」的错误文案（2026-12-15）</summary>
    private static string BuildModeMissingInspectionItemMessage(
        string? processName, string? sectionName, IReadOnlyDictionary<string, string>? processNameMap = null)
    {
        var itemKey = NormalizeInspectionSectionKey(sectionName);
        var modeText = ProcessDisplayText(processName, processNameMap);
        var itemText = SectionKeys.ToChinese(itemKey ?? sectionName) ?? sectionName ?? "";
        return $"生产模式「{modeText}」不包含检验项「{itemText}」，不能提交检验记录";
    }
}
