using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Core.Interfaces.Scheduling;
using MES.Data;
using MES.Data.Entities.Order;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;
using MES.Services.Helpers;
using MES.Services.Extensions;
using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;
using System.Text;

namespace MES.Services.Batch;

public class BatchService : IBatchService
{
    /// <summary>无对应工单时的工单号占位符（统一引用公共哨兵常量）</summary>
    private const string NotWorkOrder = WorkOrderNoSentinel.NotWorkOrder;

    /// <summary>执行匹配派生字段：错误 Key（正常复用 ProductionFlowKeys.Normal，与前端筛选/显示契约一致）</summary>
    private const string ExecutionMatchError = "Error";

    /// <summary>空值筛选哨兵（与前端 ExcelFilter/BatchPlans 的 "__EXCEL_FILTER_NULL__" 一致）</summary>
    private const string FilterNull = "__EXCEL_FILTER_NULL__";

    private readonly AppDbContext _context;
    private readonly ILogger<BatchService> _logger;
    private readonly IProductionRecordService _productionRecordService;
    private readonly IConfigParameterService _configService;
    private readonly IWorkOrderExecutionService _workOrderExecutionService;
    private readonly IOperationLogService _operationLogService;
    private readonly ISectionNameDisplayService _sectionNameDisplay;
    private readonly IProcessDefinitionService _processDefService;
    private readonly IProcessCardColumnDefinitionService _processCardColumnDefinitionService;
    private readonly IProcessCardStyleDefinitionService _processCardStyleDefinitionService;
    private readonly IMemoryCache _cache;
    private readonly IWorkOrderListSummaryRefreshService? _listSummaryService;
    private readonly IAttachmentStorage? _attachmentStorage;
    private readonly IFixedLengthWorkOrderService? _fixedLengthWorkOrderService;
    private readonly INumberingRuleConfigService? _numberingRuleService;
    private readonly IBatchPlanScheduleService? _batchPlanScheduleService;

    public BatchService(AppDbContext context, ILogger<BatchService> logger, IProductionRecordService productionRecordService, IConfigParameterService configService, IWorkOrderExecutionService workOrderExecutionService, IOperationLogService operationLogService, ISectionNameDisplayService sectionNameDisplay, IProcessDefinitionService processDefService, IProcessCardColumnDefinitionService processCardColumnDefinitionService, IProcessCardStyleDefinitionService processCardStyleDefinitionService, IMemoryCache cache, IWorkOrderListSummaryRefreshService? listSummaryService = null, IAttachmentStorage? attachmentStorage = null, IFixedLengthWorkOrderService? fixedLengthWorkOrderService = null, INumberingRuleConfigService? numberingRuleService = null, IBatchPlanScheduleService? batchPlanScheduleService = null)
    {
        _context = context;
        _logger = logger;
        _productionRecordService = productionRecordService;
        _configService = configService;
        _workOrderExecutionService = workOrderExecutionService;
        _operationLogService = operationLogService;
        _sectionNameDisplay = sectionNameDisplay;
        _processDefService = processDefService;
        _processCardColumnDefinitionService = processCardColumnDefinitionService;
        _processCardStyleDefinitionService = processCardStyleDefinitionService;
        _cache = cache;
        _listSummaryService = listSummaryService;
        _attachmentStorage = attachmentStorage;
        _fixedLengthWorkOrderService = fixedLengthWorkOrderService;
        _numberingRuleService = numberingRuleService;
        _batchPlanScheduleService = batchPlanScheduleService;
    }

    private async Task TryRefreshExecutionSummaryAsync(string? workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo) || workOrderNo == NotWorkOrder) return;
        try
        {
            await _workOrderExecutionService.RefreshByWorkOrderNosAsync(new List<string> { workOrderNo });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "工单执行状况刷新失败（不影响主流程）: WorkOrderNo={WorkOrderNo}", workOrderNo);
        }

        // 批次计划薄表刷新（该工单下全部活跃批次；新批次补自动行、完成/删除批次清行）
        if (_batchPlanScheduleService != null)
        {
            try
            {
                await _batchPlanScheduleService.RefreshByWorkOrderNosAsync(new[] { workOrderNo });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "批次计划刷新失败（不影响主流程）: WorkOrderNo={WorkOrderNo}", workOrderNo);
            }
        }
    }

    private async Task TryRefreshBatchPlanByBatchIdAsync(int batchId)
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

    /// <summary>
    /// 用料计划总览读模型刷新（批次完成/有效量/状态变更后，其产能工量依赖完成批次有效产出与执行读模型档位）
    /// </summary>
    private async Task TryRefreshListSummaryAsync(string? salesOrderNo)
    {
        if (_listSummaryService == null || string.IsNullOrWhiteSpace(salesOrderNo)) return;
        try
        {
            await _listSummaryService.RefreshBySalesOrderAsync(salesOrderNo);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "用料计划总览刷新失败（不影响主流程）: SalesOrderNo={SalesOrderNo}", salesOrderNo);
        }
    }

    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();

    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        if (!_configMaps.TryGetValue(category, out var map))
        {
            map = await _configService.GetConfigMapAsync(category);
            _configMaps[category] = map;
        }
        return map.GetValueOrDefault(key, defaultValue);
    }

    public async Task<PagedResult<ProductionBatchListDto>> GetPagedAsync(BatchQueryParams query)
    {
        var queryable = _context.ProductionBatches
            .AsNoTracking()
            .AsQueryable();

        // 关联工单状态（工单关注/执行匹配）来源：工单执行状况读模型 WorkOrderExecutionSummary，按工单号关联子查询
        var exec = _context.WorkOrderExecutionSummaries.AsNoTracking();

        // 关键字搜索
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(b =>
                b.ProductionBatchNo.Contains(kw) ||
                b.WorkOrderNo.Contains(kw) ||
                (b.ProcessingOrderNo != null && b.ProcessingOrderNo.Contains(kw)) ||
                b.SalesOrderNo.Contains(kw) ||
                (b.TagNo != null && b.TagNo.Contains(kw)) ||
                b.CreatedBy.Contains(kw) ||
                (b.CurrentGroupName != null && b.CurrentGroupName.Contains(kw)) ||
                (b.CurrentSectionName != null && b.CurrentSectionName.Contains(kw)) ||
                (b.CurrentEquipmentName != null && b.CurrentEquipmentName.Contains(kw)) ||
                (b.CurrentOutsource != null && b.CurrentOutsource.Contains(kw)) ||
                (b.CurrentSpec != null && b.CurrentSpec.Contains(kw)) ||
                (b.NextSectionName != null && b.NextSectionName.Contains(kw)) ||
                (b.CorrespondingSpec != null && b.CorrespondingSpec.Contains(kw)) ||
                (b.NextProcess != null && b.NextProcess.Contains(kw)) ||
                (b.ProductionType != null && b.ProductionType.Contains(kw)) ||
                b.Salesman.Contains(kw) ||
                (b.CustomerShortName != null && b.CustomerShortName.Contains(kw)) ||
                b.MaterialName.Contains(kw) ||
                b.SettlementMethod.Contains(kw) ||
                b.StandardCode.Contains(kw) ||
                b.DeliveryState.Contains(kw) ||
                (b.StandardGrade != null && b.StandardGrade.Contains(kw)) ||
                b.PlantGrade.Contains(kw) ||
                b.Specification.Contains(kw) ||
                b.LengthStatus.Contains(kw) ||
                b.TechnicalRequirements.Contains(kw) ||
                (b.ItemDetails != null && b.ItemDetails.Contains(kw)) ||
                (b.Remark != null && b.Remark.Contains(kw)) ||
                (b.Remark3 != null && b.Remark3.Contains(kw)) ||
                (b.SourceHeatNo != null && b.SourceHeatNo.Contains(kw)) ||
                (b.SourceName != null && b.SourceName.Contains(kw)) ||
                (b.SourceInventoryBatchNo != null && b.SourceInventoryBatchNo.Contains(kw)) ||
                (b.SourceSpecification != null && b.SourceSpecification.Contains(kw)) ||
                (b.SourceLengthStatus != null && b.SourceLengthStatus.Contains(kw)) ||
                (b.Remark2 != null && b.Remark2.Contains(kw)) ||
                (b.UpdatedBy != null && b.UpdatedBy.Contains(kw)) ||
                (b.SourcePlantGrade != null && b.SourcePlantGrade.Contains(kw)) ||
                (b.SourceProductionNo != null && b.SourceProductionNo.Contains(kw)) ||
                (b.ManufacturingStatus != null && b.ManufacturingStatus.Contains(kw)) ||
                (b.SourceRemark != null && b.SourceRemark.Contains(kw)));
        }

        // 筛选条件
        if (!string.IsNullOrEmpty(query.WorkOrderNo))
            queryable = queryable.Where(b => b.WorkOrderNo.Contains(query.WorkOrderNo));

        if (!string.IsNullOrEmpty(query.Status) && Enum.TryParse<BatchStatus>(query.Status, out var batchStatus))
            queryable = queryable.Where(b => b.Status == batchStatus);

        if (!string.IsNullOrEmpty(query.TagNo))
            queryable = queryable.Where(b => b.TagNo != null && b.TagNo.Contains(query.TagNo));

        if (!string.IsNullOrEmpty(query.ProductionBatchNo))
            queryable = queryable.Where(b => b.ProductionBatchNo.Contains(query.ProductionBatchNo));
        if (!string.IsNullOrEmpty(query.SalesOrderNo))
            queryable = queryable.Where(b => b.SalesOrderNo.Contains(query.SalesOrderNo));

        // 处理 Salesman/CustomerShortName 筛选（直接从 ProductionBatch 快照字段筛选，
        // 无需通过 CustomerProfile，SalesOrder 已有独立快照字段）
        if (query.Filters != null)
        {
            var salesmanFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("Salesman", StringComparison.OrdinalIgnoreCase));
            if (salesmanFilter != null && salesmanFilter.Values?.Count > 0)
            {
                queryable = queryable.Where(b => salesmanFilter.Values.Contains(b.Salesman));
                query.Filters.Remove(salesmanFilter);
            }

            var customerShortNameFilter = query.Filters.FirstOrDefault(f => f.Field.Equals("CustomerShortName", StringComparison.OrdinalIgnoreCase));
            if (customerShortNameFilter != null && customerShortNameFilter.Values?.Count > 0)
            {
                var customerShortNameValues = customerShortNameFilter.Values;
                queryable = queryable.Where(b => b.CustomerShortName != null && customerShortNameValues.Contains(b.CustomerShortName));
                query.Filters.Remove(customerShortNameFilter);
            }
        }

        // 开卡日期范围筛选：To 端含当天（2026-12-27 由「登记日期 CreatedTime」改为「开卡日期 OpeningDate」，参数名保持不变）
        if (query.StartDateFrom.HasValue)
            queryable = queryable.Where(b => b.OpeningDate >= query.StartDateFrom.Value);
        if (query.StartDateTo.HasValue)
            queryable = queryable.Where(b => b.OpeningDate < query.StartDateTo.Value.AddDays(1));

        // ===== 关联工单状态派生字段筛选（工单关注 ScheduleStage / 执行匹配 ExecutionMatch） =====
        // 非实体属性，ApplyFilters 反射无法处理，需拦截后按关联子查询过滤
        // 工单关注档位：null=略（工单号=非工单）、-1=无此工单（摘要表无该工单）、0~4=工单暂停/工单完成/原料锁定/生产执行/成品检验
        var derivedStageFilter = query.Filters?.FirstOrDefault(f => f.Field.Equals("ScheduleStage", StringComparison.OrdinalIgnoreCase));
        if (derivedStageFilter != null && derivedStageFilter.Operator == "in" && derivedStageFilter.Values?.Count > 0)
        {
            query.Filters!.Remove(derivedStageFilter);
            var stageVals = derivedStageFilter.Values.Where(v => int.TryParse(v, out _)).Select(int.Parse).ToList();
            var hasLue = derivedStageFilter.Values.Contains("略", StringComparer.Ordinal);
            var hasNoWo = derivedStageFilter.Values.Contains("-1", StringComparer.Ordinal);
            queryable = queryable.Where(b =>
                (stageVals.Count > 0 && exec.Where(e => e.WorkOrderNo == b.WorkOrderNo && stageVals.Contains(e.ScheduleStage)).Any())
                || (hasLue && b.WorkOrderNo == NotWorkOrder)
                || (hasNoWo && b.WorkOrderNo != NotWorkOrder && !exec.Where(e => e.WorkOrderNo == b.WorkOrderNo).Any()));
        }

        // 执行匹配：错误=工单关注为"无此工单"，或工单关注为"工单完成"但批次现执行状态≠完成；其余正常
        // 强制完成批次一律视为正常（与列表显示口径一致）
        var derivedMatchFilter = query.Filters?.FirstOrDefault(f => f.Field.Equals("ExecutionMatch", StringComparison.OrdinalIgnoreCase));
        if (derivedMatchFilter != null && derivedMatchFilter.Operator == "in" && derivedMatchFilter.Values?.Count > 0)
        {
            query.Filters!.Remove(derivedMatchFilter);
            var hasError = derivedMatchFilter.Values.Contains(ExecutionMatchError, StringComparer.Ordinal);
            var hasNormal = derivedMatchFilter.Values.Contains(ProductionFlowKeys.Normal, StringComparer.Ordinal);
            queryable = queryable.Where(b =>
                (hasError && !b.IsForceCompleted && (
                    (b.WorkOrderNo != NotWorkOrder && !exec.Where(e => e.WorkOrderNo == b.WorkOrderNo).Any())
                    || (b.WorkOrderNo != NotWorkOrder && exec.Where(e => e.WorkOrderNo == b.WorkOrderNo && e.ScheduleStage == 1).Any() && b.Status != BatchStatus.Completed)))
                || (hasNormal && (b.IsForceCompleted || !(
                    (b.WorkOrderNo != NotWorkOrder && !exec.Where(e => e.WorkOrderNo == b.WorkOrderNo).Any())
                    || (b.WorkOrderNo != NotWorkOrder && exec.Where(e => e.WorkOrderNo == b.WorkOrderNo && e.ScheduleStage == 1).Any() && b.Status != BatchStatus.Completed)))));
        }

        // 支数均衡筛选：强制完成批次一律视为「正常」（与列表显示口径一致）
        var derivedBalanceFilter = query.Filters?.FirstOrDefault(f => f.Field.Equals("QuantityBalance", StringComparison.OrdinalIgnoreCase));
        if (derivedBalanceFilter != null && derivedBalanceFilter.Operator == "in" && derivedBalanceFilter.Values?.Count > 0)
        {
            query.Filters!.Remove(derivedBalanceFilter);
            var hasNormal = derivedBalanceFilter.Values.Contains(nameof(BatchQuantityBalanceStatus.Normal), StringComparer.OrdinalIgnoreCase);
            var hasDoubt = derivedBalanceFilter.Values.Contains(nameof(BatchQuantityBalanceStatus.Doubt), StringComparer.OrdinalIgnoreCase);
            queryable = queryable.Where(b =>
                (hasNormal && (b.IsForceCompleted || b.QuantityBalance == BatchQuantityBalanceStatus.Normal))
                || (hasDoubt && !b.IsForceCompleted && b.QuantityBalance == BatchQuantityBalanceStatus.Doubt));
        }

        // 是否存疑筛选：强制完成批次一律视为「正常」（与列表显示口径一致）
        var derivedCutDoubtFilter = query.Filters?.FirstOrDefault(f => f.Field.Equals("CutDoubt", StringComparison.OrdinalIgnoreCase));
        if (derivedCutDoubtFilter != null && derivedCutDoubtFilter.Operator == "in" && derivedCutDoubtFilter.Values?.Count > 0)
        {
            query.Filters!.Remove(derivedCutDoubtFilter);
            var hasNormal = derivedCutDoubtFilter.Values.Contains(nameof(CutDoubtType.Normal), StringComparer.OrdinalIgnoreCase);
            var hasMismatch = derivedCutDoubtFilter.Values.Contains(nameof(CutDoubtType.QuantityMismatch), StringComparer.OrdinalIgnoreCase);
            var hasMissing = derivedCutDoubtFilter.Values.Contains(nameof(CutDoubtType.MissingRecords), StringComparer.OrdinalIgnoreCase);
            queryable = queryable.Where(b =>
                (hasNormal && (b.IsForceCompleted || b.CutDoubt == CutDoubtType.Normal))
                || (hasMismatch && !b.IsForceCompleted && b.CutDoubt == CutDoubtType.QuantityMismatch)
                || (hasMissing && !b.IsForceCompleted && b.CutDoubt == CutDoubtType.MissingRecords));
        }

        // ===== 流转判定派生字段拦截（内存路径，依赖 6 表复杂计算，无法 SQL 下推） =====
        // 命中条件：Filters 含 FlowJudgment 筛选（in 正常/疑问）或 SortBy=FlowJudgment；命中后移出通用筛选，改走内存分页
        var flowFilter = query.Filters?.FirstOrDefault(f => f.Field.Equals("FlowJudgment", StringComparison.OrdinalIgnoreCase));
        var needFlowFilter = flowFilter != null && flowFilter.Operator == "in" && flowFilter.Values?.Count > 0;
        if (flowFilter != null)
            query.Filters!.Remove(flowFilter);

        // 通用筛选
        queryable = queryable.ApplyFilters(query.Filters);

        // ===== 排序 =====
        // 关联工单状态派生字段（非实体属性，ApplySort 反射无法处理）按关联子查询排序
        // 工单关注：档位在后（升序 0-4 在前，略=5 无此工单=6 排最后）；执行匹配：错误在前（错误=0 正常=1）
        var sortBy = query.SortBy;
        var needFlowSort = sortBy.Equals("FlowJudgment", StringComparison.OrdinalIgnoreCase);
        var needFlowPath = needFlowSort || needFlowFilter;
        // 流转判定排序走内存路径（下方分页分支），SQL 层不执行排序
        if (!needFlowSort && sortBy.Equals("ScheduleStage", StringComparison.OrdinalIgnoreCase))
        {
            queryable = query.IsDescending
                ? queryable.OrderByDescending(b => b.WorkOrderNo == NotWorkOrder ? 5 : (exec.Where(e => e.WorkOrderNo == b.WorkOrderNo).Select(e => (int?)e.ScheduleStage).FirstOrDefault() ?? 6))
                : queryable.OrderBy(b => b.WorkOrderNo == NotWorkOrder ? 5 : (exec.Where(e => e.WorkOrderNo == b.WorkOrderNo).Select(e => (int?)e.ScheduleStage).FirstOrDefault() ?? 6));
        }
        else if (!needFlowSort && sortBy.Equals("ExecutionMatch", StringComparison.OrdinalIgnoreCase))
        {
            // 强制完成批次视为正常（错误档 0 / 正常档 1）
            queryable = query.IsDescending
                ? queryable.OrderByDescending(b =>
                    (!b.IsForceCompleted && (
                        (b.WorkOrderNo != NotWorkOrder && !exec.Where(e => e.WorkOrderNo == b.WorkOrderNo).Any())
                        || (b.WorkOrderNo != NotWorkOrder && exec.Where(e => e.WorkOrderNo == b.WorkOrderNo && e.ScheduleStage == 1).Any() && b.Status != BatchStatus.Completed)))
                        ? 0 : 1)
                : queryable.OrderBy(b =>
                    (!b.IsForceCompleted && (
                        (b.WorkOrderNo != NotWorkOrder && !exec.Where(e => e.WorkOrderNo == b.WorkOrderNo).Any())
                        || (b.WorkOrderNo != NotWorkOrder && exec.Where(e => e.WorkOrderNo == b.WorkOrderNo && e.ScheduleStage == 1).Any() && b.Status != BatchStatus.Completed)))
                        ? 0 : 1);
        }
        else if (!needFlowSort && sortBy.Equals("manufacturingitem", StringComparison.OrdinalIgnoreCase))
        {
            // 制造物品（OrderMatch 存字符串）：按枚举展示顺序 备料(Stock)→订单成品(Order)→临界成品(Critical) 排序
            queryable = query.IsDescending
                ? queryable.OrderByDescending(b => b.ManufacturingItem == OrderMatch.Stock ? 0 : b.ManufacturingItem == OrderMatch.Order ? 1 : 2)
                : queryable.OrderBy(b => b.ManufacturingItem == OrderMatch.Stock ? 0 : b.ManufacturingItem == OrderMatch.Order ? 1 : 2);
        }
        else if (!needFlowSort)
        {
            queryable = queryable.ApplySort(query.SortBy, query.IsDescending);
        }

        // ===== 分页：流转判定需内存路径（筛选/排序），其余走 SQL 分页 =====
        if (needFlowPath)
        {
            // 内存路径：全量加载 → 批量算流转判定 → 内存筛选 → 内存排序（疑问在前） → 内存分页
            var allItems = await queryable.ToListAsync();
            var flowMap = await BuildFlowJudgmentMapAsync(allItems.Select(b => b.Id).ToList());
            string FlowJudgmentOf(int id) => flowMap.TryGetValue(id, out var fj) ? fj.Judgment : ProductionFlowKeys.Normal;

            if (needFlowFilter)
            {
                var flowValues = flowFilter!.Values!;
                allItems = allItems
                    .Where(b => flowValues.Contains(FlowJudgmentOf(b.Id), StringComparer.OrdinalIgnoreCase))
                    .ToList();
            }

            if (needFlowSort)
            {
                // 疑问在前（0）正常在后（1），与执行匹配同向；同档按 Id 稳定
                allItems = query.IsDescending
                    ? allItems.OrderByDescending(b => FlowJudgmentOf(b.Id) == ProductionFlowKeys.Doubt ? 0 : 1).ThenByDescending(b => b.Id).ToList()
                    : allItems.OrderBy(b => FlowJudgmentOf(b.Id) == ProductionFlowKeys.Doubt ? 0 : 1).ThenBy(b => b.Id).ToList();
            }

            var totalCountFlow = allItems.Count;
            var flowItems = allItems.Skip(query.Skip).Take(query.PageSize).ToList();

            var summaryMapFlow = await LoadScheduleStageMapAsync();
            var flowMappedItems = MapBatchList(flowItems, summaryMapFlow, flowMap);
            return new PagedResult<ProductionBatchListDto>
            {
                Items = flowMappedItems,
                TotalCount = totalCountFlow,
                PageIndex = query.PageIndex,
                PageSize = query.PageSize
            };
        }

        var totalCount = await queryable.CountAsync();
        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .ToListAsync();

        // 关联工单状态映射：一次加载全量 WorkOrderNo→ScheduleStage（避免逐条 N+1；同一工单号摘要仅一条）
        var summaryMap = await LoadScheduleStageMapAsync();

        // 流转判定映射：规则1（日期归因）+ 规则2（生产模式不跳档）+ 规则3（变形类无主工段）+ 入库特判，按页面批次一次批量计算
        var flowJudgmentMap = await BuildFlowJudgmentMapAsync(items.Select(b => b.Id).ToList());

        var mappedItems = MapBatchList(items, summaryMap, flowJudgmentMap);

        return new PagedResult<ProductionBatchListDto>
        {
            Items = mappedItems,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 批次列表 DTO 映射：关联工单状态（ScheduleStage/ExecutionMatch）+ 流转判定（FlowJudgment / FlowJudgmentReason）
    /// </summary>
    private static List<ProductionBatchListDto> MapBatchList(
        IEnumerable<ProductionBatch> items,
        Dictionary<string, int> summaryMap,
        Dictionary<int, (string Judgment, string? Reason)> flowJudgmentMap)
    {
        return items.Select(b => new ProductionBatchListDto
        {
            Id = b.Id,
            ProductionBatchNo = b.ProductionBatchNo,
            TagNo = b.TagNo,
            OpeningDate = b.OpeningDate,
            CreatedTime = b.CreatedTime,
            UpdatedTime = b.UpdatedTime,
            WorkOrderNo = b.WorkOrderNo,
            ProcessingOrderNo = b.ProcessingOrderNo,
            SalesOrderNo = b.SalesOrderNo,
            ProductionType = EnumHelper.TryParse<MES.Core.Enums.ProductionType>(b.ProductionType),
            ManufacturingItem = b.ManufacturingItem,
            Status = b.Status,
            IsForceCompleted = b.IsForceCompleted,
            ProductionRatio = b.ProductionRatio,
            CurrentExecDate = b.CurrentExecDate,
            CurrentGroupName = b.CurrentGroupName,
            CurrentSectionName = b.CurrentSectionName,
            CurrentEquipmentName = b.CurrentEquipmentName,
            CurrentOutsource = b.CurrentOutsource,
            CurrentSpec = b.CurrentSpec,
            NextSectionName = b.NextSectionName,
            CorrespondingSpec = b.CorrespondingSpec,
            NextProcess = b.NextProcess,
            CurrentSectionCompleted = b.CurrentSectionCompleted,
            RemainingWorkDays = b.RemainingWorkDays,
            TotalWorkDays = b.TotalWorkDays,
            CurrentValidQty = b.CurrentValidQty,
            CurrentValidWeight = b.CurrentValidWeight,
            CreatedBy = b.CreatedBy,
            UpdatedBy = b.UpdatedBy,
            SignDate = b.SignDate,
            Salesman = b.Salesman,
            CustomerShortName = b.CustomerShortName,
            DeliveryDate = b.DeliveryDate,
            DelayPenalty = b.DelayPenalty,
            MaterialName = b.MaterialName,
            SettlementMethod = EnumHelper.TryParse<SettlementMethod>(b.SettlementMethod),
            StandardCode = b.StandardCode,
            DeliveryState = EnumHelper.TryParse<DeliveryState>(b.DeliveryState),
            DeliveryStateAppendix = b.DeliveryStateAppendix,
            ManufacturingStatus = !string.IsNullOrEmpty(b.ManufacturingStatus) && Enum.TryParse<DeliveryState>(b.ManufacturingStatus, out var ms) ? ms : null,
            ManufacturingStatusAppendix = b.ManufacturingStatusAppendix,
            StandardGrade = b.StandardGrade,
            PlantGrade = b.PlantGrade,
            Specification = b.Specification,
            LengthStatus = EnumHelper.TryParse<LengthStatus>(b.LengthStatus),
            TotalQuantity = b.TotalQuantity,
            TotalMeters = b.TotalMeters,
            TotalWeight = b.TotalWeight,
            ProductUnitWeight = b.ProductUnitWeight,
            TechnicalRequirements = b.TechnicalRequirements,
            Remark = b.Remark,
            SourceHeatNo = b.SourceHeatNo,
            TotalItemCount = b.TotalItemCount,
            SourceSpecification = b.SourceSpecification,
            InputQuantity = b.InputQuantity,
            InputWeight = b.InputWeight,
            Remark2 = b.Remark2,
            Remark3 = b.Remark3,
            SourceMaterialType = b.SourceMaterialType,
            SourceName = b.SourceName,
            CutRequirement = b.CutRequirement,
            CutExecution = b.CutExecution,
            ProcessInspectionDefectQty = b.ProcessInspectionDefectQty,
            CutQuantity = b.CutQuantity,
            UncutRemainderRemark = b.UncutRemainderRemark,
            // 强制完成：人控短路，是否存疑一律视为「正常」
            CutDoubt = b.IsForceCompleted ? CutDoubtType.Normal : b.CutDoubt,
            OuterDiameterNegative = b.OuterDiameterNegative,
            OuterDiameterPositive = b.OuterDiameterPositive,
            WallThicknessNegative = b.WallThicknessNegative,
            WallThicknessPositive = b.WallThicknessPositive,
            MinLength = b.MinLength,
            MaxLength = b.MaxLength,
            SourceInventoryBatchNo = b.SourceInventoryBatchNo,
            SourcePlantGrade = b.SourcePlantGrade,
            SourceUnitWeight = b.SourceUnitWeight,
            InputType = b.InputType,
            SourceLengthStatus = EnumHelper.TryParse<MES.Core.Enums.LengthStatus>(b.SourceLengthStatus),
            SourceProductionNo = b.SourceProductionNo,
            TheoreticalOutputQty = b.TheoreticalOutputQty,
            PreLossOutputQty = b.PreLossOutputQty,
            TheoreticalOutputWeight = b.TheoreticalOutputWeight,
            TheoreticalUnitWeight = b.TheoreticalUnitWeight,
            RealtimeTheoreticalOutputQty = b.RealtimeTheoreticalOutputQty,
            RealtimePreLossOutputQty = b.RealtimePreLossOutputQty,
            RealtimeTheoreticalOutputWeight = b.RealtimeTheoreticalOutputWeight,
            RealtimeTheoreticalDefectQty = b.RealtimeTheoreticalDefectQty,
            RealtimeTheoreticalDefectWeight = b.RealtimeTheoreticalDefectWeight,
            // 强制完成：人控短路，支数均衡一律视为「正常」
            QuantityBalance = b.IsForceCompleted ? BatchQuantityBalanceStatus.Normal : b.QuantityBalance,
            ScheduleStage = b.WorkOrderNo == NotWorkOrder ? null
                : summaryMap.TryGetValue(b.WorkOrderNo, out var batchStage) ? batchStage : -1,
            // 强制完成：人控短路，执行匹配一律视为「正常」
            ExecutionMatch = b.IsForceCompleted ? ProductionFlowKeys.Normal
                : b.WorkOrderNo == NotWorkOrder ? ProductionFlowKeys.Normal
                : (!summaryMap.TryGetValue(b.WorkOrderNo, out var matchStage) || (matchStage == 1 && b.Status != BatchStatus.Completed)) ? ExecutionMatchError : ProductionFlowKeys.Normal,
            // 强制完成：人控短路，流转判定一律视为「正常」（原因置空）
            FlowJudgment = b.IsForceCompleted ? ProductionFlowKeys.Normal
                : flowJudgmentMap.TryGetValue(b.Id, out var flow) ? flow.Judgment : ProductionFlowKeys.Normal,
            FlowJudgmentReason = b.IsForceCompleted ? null
                : flowJudgmentMap.TryGetValue(b.Id, out var flowReason) ? flowReason.Reason : null
        }).ToList();
    }

    public async Task<ProductionBatchDetailDto> GetByIdAsync(int id)
    {
        var entity = await _context.ProductionBatches
            .AsNoTracking()
            .Include(b => b.ProcessGroups.OrderBy(pg => pg.SequenceNumber))
            .Include(b => b.ProductionBatchInventories)
                .ThenInclude(pbi => pbi.InventoryBatch)
                .ThenInclude(ib => ib!.Warehouse)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (entity == null)
            throw new BusinessException($"生产批次不存在 (Id={id})");

        var dto = ToDetailDto(entity);

        return dto;
    }

    public async Task<ProductionBatchDetailDto> GetByBatchNoAsync(string batchNo)
    {
        var entity = await _context.ProductionBatches
            .AsNoTracking()
            .Include(b => b.ProcessGroups.OrderBy(pg => pg.SequenceNumber))
            .Include(b => b.ProductionBatchInventories)
                .ThenInclude(pbi => pbi.InventoryBatch)
                .ThenInclude(ib => ib!.Warehouse)
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == batchNo);

        if (entity == null)
            throw new BusinessException($"生产批次不存在 (ProductionBatchNo={batchNo})");

        var dto = ToDetailDto(entity);

        return dto;
    }

    /// <summary>首页生产批号候选搜索的最小关键字长度（归一化后）</summary>
    private const int BatchSearchMinKeywordLength = 3;

    /// <summary>生产批号归一化：去连字符、去空格（不猜编号规则）</summary>
    private static string NormalizeBatchNo(string? value)
        => (value ?? string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty);

    public async Task<List<BatchProgressSearchItemDto>> SearchByBatchNoAsync(string keyword, int limit = 20)
    {
        var norm = NormalizeBatchNo(keyword?.Trim());
        if (norm.Length < BatchSearchMinKeywordLength)
            return new List<BatchProgressSearchItemDto>();
        if (limit <= 0) limit = 20;

        // 归一化后做包含匹配：兼容「漏连字符 / 多空格 / 大小写」（如 26120011 ≈ 2612-0011）。
        // SQL Server 默认 CI collation，Contains 大小写不敏感；EF 将 Replace 翻译为 SQL REPLACE。
        return await _context.ProductionBatches.AsNoTracking()
            .Where(b => b.ProductionBatchNo.Replace("-", "").Replace(" ", "").Contains(norm))
            .OrderByDescending(b => b.ProductionBatchNo.Replace("-", "").Replace(" ", "") == norm)
            .ThenByDescending(b => b.ProductionBatchNo)
            .Take(limit)
            .Select(b => new BatchProgressSearchItemDto
            {
                Id = b.Id,
                ProductionBatchNo = b.ProductionBatchNo,
                WorkOrderNo = b.WorkOrderNo,
                CreatedTime = b.CreatedTime,
                IsExactMatch = b.ProductionBatchNo.Replace("-", "").Replace(" ", "") == norm,
            })
            .ToListAsync();
    }

    public async Task<AdjacentBatchDto> GetAdjacentBatchAsync(int currentId)
    {
        // 获取所有批次ID（按创建时间排序），找到当前批次的相邻记录
        var allIds = await _context.ProductionBatches
            .AsNoTracking()
            .OrderBy(b => b.CreatedTime)
            .ThenBy(b => b.Id)
            .Select(b => new { b.Id, b.ProductionBatchNo })
            .ToListAsync();

        var currentIndex = allIds.FindIndex(x => x.Id == currentId);
        if (currentIndex < 0)
            return new AdjacentBatchDto();

        return new AdjacentBatchDto
        {
            PrevId = currentIndex > 0 ? allIds[currentIndex - 1].Id : null,
            PrevBatchNo = currentIndex > 0 ? allIds[currentIndex - 1].ProductionBatchNo : null,
            NextId = currentIndex < allIds.Count - 1 ? allIds[currentIndex + 1].Id : null,
            NextBatchNo = currentIndex < allIds.Count - 1 ? allIds[currentIndex + 1].ProductionBatchNo : null
        };
    }

    public async Task<ProductionBatchListDto> CreateAsync(CreateProductionBatchRequest request)
    {
        // 生成生产批号（规则为「编辑」时可手工录入）
        var batchNo = await ResolveCreateBatchNoAsync(request.ProductionBatchNo);

        // 对外加工批次不走工单链路（来料来自对外加工库台账，工单号按「非工单」口径维护）
        var isExternalProcessing = request.ProductionType == MES.Core.Enums.ProductionType.ExternalProcessing;

        // 工单号验证：非空；NotWorkOrder跳过；其他值必须在工单表中存在（对外加工批次跳过）
        WoEntity? workOrder = null;
        if (!isExternalProcessing)
        {
            if (string.IsNullOrWhiteSpace(request.WorkOrderNo))
                throw new BusinessException("工单号不能为空（无对应工单请填写「非工单」）");

            if (request.WorkOrderNo != NotWorkOrder)
            {
                workOrder = await _context.WorkOrders
                    .FirstOrDefaultAsync(w => w.WorkOrderNo == request.WorkOrderNo);

                if (workOrder == null)
                    throw new BusinessException($"工单不存在 (WorkOrderNo={request.WorkOrderNo})");
            }
        }

        // ========== 统一必填（两路径共用） ==========

        // 生产类型 / 制造物品
        if (request.ProductionType == null)
            throw new BusinessException("生产类型不能为空");
        if (request.ManufacturingItem == null)
            throw new BusinessException("制造物品不能为空");
        // 对外加工虽有「非工单」口径，但制造物品仅允许订单成品/临界成品（与前端 ValidManufacturingItems 一致）
        if (isExternalProcessing && request.ManufacturingItem == OrderMatch.Stock)
            throw new BusinessException("对外加工批次的制造物品不能为「备料」");

        // 工单规格必填
        if (string.IsNullOrWhiteSpace(request.PlantGrade))
            throw new BusinessException("工厂牌号不能为空");
        if (string.IsNullOrWhiteSpace(request.Specification))
            throw new BusinessException("规格不能为空");
        if (request.DeliveryState == null)
            throw new BusinessException("交货状态不能为空");
        if (request.ManufacturingStatus == null)
            throw new BusinessException("制造状态不能为空");
        if (request.MaterialName == null)
            throw new BusinessException("物料名称不能为空");
        // 长度状态：允许为空（2026-10-16 起不再必填）
        // 非工单不校验总重量/总支数（对外加工批次按非工单口径，不校验）
        if (!isExternalProcessing && request.WorkOrderNo != NotWorkOrder)
        {
            if (request.TotalWeight == null || request.TotalWeight <= 0)
                throw new BusinessException("总重量必须大于0");
            if (request.LengthStatus.IsFixedFamily() && (request.TotalQuantity == null || request.TotalQuantity <= 0))
                throw new BusinessException("总支数（定尺时必须大于0）");
        }
        // 制成倍数必须大于0
        if (request.ProductionRatio <= 0)
            throw new BusinessException("制成倍数必须大于0");

        // ========== 投料来源明细处理 ==========
        // 如果有 SourceItems，用其汇总值覆盖单字段来源
        if (request.SourceItems != null && request.SourceItems.Count > 0)
        {
            await ValidateSourceItemsAsync(request.SourceItems, null);
            EnsureExternalProcessingTypeMatchesSources(request.SourceItems, isExternalProcessing);
            request.InputQuantity = request.SourceItems.Sum(s => s.InputQuantity);
            request.InputWeight = request.SourceItems.Sum(s => s.InputWeight);
            // 投料类型后端权威推导：含仓库投料行 → 仓库投料；纯拆分 → 编号拆分
            // ⚠️ CreateProductionBatchRequest.InputType 默认值为 SplitFromNumber，调用方漏赋值会错落成「编号拆分」
            request.InputType = DeriveInputType(request.SourceItems);
        }

        // ========== 批次头「投料信息」以仓库/出库为准（2026-11-08） ==========
        // 原料类型 / 炉号 / 工厂牌号统一取「首条仓库投料行」对应库存批次的快照，
        // 防止前端传值与仓库口径漂移（无仓库行=纯编号拆分，保持来源继承逻辑）。
        if (request.SourceItems != null && request.SourceItems.Count > 0)
        {
            var headSource = await ResolveHeadSourceFromWarehouseAsync(request.SourceItems);
            if (headSource.HasValue)
            {
                if (headSource.Value.MaterialForm.HasValue)
                    request.SourceMaterialType = headSource.Value.MaterialForm;
                request.SourceHeatNo = headSource.Value.HeatNo;
                request.SourcePlantGrade = headSource.Value.PlantGrade;
            }

            // 对外加工批次：来料信息取自首条对外加工投料行的台账批次
            if (isExternalProcessing)
            {
                var entHead = await ResolveHeadSourceFromEntrustedAsync(request.SourceItems);
                if (entHead.HasValue)
                {
                    if (entHead.Value.MaterialForm.HasValue)
                        request.SourceMaterialType = entHead.Value.MaterialForm;
                    request.SourcePlantGrade = entHead.Value.PlantGrade;
                    request.SourceSpecification = entHead.Value.Specification;
                    if (!string.IsNullOrEmpty(entHead.Value.EntrustedBatchNo))
                        request.SourceInventoryBatchNo = entHead.Value.EntrustedBatchNo;
                }
            }
        }

        // 仓库来源必填
        if (string.IsNullOrWhiteSpace(request.SourcePlantGrade))
            throw new BusinessException("仓库工厂牌号不能为空");
        if (string.IsNullOrWhiteSpace(request.SourceSpecification))
            throw new BusinessException("仓库规格不能为空");
        if (request.InputWeight == null || request.InputWeight <= 0)
            throw new BusinessException("领料重量必须大于0");
        if (request.InputQuantity == null || request.InputQuantity <= 0)
            throw new BusinessException("领料支数必须大于0");

        // 工厂牌号验证（高代低）——对外加工来料为客供料，不校验工单牌号替代关系
        if (!isExternalProcessing && !GradeSubstitutes.IsSubstitutable(request.PlantGrade, request.SourcePlantGrade))
            throw new BusinessException("仓库工厂牌号与工单工厂牌号不一致，且不可替代（仅允许高代低）");

        // ========== 有工单路径额外验证（对外加工批次按非工单口径，跳过） ==========
        if (!isExternalProcessing && request.WorkOrderNo != NotWorkOrder)
        {
            if (request.SettlementMethod == null)
                throw new BusinessException("结算方式不能为空");
            if (string.IsNullOrWhiteSpace(request.StandardCode))
                throw new BusinessException("产品标准编码不能为空");
            if (request.TechnicalRequirements == null)
                throw new BusinessException("技术要求不能为空");
        }

        // ========== 制造状态与制造物品业务规则（对外加工批次不校验） ==========
        // 订单成品：制造状态=交货状态 且 制态附录=交态附录
        // 临界成品：至少一个不等（制造状态≠交货状态 或 制态附录≠交态附录）
        // 备料：不校验
        if (!isExternalProcessing)
        {
            var effectiveDeliveryStateForRule = request.DeliveryState ?? workOrder?.DeliveryState;
            var effectiveDeliveryAppendixForRule = NormalizeAppendix(request.DeliveryStateAppendix ?? workOrder?.DeliveryStateAppendix);
            var effectiveMfgAppendixForRule = NormalizeAppendix(request.ManufacturingStatusAppendix);
            var createStatusEqual = request.ManufacturingStatus == effectiveDeliveryStateForRule;
            var createAppendixEqual = string.Equals(effectiveMfgAppendixForRule, effectiveDeliveryAppendixForRule, StringComparison.Ordinal);
            if (request.ManufacturingItem == OrderMatch.Order)
            {
                if (!createStatusEqual)
                    throw new BusinessException("制造物品为「订单成品」时，制造状态必须等于交货状态");
                if (!createAppendixEqual)
                    throw new BusinessException("制造物品为「订单成品」时，制态附录必须等于交态附录");
            }
            else if (request.ManufacturingItem == OrderMatch.Critical)
            {
                if (createStatusEqual && createAppendixEqual)
                    throw new BusinessException("制造物品为「临界成品」时，制造状态与制态附录不能同时等于交货状态与交态附录");
            }
        }

        // 技术要求快照来源：按「源订单号 + 工单项次首个序号」反查订单技术要求（非工单/查不到 → null）
        var productRequirement = workOrder == null
            ? null
            : await LoadProductRequirementAsync(workOrder.SalesOrderNo, workOrder.OrderItemIds);

        // 对外加工批次：加工单号由投料（对外加工来料）自动带出（与工单号并列）
        var processingOrderNo = isExternalProcessing && request.SourceItems != null && request.SourceItems.Count > 0
            ? await ResolveEntrustedProcessingOrderNoAsync(request.SourceItems)
            : null;

        var entity = new ProductionBatch
        {
            ProductionBatchNo = batchNo,
            Status = BatchStatus.None,
            TagNo = request.TagNo,
            // 开卡日期（必填不可清空；未传时默认系统当天）
            OpeningDate = (request.OpeningDate ?? DateTime.Today).Date,
            ProductionType = request.ProductionType?.ToString() ?? "",
            ManufacturingItem = request.ManufacturingItem.Value,
            ProductionRatio = request.ProductionRatio,
            IsForceCompleted = false,
            Remark3 = request.Remark3,
            Remark2 = request.Remark2,
            Remark = request.Remark,

            // 仓库来源
            SourceInventoryBatchNo = request.SourceInventoryBatchNo,
            SourceMaterialType = request.SourceMaterialType,
            SourceName = request.SourceName,
            SourceHeatNo = request.SourceHeatNo,
            SourcePlantGrade = request.SourcePlantGrade,
            SourceSpecification = request.SourceSpecification,
            SourceLengthStatus = request.SourceLengthStatus?.ToString(),
            SourceUnitWeight = request.SourceUnitWeight,
            InputQuantity = request.InputQuantity,
            InputWeight = request.InputWeight,
            InputType = request.InputType,
            SourceRemark = request.SourceRemark,
            SourceProductionNo = request.SourceProductionNo,
            // 2026-11-11：有效投料锁死等于领料量（人工不可改；编号拆分余量由系统后续维护）
            CurrentValidQty = request.InputQuantity,
            CurrentValidWeight = (int?)request.InputWeight,

            // 从工单复制冗余字段（28个，优先使用前端传入值；对外加工批次固定「非工单」）
            WorkOrderNo = isExternalProcessing ? NotWorkOrder : (request.WorkOrderNo ?? workOrder?.WorkOrderNo ?? ""),
            ProcessingOrderNo = processingOrderNo,
            SalesOrderNo = request.SalesOrderNo ?? workOrder?.SalesOrderNo ?? "",
            DeliveryStateAppendix = request.DeliveryStateAppendix ?? workOrder?.DeliveryStateAppendix,
            SignDate = request.SignDate ?? workOrder?.SignDate ?? default,
            Salesman = request.Salesman ?? workOrder?.Salesman ?? "",
            CustomerShortName = request.CustomerShortName ?? workOrder?.CustomerShortName,
            DeliveryDate = request.DeliveryDate ?? workOrder?.DeliveryDate ?? default,
            DelayPenalty = request.DelayPenalty ?? workOrder?.DelayPenalty ?? default,
            MaterialName = request.MaterialName?.ToString() ?? workOrder?.PipeManufacturingType.ToString() ?? "",
            SettlementMethod = request.SettlementMethod?.ToString() ?? workOrder?.SettlementMethod.ToString() ?? "",
            StandardCode = request.StandardCode ?? workOrder?.StandardCode ?? "",
            DeliveryState = request.DeliveryState?.ToString() ?? workOrder?.DeliveryState.ToString() ?? "",
            ManufacturingStatus = request.ManufacturingStatus?.ToString(),
            ManufacturingStatusAppendix = request.ManufacturingStatusAppendix,
            StandardGrade = request.StandardGrade ?? workOrder?.StandardGrade,
            PlantGrade = request.PlantGrade ?? workOrder?.PlantGrade ?? "",
            Specification = request.Specification ?? workOrder?.Specification ?? "",
            OuterDiameterNegative = request.OuterDiameterNegative ?? workOrder?.OuterDiameterNegative ?? default,
            OuterDiameterPositive = request.OuterDiameterPositive ?? workOrder?.OuterDiameterPositive ?? default,
            WallThicknessNegative = request.WallThicknessNegative ?? workOrder?.WallThicknessNegative ?? default,
            WallThicknessPositive = request.WallThicknessPositive ?? workOrder?.WallThicknessPositive ?? default,
            LengthStatus = request.LengthStatus?.ToString() ?? workOrder?.LengthStatus.ToString() ?? "",
            MinLength = request.MinLength ?? workOrder?.MinLength,
            MaxLength = request.MaxLength ?? workOrder?.MaxLength,
            TotalQuantity = request.TotalQuantity ?? workOrder?.TotalQuantity ?? default,
            TotalMeters = request.TotalMeters ?? workOrder?.TotalMeters ?? default,
            TotalWeight = request.TotalWeight ?? workOrder?.TotalWeight ?? default,
            TotalItemCount = request.TotalItemCount ?? workOrder?.TotalItemCount ?? default,
            ItemDetails = request.ItemDetails ?? workOrder?.ItemDetails,
            TechnicalRequirements = request.TechnicalRequirements?.ToString() ?? workOrder?.TechnicalRequirements.ToString() ?? ""
        };

        // 技术要求快照（订单技术要求 18 列 → 批次实体，开卡时一次性复制；前端传入值优先）
        ApplyTechRequirementSnapshot(entity, productRequirement, request);

        // 生产模式数值验证
        IReadOnlyDictionary<string, string>? processNameMapForCreate = null;
        if (request.ProcessGroups != null && request.ProcessGroups.Count > 0)
        {
            processNameMapForCreate = await _processDefService.GetProcessNameMapAsync();
            ValidateProcessGroupValues(request.ProcessGroups, processNameMapForCreate, await GetProcessMainSectionMapAsync());
            EnsureSingleFinalInspectionGroup(request.ProcessGroups, processNameMapForCreate);

            // 断切倍率累乘（空 = 1）必须等于制成倍数
            var cuttingProduct = CalculateCuttingRateProduct(request.ProcessGroups.Select(pg => pg.CuttingTreatment));
            if (cuttingProduct != entity.ProductionRatio)
                throw new BusinessException($"断切倍率累乘（{cuttingProduct.ToString("G29")}）与制成倍数（{entity.ProductionRatio}）不一致，请核对各生产模式的断切倍率");
        }

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            _context.ProductionBatches.Add(entity);
            await _context.SaveChangesAsync();

            // 保存生产模式
            if (request.ProcessGroups != null && request.ProcessGroups.Count > 0)
            {
                for (int i = 0; i < request.ProcessGroups!.Count; i++)
                {
                    var pg = request.ProcessGroups[i];
                    var pgEntity = new ProcessGroup
                    {
                        ProductionBatchId = entity.Id,
                        SequenceNumber = i + 1,
                        ProcessName = pg.ProcessName,
                        ManufacturingSpec = pg.ManufacturingSpec,
                        OuterDiameterTolerance = pg.OuterDiameterTolerance,
                        WallThicknessTolerance = pg.WallThicknessTolerance,
                        ManufacturingLength = pg.ManufacturingLength,
                        CuttingTreatment = pg.CuttingTreatment,
                        InnerDieSpec = pg.InnerDieSpec,
                        HeatTreatmentTemp = pg.HeatTreatmentTemp,
                        HeatTreatmentSoak = pg.HeatTreatmentSoak,
                        Remark = pg.Remark,
                        ColdRolling = pg.ColdRolling,
                        OilPipeCut = pg.OilPipeCut,
                        Degrease = pg.Degrease,
                        EmulsionWash = pg.EmulsionWash,
                        UltrasonicWash = pg.UltrasonicWash,
                        ClothPolish = pg.ClothPolish,
                        BrightAnnealing = pg.BrightAnnealing,
                        Solution = pg.Solution,
                        Straighten = pg.Straighten,
                        CutToLength = pg.CutToLength,
                        ThicknessMeasure = pg.ThicknessMeasure,
                        Pickle = pg.Pickle,
                        OuterPolish = pg.OuterPolish,
                        InnerPolish = pg.InnerPolish,
                        InnerGrinding = pg.InnerGrinding,
                        OuterSpotGrinding = pg.OuterSpotGrinding,
                        SandBlasting = pg.SandBlasting,
                        ShotBlasting = pg.ShotBlasting,
                        Inspection = pg.Inspection,
                        WeldingHead = pg.WeldingHead,
                        Welding = pg.Welding,
                        Lubrication = pg.Lubrication,
                        Packing = pg.Packing,
                        Warehouse = pg.Warehouse,
                        Extra1 = pg.Extra1,
                        Extra2 = pg.Extra2,
                        // 6 个库内自定义工段（2026-09-27 提升为一等工段）
                        ColdDraw = pg.ColdDraw,
                        EndCutting = pg.EndCutting,
                        InspectionSpare1 = pg.InspectionSpare1,
                        InspectionSpare2 = pg.InspectionSpare2,
                        Chamfering = pg.Chamfering,
                        OtherDeformation = pg.OtherDeformation,
                        PMIInspection = pg.PMIInspection,
                        Endoscopy = pg.Endoscopy,
                        HydrostaticPressure = pg.HydrostaticPressure,
                        UnderwaterPneumatic = pg.UnderwaterPneumatic,
                        EddyCurrent = pg.EddyCurrent,
                        Ultrasonic = pg.Ultrasonic,
                        PortColoring = pg.PortColoring
                    };
                    ApplyFinalInspectionRowDefaults(pgEntity, entity.LengthStatus, processNameMapForCreate);
                    _context.ProcessGroups.Add(pgEntity);
                }
                await _context.SaveChangesAsync();
            }

            // 保存投料来源明细（2026-12-16「先拆再改」：不动源批次任何字段/量）
            if (request.SourceItems != null && request.SourceItems.Count > 0)
            {
                var sourceLinks = await ReplaceSourceItemsAsync(entity.Id, request.SourceItems);

                // 来源批号为空时，从明细首行快照回填（仓库投料=入库号 / 原批次拆分=源生产批号）
                if (string.IsNullOrEmpty(entity.SourceInventoryBatchNo))
                {
                    var firstNo = sourceLinks.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.SnapshotInventoryBatchNo))?.SnapshotInventoryBatchNo;
                    if (!string.IsNullOrEmpty(firstNo))
                        entity.SourceInventoryBatchNo = firstNo;
                }
                await _context.SaveChangesAsync();
            }
            // 旧的手工「源生产批号」拆分扣减路径已于 2026-10-17 删除：
            // 编号拆分统一走投料来源明细（SourceItems → ProductionBatchInventory），不再从批次级 SourceProductionNo 扣减

            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        // 刷新批次跟踪字段（包括有效投料疑问、理论成品量等计算字段）
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(entity.Id);

        _logger.LogInformation("创建生产批次 {ProductionBatchNo} (工单: {WorkOrderNo})", batchNo, entity.WorkOrderNo);

        await _operationLogService.AddLogAsync("Batch",entity.Id, "创建", $"工单号={entity.WorkOrderNo}, 生产类型={entity.ProductionType}, 制造物品={entity.ManufacturingItem}, 制成倍数={entity.ProductionRatio}, 领料支数={entity.InputQuantity}, 领料重量={entity.InputWeight?.ToString("G29")}kg", entity.ProductionBatchNo);

        await TryRefreshExecutionSummaryAsync(entity.WorkOrderNo);
        await TryRefreshListSummaryAsync(entity.SalesOrderNo);

        return new ProductionBatchListDto
        {
            Id = entity.Id,
            ProductionBatchNo = entity.ProductionBatchNo,
            Status = entity.Status,
            TagNo = entity.TagNo,
            OpeningDate = entity.OpeningDate,
            WorkOrderNo = entity.WorkOrderNo,
            ProcessingOrderNo = entity.ProcessingOrderNo,
            CreatedTime = entity.CreatedTime,
            CreatedBy = entity.CreatedBy
        };
    }

    public async Task<ProductionBatchDetailDto> UpdateAsync(int id, UpdateProductionBatchRequest request)
    {
        var entity = await _context.ProductionBatches
            .Include(b => b.ProcessGroups.OrderBy(pg => pg.SequenceNumber))
            .Include(b => b.ProductionBatchInventories)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (entity == null)
            throw new BusinessException($"生产批次不存在 (Id={id})");

        // 乐观锁检查
        if (!request.RowVersion.SequenceEqual(entity.RowVersion))
            throw new BusinessException("数据已被其他用户修改，请刷新后重试");

        // 生产类型 / 制造物品 不允许为空
        if (request.ProductionType == null)
            throw new BusinessException("生产类型不能为空");
        if (request.ManufacturingItem == null)
            throw new BusinessException("制造物品不能为空");

        // 对外加工批次：跳过工单/牌号/制造状态等关联校验（无工单、无订单牌号约束）
        var isExternalProcessing = request.ProductionType?.ToString() == ProductionTypeKeys.ExternalProcessing;
        // 对外加工虽有「非工单」口径，但制造物品仅允许订单成品/临界成品（与前端 ValidManufacturingItems 一致）
        if (isExternalProcessing && request.ManufacturingItem == OrderMatch.Stock)
            throw new BusinessException("对外加工批次的制造物品不能为「备料」");

        // 批次头「投料信息」以仓库/出库为准（2026-11-08）：原料类型 / 炉号 / 工厂牌号取首条仓库投料行快照
        var headSource = request.SourceItems != null && request.SourceItems.Count > 0
            ? await ResolveHeadSourceFromWarehouseAsync(request.SourceItems)
            : null;
        // 对外加工投料行的首条台账批次快照（仓库投料行优先，其次对外加工行）
        var entHeadSource = headSource == null && request.SourceItems != null && request.SourceItems.Count > 0
            ? await ResolveHeadSourceFromEntrustedAsync(request.SourceItems)
            : null;

        // ========== 与 CreateAsync / SaveAllAsync 对齐的统一校验（请求值优先，未传沿用实体现有值） ==========
        var isNonWorkOrder = request.WorkOrderNo == NotWorkOrder;

        var effectivePlantGrade = request.PlantGrade ?? (isNonWorkOrder ? "" : entity.PlantGrade);
        var effectiveSpec = request.Specification ?? (isNonWorkOrder ? "" : entity.Specification);
        var effectiveDelivery = request.DeliveryState?.ToString() ?? (isNonWorkOrder ? "" : entity.DeliveryState);
        var effectiveManufacturingStatus = request.ManufacturingStatus?.ToString() ?? (isNonWorkOrder ? "" : entity.ManufacturingStatus);
        var effectiveMaterialName = request.MaterialName?.ToString() ?? (isNonWorkOrder ? "" : entity.MaterialName);
        var effectiveLengthStatus = request.LengthStatus?.ToString() ?? (isNonWorkOrder ? "" : entity.LengthStatus);
        var effectiveTotalWeight = request.TotalWeight ?? (isNonWorkOrder ? default : entity.TotalWeight);
        var effectiveTotalQuantity = request.TotalQuantity ?? (isNonWorkOrder ? default : entity.TotalQuantity);
        var effectiveProductionRatio = request.ProductionRatio ?? entity.ProductionRatio;
        var effectiveSourcePlantGrade = request.SourcePlantGrade ?? headSource?.PlantGrade ?? entHeadSource?.PlantGrade ?? entity.SourcePlantGrade;
        var effectiveSourceSpecification = request.SourceSpecification ?? (headSource == null ? entHeadSource?.Specification : null) ?? entity.SourceSpecification;
        // 投料来源明细全量替换时，领料量以明细汇总为准（与下方 SourceItems 汇总口径一致）
        var effectiveInputWeight = request.SourceItems is { Count: > 0 }
            ? request.SourceItems.Sum(s => s.InputWeight)
            : (request.InputWeight ?? entity.InputWeight);
        var effectiveInputQuantity = request.SourceItems is { Count: > 0 }
            ? request.SourceItems.Sum(s => s.InputQuantity)
            : (request.InputQuantity ?? entity.InputQuantity);

        // 制成倍数必须大于0（与 CreateAsync / SaveAllAsync 一致）；定尺族自动计算仅作前端默认填充，手动优先
        if (effectiveProductionRatio <= 0)
            throw new BusinessException("制成倍数必须大于0");

        if (string.IsNullOrWhiteSpace(effectivePlantGrade))
            throw new BusinessException("工厂牌号不能为空");
        if (string.IsNullOrWhiteSpace(effectiveSpec))
            throw new BusinessException("规格不能为空");
        if (string.IsNullOrWhiteSpace(effectiveDelivery))
            throw new BusinessException("交货状态不能为空");
        if (string.IsNullOrWhiteSpace(effectiveMaterialName))
            throw new BusinessException("物料名称不能为空");
        if (string.IsNullOrWhiteSpace(effectiveManufacturingStatus))
            throw new BusinessException("制造状态不能为空");
        // 长度状态：允许为空（2026-10-16 起不再必填）
        // 非工单不校验总重量/总支数（对外加工按非工单口径）
        var skipWeightQuantityCheck = request.WorkOrderNo == NotWorkOrder || entity.WorkOrderNo == NotWorkOrder || isExternalProcessing;
        if (!skipWeightQuantityCheck)
        {
            if (effectiveTotalWeight <= 0)
                throw new BusinessException("总重量必须大于0");
            if (effectiveLengthStatus.IsFixedFamily() && effectiveTotalQuantity <= 0)
                throw new BusinessException("总支数（定尺时必须大于0）");
        }
        if (string.IsNullOrWhiteSpace(effectiveSourcePlantGrade))
            throw new BusinessException("仓库工厂牌号不能为空");
        if (string.IsNullOrWhiteSpace(effectiveSourceSpecification))
            throw new BusinessException("仓库规格不能为空");
        if (effectiveInputWeight == null || effectiveInputWeight <= 0)
            throw new BusinessException("领料重量必须大于0");
        if (effectiveInputQuantity == null || effectiveInputQuantity <= 0)
            throw new BusinessException("领料支数必须大于0");

        // 工厂牌号验证（高代低）——对外加工来料为客供料，不校验工单牌号替代关系
        if (!isExternalProcessing && !GradeSubstitutes.IsSubstitutable(effectivePlantGrade, effectiveSourcePlantGrade))
            throw new BusinessException("仓库工厂牌号与工单工厂牌号不一致，且不可替代（仅允许高代低）");

        // ========== 有工单路径额外验证 ==========
        var effectiveWorkOrderNo = request.WorkOrderNo ?? entity.WorkOrderNo;
        if (!isExternalProcessing && effectiveWorkOrderNo != NotWorkOrder)
        {
            var effectiveSettlementMethod = request.SettlementMethod?.ToString() ?? entity.SettlementMethod;
            var effectiveStandardCode = request.StandardCode ?? entity.StandardCode;
            var effectiveTechnicalRequirements = request.TechnicalRequirements?.ToString() ?? entity.TechnicalRequirements;

            if (string.IsNullOrWhiteSpace(effectiveSettlementMethod))
                throw new BusinessException("结算方式不能为空");
            if (string.IsNullOrWhiteSpace(effectiveStandardCode))
                throw new BusinessException("产品标准编码不能为空");
            if (string.IsNullOrWhiteSpace(effectiveTechnicalRequirements))
                throw new BusinessException("技术要求不能为空");
        }

        // 工单号验证：非空；NotWorkOrder跳过；其他值必须在工单表中存在
        if (request.WorkOrderNo != null)
        {
            if (string.IsNullOrWhiteSpace(request.WorkOrderNo))
                throw new BusinessException("工单号不能为空（无对应工单请填写「非工单」）");

            if (request.WorkOrderNo != NotWorkOrder && request.WorkOrderNo != entity.WorkOrderNo)
            {
                var workOrderExists = await _context.WorkOrders.AnyAsync(w => w.WorkOrderNo == request.WorkOrderNo);
                if (!workOrderExists)
                    throw new BusinessException($"工单不存在 (WorkOrderNo={request.WorkOrderNo})");
            }
        }

        // 快照 6 个监控字段的旧值（用于变更日志对比）
        var oldWorkOrderNo = entity.WorkOrderNo;
        var oldProductionType = entity.ProductionType;
        var oldManufacturingItem = entity.ManufacturingItem;
        var oldProductionRatio = entity.ProductionRatio;
        var oldValidQty = entity.CurrentValidQty;
        var oldValidWeight = entity.CurrentValidWeight;
        // 快照定尺匹配派生列的上游字段旧值（LengthStatus/工单/订单，变更时级联重算生产记录+成检记录）
        var oldLengthStatus = entity.LengthStatus;
        var oldSalesOrderNo = entity.SalesOrderNo;

        // 更新可修改字段（所有可空 DTO 字段用 ?? entity.Field 防止空值覆盖）
        entity.TagNo = request.TagNo ?? entity.TagNo;
        entity.OpeningDate = request.OpeningDate?.Date ?? entity.OpeningDate;
        entity.ProductionType = request.ProductionType?.ToString() ?? entity.ProductionType;
        entity.ManufacturingItem = request.ManufacturingItem ?? entity.ManufacturingItem;
        entity.Remark3 = request.Remark3 ?? entity.Remark3;
        entity.Remark2 = request.Remark2 ?? entity.Remark2;
        entity.Remark = request.Remark ?? entity.Remark;
        entity.SourceInventoryBatchNo = request.SourceInventoryBatchNo ?? entity.SourceInventoryBatchNo;
        entity.SourceMaterialType = request.SourceMaterialType ?? entity.SourceMaterialType;
        entity.SourceName = request.SourceName ?? entity.SourceName;
        // 仓库投料行的快照为权威值，覆盖上面按请求值写入的内容
        ApplyHeadSourceFromWarehouse(entity, headSource);
        // 对外加工投料行：无仓库投料时，按台账批次快照回填批次头来源字段
        if (headSource == null && entHeadSource.HasValue)
        {
            entity.SourceMaterialType = entHeadSource.Value.MaterialForm ?? entity.SourceMaterialType;
            entity.SourcePlantGrade = entHeadSource.Value.PlantGrade ?? entity.SourcePlantGrade;
            entity.SourceSpecification = entHeadSource.Value.Specification ?? entity.SourceSpecification;
            entity.SourceInventoryBatchNo = entHeadSource.Value.EntrustedBatchNo ?? entity.SourceInventoryBatchNo;
        }
        // 炉号允许在编辑页手动修改（2026-12-16）：请求有值时优先于仓库/台账快照
        entity.SourceHeatNo = request.SourceHeatNo ?? entity.SourceHeatNo;
        // 工厂牌号允许在编辑页手动修改（2026-12-27）：请求有值时优先于仓库/台账快照
        entity.SourcePlantGrade = request.SourcePlantGrade ?? entity.SourcePlantGrade;
        entity.SourceSpecification = request.SourceSpecification ?? entity.SourceSpecification;
        entity.SourceLengthStatus = request.SourceLengthStatus?.ToString() ?? entity.SourceLengthStatus;
        entity.SourceUnitWeight = request.SourceUnitWeight ?? entity.SourceUnitWeight;
        entity.InputQuantity = request.InputQuantity ?? entity.InputQuantity;
        entity.InputWeight = request.InputWeight ?? entity.InputWeight;
        entity.InputType = request.InputType ?? entity.InputType;
        entity.SourceRemark = request.SourceRemark ?? entity.SourceRemark;
        entity.SourceProductionNo = request.SourceProductionNo ?? entity.SourceProductionNo;
        // 2026-11-11：有效投料恒等于领料量 —— 不存在独立的数值变更逻辑；
        // 「编号拆分」直接改的是源批次的领料支数/重量，此处随之同步。
        entity.CurrentValidQty = entity.InputQuantity;
        entity.CurrentValidWeight = (int?)entity.InputWeight;
        if (request.IsForceCompleted.HasValue) entity.IsForceCompleted = request.IsForceCompleted.Value;
        entity.ProductionRatio = effectiveProductionRatio;

        // 断切倍率累乘（空 = 1）必须等于制成倍数（有生产模式时校验，避免绕过编辑页改制成倍数造成不一致）
        if (entity.ProcessGroups.Count > 0)
        {
            var cuttingProduct = CalculateCuttingRateProduct(entity.ProcessGroups.Select(pg => pg.CuttingTreatment));
            if (cuttingProduct != entity.ProductionRatio)
                throw new BusinessException($"断切倍率累乘（{cuttingProduct.ToString("G29")}）与制成倍数（{entity.ProductionRatio}）不一致，请核对各生产模式的断切倍率");
        }

        // 工单冗余字段（「非工单」时允许清空；正常时保留守卫防覆盖）
        entity.WorkOrderNo = request.WorkOrderNo ?? (isNonWorkOrder ? "" : entity.WorkOrderNo);
        entity.SalesOrderNo = request.SalesOrderNo ?? (isNonWorkOrder ? "" : entity.SalesOrderNo);
        entity.SignDate = request.SignDate ?? (isNonWorkOrder ? default : entity.SignDate);
        entity.Salesman = request.Salesman ?? (isNonWorkOrder ? "" : entity.Salesman);
        entity.CustomerShortName = isNonWorkOrder ? request.CustomerShortName : (request.CustomerShortName ?? entity.CustomerShortName);
        entity.DeliveryDate = request.DeliveryDate ?? (isNonWorkOrder ? default : entity.DeliveryDate);
        entity.DelayPenalty = request.DelayPenalty ?? (isNonWorkOrder ? default : entity.DelayPenalty);
        entity.MaterialName = request.MaterialName?.ToString() ?? (isNonWorkOrder ? "" : entity.MaterialName);
        entity.SettlementMethod = request.SettlementMethod?.ToString() ?? (isNonWorkOrder ? "" : entity.SettlementMethod);
        entity.StandardCode = request.StandardCode ?? (isNonWorkOrder ? "" : entity.StandardCode);
        entity.DeliveryState = request.DeliveryState?.ToString() ?? (isNonWorkOrder ? "" : entity.DeliveryState);
        entity.DeliveryStateAppendix = isNonWorkOrder ? request.DeliveryStateAppendix : (request.DeliveryStateAppendix ?? entity.DeliveryStateAppendix);
        entity.ManufacturingStatus = request.ManufacturingStatus?.ToString() ?? (isNonWorkOrder ? "" : entity.ManufacturingStatus);
        entity.ManufacturingStatusAppendix = isNonWorkOrder ? request.ManufacturingStatusAppendix : (request.ManufacturingStatusAppendix ?? entity.ManufacturingStatusAppendix);
        entity.StandardGrade = request.StandardGrade ?? (isNonWorkOrder ? null : entity.StandardGrade);
        entity.PlantGrade = request.PlantGrade ?? (isNonWorkOrder ? "" : entity.PlantGrade);
        entity.Specification = request.Specification ?? (isNonWorkOrder ? "" : entity.Specification);
        entity.OuterDiameterNegative = request.OuterDiameterNegative ?? (isNonWorkOrder ? default : entity.OuterDiameterNegative);
        entity.OuterDiameterPositive = request.OuterDiameterPositive ?? (isNonWorkOrder ? default : entity.OuterDiameterPositive);
        entity.WallThicknessNegative = request.WallThicknessNegative ?? (isNonWorkOrder ? default : entity.WallThicknessNegative);
        entity.WallThicknessPositive = request.WallThicknessPositive ?? (isNonWorkOrder ? default : entity.WallThicknessPositive);
        entity.LengthStatus = request.LengthStatus?.ToString() ?? (isNonWorkOrder ? "" : entity.LengthStatus);
        entity.MinLength = isNonWorkOrder ? request.MinLength : (request.MinLength ?? entity.MinLength);
        entity.MaxLength = isNonWorkOrder ? request.MaxLength : (request.MaxLength ?? entity.MaxLength);
        entity.TotalQuantity = request.TotalQuantity ?? (isNonWorkOrder ? default : entity.TotalQuantity);
        entity.TotalMeters = request.TotalMeters ?? (isNonWorkOrder ? default : entity.TotalMeters);
        entity.TotalWeight = request.TotalWeight ?? (isNonWorkOrder ? default : entity.TotalWeight);
        entity.TotalItemCount = request.TotalItemCount ?? (isNonWorkOrder ? default : entity.TotalItemCount);
        entity.ItemDetails = isNonWorkOrder ? request.ItemDetails : (request.ItemDetails ?? entity.ItemDetails);
        entity.TechnicalRequirements = request.TechnicalRequirements?.ToString() ?? (isNonWorkOrder ? "" : entity.TechnicalRequirements);

        // 技术要求快照 18 列（「工单技术要求」卡，前端可编辑）
        entity.SurfaceQuality = isNonWorkOrder ? request.SurfaceQuality : (request.SurfaceQuality ?? entity.SurfaceQuality);
        entity.LengthDeviation = isNonWorkOrder ? request.LengthDeviation : (request.LengthDeviation ?? entity.LengthDeviation);
        entity.Straightness = isNonWorkOrder ? request.Straightness : (request.Straightness ?? entity.Straightness);
        entity.Ovality = isNonWorkOrder ? request.Ovality : (request.Ovality ?? entity.Ovality);
        entity.Roughness = isNonWorkOrder ? request.Roughness : (request.Roughness ?? entity.Roughness);
        entity.PipeCap = isNonWorkOrder ? request.PipeCap : (request.PipeCap ?? entity.PipeCap);
        entity.PmiInspection = request.PmiInspection ?? entity.PmiInspection;
        entity.SurfaceInspection = request.SurfaceInspection ?? entity.SurfaceInspection;
        entity.Endoscopy = request.Endoscopy ?? entity.Endoscopy;
        entity.HydrostaticTest = request.HydrostaticTest ?? entity.HydrostaticTest;
        entity.UnderwaterPressure = request.UnderwaterPressure ?? entity.UnderwaterPressure;
        entity.EddyCurrent = request.EddyCurrent ?? entity.EddyCurrent;
        entity.UltrasonicTest = request.UltrasonicTest ?? entity.UltrasonicTest;
        entity.PortColoring = request.PortColoring ?? entity.PortColoring;
        entity.PrintingContent = isNonWorkOrder ? request.PrintingContent : (request.PrintingContent ?? entity.PrintingContent);
        entity.ColorMarkRequirement = isNonWorkOrder ? request.ColorMarkRequirement : (request.ColorMarkRequirement ?? entity.ColorMarkRequirement);
        entity.OtherRequirement = isNonWorkOrder ? request.OtherRequirement : (request.OtherRequirement ?? entity.OtherRequirement);

        // ========== 投料来源明细全量替换（2026-12-16「先拆再改」：不动源批次任何字段/量） ==========
        if (request.SourceItems != null)
        {
            await ValidateSourceItemsAsync(request.SourceItems, entity.Id);
            EnsureExternalProcessingTypeMatchesSources(request.SourceItems, isExternalProcessing);
            var sourceLinks = await ReplaceSourceItemsAsync(entity.Id, request.SourceItems);

            // 重新汇总 InputQuantity/InputWeight
            if (request.SourceItems.Count > 0)
            {
                entity.InputQuantity = request.SourceItems.Sum(s => s.InputQuantity);
                entity.InputWeight = request.SourceItems.Sum(s => s.InputWeight);
                // 投料类型后端权威推导：含仓库投料行 → 仓库投料；纯拆分 → 编号拆分
                entity.InputType = DeriveInputType(request.SourceItems);

                // 加工单号随投料自动带出（对外加工批次；与工单号并列）
                entity.ProcessingOrderNo = isExternalProcessing
                    ? await ResolveEntrustedProcessingOrderNoAsync(request.SourceItems)
                    : null;

                if (string.IsNullOrEmpty(entity.SourceInventoryBatchNo))
                {
                    var firstNo = sourceLinks.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.SnapshotInventoryBatchNo))?.SnapshotInventoryBatchNo;
                    if (!string.IsNullOrEmpty(firstNo))
                        entity.SourceInventoryBatchNo = firstNo;
                }
            }
        }

        // ========== 制造状态与制造物品业务规则 ==========
        // 订单成品：制造状态=交货状态 且 制态附录=交态附录
        // 临界成品：至少一个不等（制造状态≠交货状态 或 制态附录≠交态附录）
        // 备料：不校验
        var updateStatusEqual = entity.ManufacturingStatus == entity.DeliveryState;
        var updateAppendixEqual = string.Equals(NormalizeAppendix(entity.ManufacturingStatusAppendix), NormalizeAppendix(entity.DeliveryStateAppendix), StringComparison.Ordinal);
        if (!isExternalProcessing && entity.ManufacturingItem == OrderMatch.Order)
        {
            if (!updateStatusEqual)
                throw new BusinessException("制造物品为「订单成品」时，制造状态必须等于交货状态");
            if (!updateAppendixEqual)
                throw new BusinessException("制造物品为「订单成品」时，制态附录必须等于交态附录");
        }
        else if (!isExternalProcessing && entity.ManufacturingItem == OrderMatch.Critical)
        {
            if (updateStatusEqual && updateAppendixEqual)
                throw new BusinessException("制造物品为「临界成品」时，制造状态与制态附录不能同时等于交货状态与交态附录");
        }

        await _context.SaveChangesAsync();

        // Note: FinalInspection 冗余字段已删除、NCR 工单号/牌号/规格改为查询时 JOIN 生产批次，
        // 故批次改工单号后无需再同步下游记录

        // 刷新批次跟踪字段（包括有效投料疑问等计算字段）
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(entity.Id);

        // 记录 6 个监控字段的变更日志（仅记录实际变化的字段）
        var changes = new List<string>();
        if (entity.WorkOrderNo != oldWorkOrderNo) changes.Add($"工单号: {oldWorkOrderNo} → {entity.WorkOrderNo}");
        if (entity.ProductionType != oldProductionType) changes.Add($"生产类型: {oldProductionType} → {entity.ProductionType}");
        if (entity.ManufacturingItem != oldManufacturingItem) changes.Add($"制造物品: {oldManufacturingItem} → {entity.ManufacturingItem}");
        if (entity.ProductionRatio != oldProductionRatio) changes.Add($"制成倍数: {oldProductionRatio} → {entity.ProductionRatio}");
        if (entity.CurrentValidQty != oldValidQty) changes.Add($"领料支数: {oldValidQty} → {entity.CurrentValidQty}");
        if (entity.CurrentValidWeight != oldValidWeight) changes.Add($"领料重量: {oldValidWeight?.ToString("G29")} → {entity.CurrentValidWeight?.ToString("G29")}kg");
        if (changes.Count > 0)
            await _operationLogService.AddLogAsync("Batch",id, "变更", string.Join("; ", changes), entity.ProductionBatchNo);


        _logger.LogInformation("更新生产批次 {ProductionBatchNo} (Id={Id})", entity.ProductionBatchNo, id);

        var dto = ToDetailDto(entity);

        await TryRefreshExecutionSummaryAsync(entity.WorkOrderNo);
        // 工单号变更时旧工单的投料量/可用余量须一并重算（同 OutboundWriteService 双刷模式）
        if (!string.IsNullOrEmpty(oldWorkOrderNo)
            && !string.Equals(oldWorkOrderNo, entity.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
            await TryRefreshExecutionSummaryAsync(oldWorkOrderNo);

        await TryRefreshListSummaryAsync(entity.SalesOrderNo);
        // 订单号变更时旧订单的用料总览行须一并重算（产能工量/工单聚合）
        if (!string.IsNullOrEmpty(oldSalesOrderNo)
            && !string.Equals(oldSalesOrderNo, entity.SalesOrderNo, StringComparison.OrdinalIgnoreCase))
            await TryRefreshListSummaryAsync(oldSalesOrderNo);

        return dto;
    }

    public async Task UpdateStatusAsync(int id, UpdateBatchStatusRequest request)
    {
        var entity = await _context.ProductionBatches
            .FirstOrDefaultAsync(b => b.Id == id);

        if (entity == null)
            throw new BusinessException($"生产批次不存在 (Id={id})");

        if (!request.RowVersion.SequenceEqual(entity.RowVersion))
            throw new BusinessException("数据已被其他用户修改，请刷新后重试");

        var newStatus = request.Status;
        var oldStatus = entity.Status;

        // 状态流转验证
        if (!CanTransitionTo(oldStatus, newStatus))
            throw new BusinessException($"不允许从 {oldStatus} 变更为 {newStatus}");

        entity.Status = newStatus;

        // 强制完成逻辑
        if (newStatus == BatchStatus.Completed)
            entity.IsForceCompleted = true;

        // 从强制完成恢复时清除标记
        bool isForceCompleteRelease = false;
        if (oldStatus == BatchStatus.Completed && entity.IsForceCompleted && newStatus != BatchStatus.Completed)
        {
            entity.IsForceCompleted = false;
            isForceCompleteRelease = true;
        }

        // 从暂停恢复：后续由跟踪引擎重算状态
        bool isResumeFromPause = oldStatus == BatchStatus.Suspended && newStatus != BatchStatus.Suspended;

        // 使用事务包裹状态变更和日志写入
        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            await _context.SaveChangesAsync();

            if (isForceCompleteRelease)
            {
                await _operationLogService.AddLogAsync("Batch", id, "变更", "释放强制完成", entity.ProductionBatchNo);
            }
            else
            {
                var logDetail = $"状态变更: {oldStatus} → {newStatus}";
                await _operationLogService.AddLogAsync("Batch", id, "变更", logDetail, entity.ProductionBatchNo);
            }

            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        if (isForceCompleteRelease || isResumeFromPause)
        {
            // 取消手动操作后，由跟踪引擎根据实际记录重新计算状态和跟踪字段
            try
            {
                await _productionRecordService.RefreshBatchTrackingFieldsAsync(id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "取消手动操作后跟踪字段重算失败（不影响主流程）: BatchId={BatchId}", id);
            }
            _logger.LogInformation("取消手动状态（强制完成/暂停）批次 {ProductionBatchNo}，跟踪字段已重算", entity.ProductionBatchNo);
        }
        else
        {
            _logger.LogInformation("更新批次状态 {ProductionBatchNo} → {Status}", entity.ProductionBatchNo, newStatus);
            await TryRefreshExecutionSummaryAsync(entity.WorkOrderNo);
        }

        // 状态变化（完成/暂停/恢复/强制完成）影响执行读模型档位与完成批次产出，用料总览产能工量随之重算
        await TryRefreshListSummaryAsync(entity.SalesOrderNo);
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.ProductionBatches
            .Include(b => b.ProcessGroups)
            .Include(b => b.ProductionBatchInventories)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (entity == null)
            throw new BusinessException($"生产批次不存在 (Id={id})");

        // 可删除条件：没有任何相关生产或检验记录。
        // ⚠️ 不按批次状态判定 —— 有批次直接流转到「成检/完成」却从未产生生产记录，
        //    按"未产"判定会把它们误挡；反之状态为「未产」也可能已录轧拉坯称重等数据。
        //    故只以"是否存在记录"为准（称重属生产侧实测数据，一并计入）。
        var hasProductionRecord = await _context.ProductionRecords.AnyAsync(r => r.ProductionBatchId == id);
        var hasSectionOutsource = await _context.SectionOutsources.AnyAsync(s => s.ProductionBatchId == id);
        var hasQualityInspection = await _context.QualityInspectionRecords.AnyAsync(q => q.ProductionBatchId == id);
        var hasInspectionPatrol = await _context.InspectionPatrols.AnyAsync(p => p.ProductionBatchId == id);
        var hasNonconformingFeedback = await _context.NonconformingFeedbacks.AnyAsync(f => f.ProductionBatchId == id);
        var hasBatchWeighing = await _context.BatchWeighings.AnyAsync(w => w.ProductionBatchId == id);
        if (hasProductionRecord || hasSectionOutsource || hasQualityInspection
            || hasInspectionPatrol || hasNonconformingFeedback || hasBatchWeighing)
            throw new BusinessException("该批次已存在生产或检验记录，不能删除");

        // 对外加工投料行：两段式下出库记录独立存在（由原料出库产生），删除批次只解链（随下方 RemoveRange 一并移除），
        // 不回退台账结余、不删除出库记录（出库仍有效，可被其它批次重新领用）。

        // 清理合并投料来源（FK 为 NoAction，需手动删除）
        if (entity.ProductionBatchInventories.Count != 0)
        {
            _context.ProductionBatchInventories.RemoveRange(entity.ProductionBatchInventories);
        }

        // 收集所有生产模式 ID，用于清理引用 ProcessGroup 的记录
        var processGroupIds = entity.ProcessGroups.Select(g => g.Id).ToList();

        if (processGroupIds.Count != 0)
        {
            // 以下各表的 FK → ProcessGroup 为 NoAction，会阻塞 Cascade 删除，
            // 必须在此手动删除它们
            var productionRecords = await _context.ProductionRecords
                .Where(r => processGroupIds.Contains(r.ProcessGroupId))
                .ToListAsync();
            _context.ProductionRecords.RemoveRange(productionRecords);

            var sectionOutsources = await _context.SectionOutsources
                .Where(s => s.ProductionBatchId == entity.Id
                    || processGroupIds.Contains(s.ProcessGroupId)
                    || processGroupIds.Contains(s.EndProcessGroupId))
                .ToListAsync();
            // OutsourceRecovery 通过 SectionOutsource 级联删除
            _context.SectionOutsources.RemoveRange(sectionOutsources);

            // 2026-10-18：去油/酸洗行已并入 ProductionRecords（上方 productionRecords 已覆盖）。

            // 2026-10-18：检验记录（过程检 + 成检合并表）直挂生产模式行（FK NoAction），
            // 不手动删除会阻塞 ProcessGroup 的级联删除。
            var qualityInspections = await _context.QualityInspectionRecords
                .Where(f => f.ProcessGroupId.HasValue && processGroupIds.Contains(f.ProcessGroupId.Value))
                .ToListAsync();
            _context.QualityInspectionRecords.RemoveRange(qualityInspections);

            // 巡检/自检反馈同样直挂生产模式行（FK NoAction），不手动删除会阻塞级联删除。

            var inspectionPatrols = await _context.InspectionPatrols
                .Where(p => processGroupIds.Contains(p.ProcessGroupId))
                .ToListAsync();

            // Ncr.InspectionPatrolId 外键为 NO ACTION（避免多重级联路径），删巡检单前须先断开来源引用，
            // 否则会阻塞删除；Ncr 本体保留，仅失去来源链接。
            var patrolIds = inspectionPatrols.Select(p => p.Id).ToList();
            if (patrolIds.Count > 0)
            {
                var linkedNcrs = await _context.Ncrs
                    .Where(n => n.InspectionPatrolId.HasValue && patrolIds.Contains(n.InspectionPatrolId.Value))
                    .ToListAsync();
                foreach (var ncr in linkedNcrs)
                    ncr.InspectionPatrolId = null;
            }

            _context.InspectionPatrols.RemoveRange(inspectionPatrols);

            var nonconformingFeedbacks = await _context.NonconformingFeedbacks
                .Where(f => processGroupIds.Contains(f.ProcessGroupId))
                .ToListAsync();
            _context.NonconformingFeedbacks.RemoveRange(nonconformingFeedbacks);

            // 2026-11-06：轧拉坯称重记录同样直挂生产模式行（FK NoAction），
            // 虽可经 ProductionBatch 级联删除，但级联顺序不可控（先删 ProcessGroup 时会被拒绝），
            // 故与上面同口径手工删除；其照片附件随 BatchWeighing 级联，孤儿文件由附件保留期作业清理。
            var batchWeighings = await _context.BatchWeighings
                .Where(w => processGroupIds.Contains(w.ProcessGroupId))
                .ToListAsync();
            _context.BatchWeighings.RemoveRange(batchWeighings);
        }

        // 先记录删除日志
        await _operationLogService.AddLogAsync("Batch", id, "删除", $"生产批号={entity.ProductionBatchNo}, 工单号={entity.WorkOrderNo}", entity.ProductionBatchNo);

        // 删除批次（ProcessGroup 通过 Cascade 自动删除）
        _context.ProductionBatches.Remove(entity);
        await _context.SaveChangesAsync();

        _logger.LogInformation("删除生产批次 {ProductionBatchNo} (Id={Id})", entity.ProductionBatchNo, id);

        await TryRefreshExecutionSummaryAsync(entity.WorkOrderNo);
        // 已删除批次从薄表清理（G13 生产计划 + G11 关联冷轧排程）
        await TryRefreshBatchPlanByBatchIdAsync(id);
        await TryRefreshListSummaryAsync(entity.SalesOrderNo);
    }

    public async Task<SaveBatchResponse> SaveAllAsync(int id, SaveBatchRequest request)
    {
        var entity = await _context.ProductionBatches
            .Include(b => b.ProcessGroups)
            .Include(b => b.ProductionBatchInventories)
            .FirstOrDefaultAsync(b => b.Id == id);

        if (entity == null)
            throw new BusinessException($"生产批次不存在 (Id={id})");

        // 乐观锁检查
        if (!request.RowVersion.SequenceEqual(entity.RowVersion))
            throw new BusinessException("数据已被其他用户修改，请刷新后重试");

        // 生产模式数值验证（全量替换前校验，失败则阻止后续修改）
        if (request.ProcessGroups != null && request.ProcessGroups.Count > 0)
        {
            var processNameMapForValidate = await _processDefService.GetProcessNameMapAsync();
            ValidateProcessGroupValues(request.ProcessGroups, processNameMapForValidate, await GetProcessMainSectionMapAsync());
            EnsureSingleFinalInspectionGroup(request.ProcessGroups, processNameMapForValidate);
        }

        // ========== 统一必填（两路径共用） ==========

        // 生产类型 / 制造物品
        if (request.ProductionType == null)
            throw new BusinessException("生产类型不能为空");
        if (request.ManufacturingItem == null)
            throw new BusinessException("制造物品不能为空");

        // 对外加工批次：跳过工单/制造状态等关联校验（无工单、无订单牌号约束）
        var isExternalProcessing = request.ProductionType?.ToString() == ProductionTypeKeys.ExternalProcessing;
        // 对外加工虽有「非工单」口径，但制造物品仅允许订单成品/临界成品（与前端 ValidManufacturingItems 一致）
        if (isExternalProcessing && request.ManufacturingItem == OrderMatch.Stock)
            throw new BusinessException("对外加工批次的制造物品不能为「备料」");

        // 工单规格必填（取请求值，未传则用实体现有值）
        var effectivePlantGrade = request.PlantGrade ?? entity.PlantGrade;
        var effectiveSpec = request.Specification ?? entity.Specification;
        var effectiveDelivery = request.DeliveryState?.ToString() ?? entity.DeliveryState;
        var effectiveManufacturingStatus = request.ManufacturingStatus?.ToString() ?? entity.ManufacturingStatus;
        var effectiveMaterialName = request.MaterialName?.ToString() ?? entity.MaterialName;
        var effectiveLengthStatus = request.LengthStatus?.ToString() ?? entity.LengthStatus;
        var effectiveTotalWeight = request.TotalWeight ?? entity.TotalWeight;
        var effectiveProductionRatio = request.ProductionRatio ?? entity.ProductionRatio;
        var effectiveTotalQuantity = request.TotalQuantity ?? entity.TotalQuantity;
        // 批次头「投料信息」以仓库/出库为准（2026-11-08）：原料类型 / 炉号 / 工厂牌号取首条仓库投料行快照
        var headSource = request.SourceItems != null && request.SourceItems.Count > 0
            ? await ResolveHeadSourceFromWarehouseAsync(request.SourceItems)
            : null;
        // 对外加工投料行：无仓库投料时取首条台账批次快照
        var entHeadSource = headSource == null && request.SourceItems != null && request.SourceItems.Count > 0
            ? await ResolveHeadSourceFromEntrustedAsync(request.SourceItems)
            : null;
        var effectiveSourceGrade = request.SourcePlantGrade ?? headSource?.PlantGrade ?? entHeadSource?.PlantGrade ?? entity.SourcePlantGrade;
        var effectiveSourceSpec = request.SourceSpecification ?? (headSource == null ? entHeadSource?.Specification : null) ?? entity.SourceSpecification;
        var effectiveInputWeight = request.InputWeight ?? entity.InputWeight;
        var effectiveInputQuantity = request.InputQuantity ?? entity.InputQuantity;

        // 制成倍数必须大于0（与 CreateAsync 一致）；定尺族自动计算仅作前端默认填充，手动优先
        if (effectiveProductionRatio <= 0)
            throw new BusinessException("制成倍数必须大于0");

        // 断切倍率累乘（空 = 1）必须等于制成倍数（本次提交的生产模式优先，未提交则用现有；
        // 传空列表 = 全量删除生产模式，不回落旧组，与前端「无生产模式时不校验」一致）
        var effectiveCuttingRates = request.ProcessGroups != null
            ? request.ProcessGroups.Select(pg => pg.CuttingTreatment).ToList()
            : entity.ProcessGroups.Select(pg => pg.CuttingTreatment).ToList();
        if (effectiveCuttingRates.Count > 0)
        {
            var cuttingProduct = CalculateCuttingRateProduct(effectiveCuttingRates);
            if (cuttingProduct != effectiveProductionRatio)
                throw new BusinessException($"断切倍率累乘（{cuttingProduct.ToString("G29")}）与制成倍数（{effectiveProductionRatio}）不一致，请核对各生产模式的断切倍率");
        }

        if (string.IsNullOrWhiteSpace(effectivePlantGrade))
            throw new BusinessException("工厂牌号不能为空");
        if (string.IsNullOrWhiteSpace(effectiveSpec))
            throw new BusinessException("规格不能为空");
        if (string.IsNullOrWhiteSpace(effectiveDelivery))
            throw new BusinessException("交货状态不能为空");
        if (string.IsNullOrWhiteSpace(effectiveMaterialName))
            throw new BusinessException("物料名称不能为空");
        // 制造状态必填（与 CreateAsync 一致）
        if (string.IsNullOrWhiteSpace(effectiveManufacturingStatus))
            throw new BusinessException("制造状态不能为空");
        // 长度状态：允许为空（2026-10-16 起不再必填）
        // 非工单不校验总重量/总支数
        var skipWeightQuantityCheck = request.WorkOrderNo == NotWorkOrder || entity.WorkOrderNo == NotWorkOrder;
        if (!skipWeightQuantityCheck)
        {
            if (effectiveTotalWeight <= 0)
                throw new BusinessException("总重量必须大于0");
            // 定尺时总支数必须大于0
            if (effectiveLengthStatus.IsFixedFamily() && effectiveTotalQuantity <= 0)
                throw new BusinessException("总支数（定尺时必须大于0）");
        }
        if (string.IsNullOrWhiteSpace(effectiveSourceGrade))
            throw new BusinessException("仓库工厂牌号不能为空");
        if (string.IsNullOrWhiteSpace(effectiveSourceSpec))
            throw new BusinessException("仓库规格不能为空");
        if (effectiveInputWeight == null || effectiveInputWeight <= 0)
            throw new BusinessException("领料重量必须大于0");
        if (effectiveInputQuantity == null || effectiveInputQuantity <= 0)
            throw new BusinessException("领料支数必须大于0");

        // 工厂牌号验证（高代低）——对外加工来料为客供料，不校验工单牌号替代关系（与 CreateAsync 一致）
        if (!isExternalProcessing && !GradeSubstitutes.IsSubstitutable(effectivePlantGrade, effectiveSourceGrade))
            throw new BusinessException("仓库工厂牌号与工单工厂牌号不一致，且不可替代（仅允许高代低）");

        // ========== 有工单路径额外验证 ==========
        var effectiveWorkOrderNo = request.WorkOrderNo ?? entity.WorkOrderNo;
        if (effectiveWorkOrderNo != NotWorkOrder)
        {
            var effectiveSettlementMethod = request.SettlementMethod?.ToString() ?? entity.SettlementMethod;
            var effectiveStandardCode = request.StandardCode ?? entity.StandardCode;
            var effectiveTechnicalRequirements = request.TechnicalRequirements?.ToString() ?? entity.TechnicalRequirements;

            if (string.IsNullOrWhiteSpace(effectiveSettlementMethod))
                throw new BusinessException("结算方式不能为空");
            if (string.IsNullOrWhiteSpace(effectiveStandardCode))
                throw new BusinessException("产品标准编码不能为空");
            if (string.IsNullOrWhiteSpace(effectiveTechnicalRequirements))
                throw new BusinessException("技术要求不能为空");
        }

        // ========== 制造状态与制造物品业务规则 ==========
        // 订单成品：制造状态=交货状态 且 制态附录=交态附录
        // 临界成品：至少一个不等（制造状态≠交货状态 或 制态附录≠交态附录）
        // 备料：不校验
        var effectiveItem = request.ManufacturingItem ?? entity.ManufacturingItem;
        // 附录：SaveAllAsync 为整单快照保存，请求值即当前意图，直接以请求值为准（不做 ?? 实体兜底），
        // 否则用户把附录清空为「（无）」时会被复活成原值，使「临界成品」两维被误判为同时相等。
        var effectiveMfgAppendixStr = NormalizeAppendix(request.ManufacturingStatusAppendix);
        var effectiveDeliveryAppendixStr = NormalizeAppendix(request.DeliveryStateAppendix);
        var saveAllStatusEqual = effectiveManufacturingStatus == effectiveDelivery;
        var saveAllAppendixEqual = string.Equals(effectiveMfgAppendixStr, effectiveDeliveryAppendixStr, StringComparison.Ordinal);
        if (!isExternalProcessing && effectiveItem == OrderMatch.Order)
        {
            if (!saveAllStatusEqual)
                throw new BusinessException("制造物品为「订单成品」时，制造状态必须等于交货状态");
            if (!saveAllAppendixEqual)
                throw new BusinessException("制造物品为「订单成品」时，制态附录必须等于交态附录");
        }
        else if (!isExternalProcessing && effectiveItem == OrderMatch.Critical)
        {
            if (saveAllStatusEqual && saveAllAppendixEqual)
                throw new BusinessException("制造物品为「临界成品」时，制造状态与制态附录不能同时等于交货状态与交态附录");
        }

        // 工单号验证：非空；NotWorkOrder跳过；其他值必须在工单表中存在
        if (request.WorkOrderNo != null)
        {
            if (string.IsNullOrWhiteSpace(request.WorkOrderNo))
                throw new BusinessException("工单号不能为空（无对应工单请填写「非工单」）");

            if (request.WorkOrderNo != NotWorkOrder && request.WorkOrderNo != entity.WorkOrderNo)
            {
                var workOrderExists = await _context.WorkOrders.AnyAsync(w => w.WorkOrderNo == request.WorkOrderNo);
                if (!workOrderExists)
                    throw new BusinessException($"工单不存在 (WorkOrderNo={request.WorkOrderNo})");
            }
        }

        // ===== 1. 更新批次头字段 =====
        // 快照 6 个监控字段的旧值（用于变更日志对比）
        var oldWorkOrderNo = entity.WorkOrderNo;
        var oldProductionType = entity.ProductionType;
        var oldManufacturingItem = entity.ManufacturingItem;
        var oldProductionRatio = entity.ProductionRatio;
        var oldValidQty = entity.CurrentValidQty;
        var oldValidWeight = entity.CurrentValidWeight;
        // 快照定尺匹配派生列的上游字段旧值（LengthStatus/工单/订单，变更时级联重算生产记录+成检记录）
        var oldLengthStatus = entity.LengthStatus;
        var oldSalesOrderNo = entity.SalesOrderNo;

        entity.TagNo = request.TagNo ?? entity.TagNo;
        entity.OpeningDate = request.OpeningDate?.Date ?? entity.OpeningDate;
        entity.Remark3 = request.Remark3 ?? entity.Remark3;
        entity.Remark2 = request.Remark2 ?? entity.Remark2;
        entity.ProductionType = request.ProductionType?.ToString() ?? entity.ProductionType;
        entity.Remark = request.Remark ?? entity.Remark;
        entity.ManufacturingItem = request.ManufacturingItem ?? entity.ManufacturingItem;
        entity.SourceInventoryBatchNo = request.SourceInventoryBatchNo ?? entity.SourceInventoryBatchNo;
        entity.SourceMaterialType = request.SourceMaterialType ?? entity.SourceMaterialType;
        entity.SourceName = request.SourceName ?? entity.SourceName;
        // 仓库投料行的快照为权威值，覆盖上面按请求值写入的内容
        ApplyHeadSourceFromWarehouse(entity, headSource);
        // 对外加工投料行：无仓库投料时，按台账批次快照回填批次头来源字段
        if (headSource == null && entHeadSource.HasValue)
        {
            entity.SourceMaterialType = entHeadSource.Value.MaterialForm ?? entity.SourceMaterialType;
            entity.SourcePlantGrade = entHeadSource.Value.PlantGrade ?? entity.SourcePlantGrade;
            entity.SourceSpecification = entHeadSource.Value.Specification ?? entity.SourceSpecification;
            entity.SourceInventoryBatchNo = entHeadSource.Value.EntrustedBatchNo ?? entity.SourceInventoryBatchNo;
        }
        // 炉号允许在编辑页手动修改（2026-12-16）：请求有值时优先于仓库/台账快照
        entity.SourceHeatNo = request.SourceHeatNo ?? entity.SourceHeatNo;
        // 工厂牌号允许在编辑页手动修改（2026-12-27）：请求有值时优先于仓库/台账快照
        entity.SourcePlantGrade = request.SourcePlantGrade ?? entity.SourcePlantGrade;
        entity.SourceSpecification = request.SourceSpecification ?? entity.SourceSpecification;
        entity.SourceLengthStatus = request.SourceLengthStatus?.ToString() ?? entity.SourceLengthStatus;
        entity.SourceUnitWeight = request.SourceUnitWeight ?? entity.SourceUnitWeight;
        entity.InputQuantity = request.InputQuantity ?? entity.InputQuantity;
        entity.InputWeight = request.InputWeight ?? entity.InputWeight;
        entity.InputType = request.InputType ?? entity.InputType;
        entity.SourceRemark = request.SourceRemark ?? entity.SourceRemark;
        entity.SourceProductionNo = request.SourceProductionNo ?? entity.SourceProductionNo;
        // 2026-11-11：有效投料恒等于领料量 —— 不存在独立的数值变更逻辑；
        // 「编号拆分」直接改的是源批次的领料支数/重量，此处随之同步。
        entity.CurrentValidQty = entity.InputQuantity;
        entity.CurrentValidWeight = (int?)entity.InputWeight;
        if (request.IsForceCompleted.HasValue) entity.IsForceCompleted = request.IsForceCompleted.Value;
        entity.ProductionRatio = effectiveProductionRatio;

        // 工单冗余字段（「非工单」时允许清空；正常时保留守卫防覆盖）
        var isNonWorkOrder = request.WorkOrderNo == NotWorkOrder;
        entity.WorkOrderNo = request.WorkOrderNo ?? (isNonWorkOrder ? "" : entity.WorkOrderNo);
        entity.SalesOrderNo = request.SalesOrderNo ?? (isNonWorkOrder ? "" : entity.SalesOrderNo);
        entity.SignDate = request.SignDate ?? (isNonWorkOrder ? default : entity.SignDate);
        entity.Salesman = request.Salesman ?? (isNonWorkOrder ? "" : entity.Salesman);
        entity.CustomerShortName = isNonWorkOrder ? request.CustomerShortName : (request.CustomerShortName ?? entity.CustomerShortName);
        entity.DeliveryDate = request.DeliveryDate ?? (isNonWorkOrder ? default : entity.DeliveryDate);
        entity.DelayPenalty = request.DelayPenalty ?? (isNonWorkOrder ? default : entity.DelayPenalty);
        entity.MaterialName = request.MaterialName?.ToString() ?? (isNonWorkOrder ? "" : entity.MaterialName);
        entity.SettlementMethod = request.SettlementMethod?.ToString() ?? (isNonWorkOrder ? "" : entity.SettlementMethod);
        entity.StandardCode = request.StandardCode ?? (isNonWorkOrder ? "" : entity.StandardCode);
        entity.DeliveryState = request.DeliveryState?.ToString() ?? (isNonWorkOrder ? "" : entity.DeliveryState);
        // 附录为可清空字段（「（无）」= null）：本方法为整单快照保存，直接以请求值为准、不做 ?? 实体兜底，
        // 否则用户清空后会被复活成原值，导致「临界成品」被判为两维同时相等而无法保存。
        entity.DeliveryStateAppendix = request.DeliveryStateAppendix;
        entity.ManufacturingStatus = request.ManufacturingStatus?.ToString() ?? (isNonWorkOrder ? "" : entity.ManufacturingStatus);
        entity.ManufacturingStatusAppendix = request.ManufacturingStatusAppendix;
        entity.StandardGrade = request.StandardGrade ?? (isNonWorkOrder ? null : entity.StandardGrade);
        entity.PlantGrade = request.PlantGrade ?? (isNonWorkOrder ? "" : entity.PlantGrade);
        entity.Specification = request.Specification ?? (isNonWorkOrder ? "" : entity.Specification);
        entity.OuterDiameterNegative = request.OuterDiameterNegative ?? (isNonWorkOrder ? default : entity.OuterDiameterNegative);
        entity.OuterDiameterPositive = request.OuterDiameterPositive ?? (isNonWorkOrder ? default : entity.OuterDiameterPositive);
        entity.WallThicknessNegative = request.WallThicknessNegative ?? (isNonWorkOrder ? default : entity.WallThicknessNegative);
        entity.WallThicknessPositive = request.WallThicknessPositive ?? (isNonWorkOrder ? default : entity.WallThicknessPositive);
        entity.LengthStatus = request.LengthStatus?.ToString() ?? (isNonWorkOrder ? "" : entity.LengthStatus);
        entity.MinLength = isNonWorkOrder ? request.MinLength : (request.MinLength ?? entity.MinLength);
        entity.MaxLength = isNonWorkOrder ? request.MaxLength : (request.MaxLength ?? entity.MaxLength);
        entity.TotalQuantity = request.TotalQuantity ?? (isNonWorkOrder ? default : entity.TotalQuantity);
        entity.TotalMeters = request.TotalMeters ?? (isNonWorkOrder ? default : entity.TotalMeters);
        entity.TotalWeight = request.TotalWeight ?? (isNonWorkOrder ? default : entity.TotalWeight);
        entity.TotalItemCount = request.TotalItemCount ?? (isNonWorkOrder ? default : entity.TotalItemCount);
        entity.ItemDetails = isNonWorkOrder ? request.ItemDetails : (request.ItemDetails ?? entity.ItemDetails);
        entity.TechnicalRequirements = request.TechnicalRequirements?.ToString() ?? (isNonWorkOrder ? "" : entity.TechnicalRequirements);

        // 技术要求快照 18 列（「工单技术要求」卡，前端可编辑）
        entity.SurfaceQuality = isNonWorkOrder ? request.SurfaceQuality : (request.SurfaceQuality ?? entity.SurfaceQuality);
        entity.LengthDeviation = isNonWorkOrder ? request.LengthDeviation : (request.LengthDeviation ?? entity.LengthDeviation);
        entity.Straightness = isNonWorkOrder ? request.Straightness : (request.Straightness ?? entity.Straightness);
        entity.Ovality = isNonWorkOrder ? request.Ovality : (request.Ovality ?? entity.Ovality);
        entity.Roughness = isNonWorkOrder ? request.Roughness : (request.Roughness ?? entity.Roughness);
        entity.PipeCap = isNonWorkOrder ? request.PipeCap : (request.PipeCap ?? entity.PipeCap);
        entity.PmiInspection = request.PmiInspection ?? entity.PmiInspection;
        entity.SurfaceInspection = request.SurfaceInspection ?? entity.SurfaceInspection;
        entity.Endoscopy = request.Endoscopy ?? entity.Endoscopy;
        entity.HydrostaticTest = request.HydrostaticTest ?? entity.HydrostaticTest;
        entity.UnderwaterPressure = request.UnderwaterPressure ?? entity.UnderwaterPressure;
        entity.EddyCurrent = request.EddyCurrent ?? entity.EddyCurrent;
        entity.UltrasonicTest = request.UltrasonicTest ?? entity.UltrasonicTest;
        entity.PortColoring = request.PortColoring ?? entity.PortColoring;
        entity.PrintingContent = isNonWorkOrder ? request.PrintingContent : (request.PrintingContent ?? entity.PrintingContent);
        entity.ColorMarkRequirement = isNonWorkOrder ? request.ColorMarkRequirement : (request.ColorMarkRequirement ?? entity.ColorMarkRequirement);
        entity.OtherRequirement = isNonWorkOrder ? request.OtherRequirement : (request.OtherRequirement ?? entity.OtherRequirement);

        // ========== 投料来源明细全量替换（2026-12-16「先拆再改」：不动源批次任何字段/量） ==========
        if (request.SourceItems != null)
        {
            await ValidateSourceItemsAsync(request.SourceItems, entity.Id);
            EnsureExternalProcessingTypeMatchesSources(request.SourceItems, isExternalProcessing);
            var sourceLinks = await ReplaceSourceItemsAsync(entity.Id, request.SourceItems);

            if (request.SourceItems.Count > 0)
            {
                entity.InputQuantity = request.SourceItems.Sum(s => s.InputQuantity);
                entity.InputWeight = request.SourceItems.Sum(s => s.InputWeight);
                // 投料类型后端权威推导：含仓库投料行 → 仓库投料；纯拆分 → 编号拆分
                entity.InputType = DeriveInputType(request.SourceItems);

                // 加工单号随投料自动带出（对外加工批次；与工单号并列）
                entity.ProcessingOrderNo = isExternalProcessing
                    ? await ResolveEntrustedProcessingOrderNoAsync(request.SourceItems)
                    : null;

                if (string.IsNullOrEmpty(entity.SourceInventoryBatchNo))
                {
                    var firstNo = sourceLinks.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.SnapshotInventoryBatchNo))?.SnapshotInventoryBatchNo;
                    if (!string.IsNullOrEmpty(firstNo))
                        entity.SourceInventoryBatchNo = firstNo;
                }
            }
        }

        // ===== 2. 更新状态（如有） =====
        if (request.Status != null)
        {
            var newStatus = request.Status.Value;
            if (newStatus != entity.Status)
            {
                entity.Status = newStatus;

                if (newStatus == BatchStatus.Completed)
                    entity.IsForceCompleted = true;
            }
        }

        // ===== 3. 全量替换生产模式 =====
        // 3a. 旧生产模式引用判定：无引用 → 删除；有引用 → 保留且只能原地更新
        //     （有引用的行若被请求删除/改名会造成 FK 悬空或记录错挂，改为明确报错阻止保存）
        var requestGroups = request.ProcessGroups ?? new List<CreateProcessGroupRequest>();
        HashSet<int> referencedIds = new();
        var refReasons = new Dictionary<int, List<string>>();
        HashSet<int> weighingReferencedIds = new();
        var batchWeighingRows = new List<BatchWeighing>();
        if (entity.ProcessGroups.Any())
        {
            var oldIds = entity.ProcessGroups.Select(pg => pg.Id).ToList();

            var referencedByRecord = await _context.ProductionRecords
                .Where(r => oldIds.Contains(r.ProcessGroupId))
                .Select(r => r.ProcessGroupId)
                .Distinct()
                .ToListAsync();

            // 多工段区间：起点或截止任一落在旧生产模式即视为被引用（End 为 FK NoAction）
            var outsourceRefs = await _context.SectionOutsources
                .Where(s => oldIds.Contains(s.ProcessGroupId) || oldIds.Contains(s.EndProcessGroupId))
                .Select(s => new { s.ProcessGroupId, s.EndProcessGroupId })
                .ToListAsync();
            var referencedByOutsource = outsourceRefs
                .SelectMany(s => new[] { s.ProcessGroupId, s.EndProcessGroupId })
                .Where(oldIds.Contains)
                .Distinct()
                .ToList();

            // 2026-10-18：检验记录（过程检 + 成检合并表）直挂生产模式行（FK NoAction），
            // 巡检 / 自检反馈同样直挂生产模式行，必须在删除前纳入引用判定。
            var referencedByQualityInspection = await _context.QualityInspectionRecords
                .Where(f => f.ProcessGroupId.HasValue && oldIds.Contains(f.ProcessGroupId.Value))
                .Select(f => f.ProcessGroupId!.Value)
                .Distinct()
                .ToListAsync();

            var referencedByInspectionPatrol = await _context.InspectionPatrols
                .Where(p => oldIds.Contains(p.ProcessGroupId))
                .Select(p => p.ProcessGroupId)
                .Distinct()
                .ToListAsync();

            var referencedByNonconformingFeedback = await _context.NonconformingFeedbacks
                .Where(f => oldIds.Contains(f.ProcessGroupId))
                .Select(f => f.ProcessGroupId)
                .Distinct()
                .ToListAsync();

            // 2026-12-16：轧拉坯称重记录直挂生产模式行（FK NoAction），但称重不构成「不能删除」的阻碍：
            // 请求仍保留同名生产模式 → 行原地复用（称重保留）；请求删除该生产模式 → 称重随生产模式一并删除。
            batchWeighingRows = await _context.BatchWeighings
                .Include(w => w.Attachments)
                .Where(w => oldIds.Contains(w.ProcessGroupId))
                .ToListAsync();
            weighingReferencedIds = batchWeighingRows.Select(w => w.ProcessGroupId).ToHashSet();

            void AddRefReasons(IEnumerable<int> ids, string reason)
            {
                foreach (var pgId in ids)
                {
                    if (!refReasons.TryGetValue(pgId, out var list))
                        refReasons[pgId] = list = new List<string>();
                    if (!list.Contains(reason)) list.Add(reason);
                }
            }
            AddRefReasons(referencedByRecord, "生产记录");
            AddRefReasons(referencedByOutsource, "委外记录");
            AddRefReasons(referencedByQualityInspection, "检验记录");
            AddRefReasons(referencedByInspectionPatrol, "巡检记录");
            AddRefReasons(referencedByNonconformingFeedback, "自检反馈");

            referencedIds = new HashSet<int>(refReasons.Keys);
        }

        // 3b. 被引用保留行与请求行配对（必须在首次 SaveChanges 之前完成校验，失败即不落库）
        // 配对规则：① 同序号且同生产模式名 → 精确配对；② 剩余请求行与同名未配对保留行按顺序配对
        // ⚠️ 不能只用「SequenceNumber 相等」判定：历史数据存在序号缺口（如批次 2601-467 仅一条成检行但序号=2），
        //    且纯位置配对会把请求的其它工段覆盖到被引用行上（记录错挂），故必须同名才允许配对。
        var retainedGroups = entity.ProcessGroups
            .Where(pg => referencedIds.Contains(pg.Id) || weighingReferencedIds.Contains(pg.Id))
            .OrderBy(pg => pg.SequenceNumber)
            .ThenBy(pg => pg.Id)
            .ToList();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        string NormalizeProcessName(string? name)
        {
            var trimmed = (name ?? "").Trim();
            return processNameMap.TryGetValue(trimmed, out var cn) ? cn.Trim() : trimmed;
        }
        bool SameProcessName(string? a, string? b)
            => string.Equals(NormalizeProcessName(a), NormalizeProcessName(b), StringComparison.OrdinalIgnoreCase);

        var pairedGroups = new Dictionary<int, ProcessGroup>();
        var pairedGroupIds = new HashSet<int>();
        for (int i = 0; i < requestGroups.Count; i++)
        {
            var seq = i + 1;
            var exact = retainedGroups.FirstOrDefault(pg => !pairedGroupIds.Contains(pg.Id)
                && pg.SequenceNumber == seq
                && SameProcessName(pg.ProcessName, requestGroups[i].ProcessName));
            if (exact != null)
            {
                pairedGroups[i] = exact;
                pairedGroupIds.Add(exact.Id);
            }
        }
        for (int i = 0; i < requestGroups.Count; i++)
        {
            if (pairedGroups.ContainsKey(i)) continue;
            var next = retainedGroups.FirstOrDefault(pg => !pairedGroupIds.Contains(pg.Id)
                && SameProcessName(pg.ProcessName, requestGroups[i].ProcessName));
            if (next == null) continue;
            pairedGroups[i] = next;
            pairedGroupIds.Add(next.Id);
        }

        // 未被任何请求行认领的保留行 = 用户要求删除/改名的生产模式，但存在关联记录 → 需确认清理后保存
        // （仅称重引用的行不阻断：未配对即随生产模式一并删除，见下方 3c）
        var blockedGroups = retainedGroups
            .Where(pg => !pairedGroupIds.Contains(pg.Id) && referencedIds.Contains(pg.Id))
            .ToList();
        // 关联记录清理（2026-12-17）：被拒绝删除的关联记录不再直接报错，改为「首次返回统计 → 前端二次确认 →
        // 携 ForceDeleteRelated=true 重提交，在同一保存流程中一并清理」。清理逻辑与各模块删除口径对齐：
        // 生产记录无磁盘附件；检验/巡检/自检反馈/称重先删磁盘附件文件；巡检断开 Ncr 来源引用；Ncr 来源自检反馈由 FK SetNull；
        // 委外记录连同其回收记录一并清理（确认统计中单列回收记录数量）。
        var cleanupRemovedProcessNames = new List<string>();
        var cleanupProdRecords = new List<ProductionRecord>();
        var cleanupOutsources = new List<SectionOutsource>();
        var cleanupOutsourceRecoveries = new List<OutsourceRecovery>();
        var cleanupInspections = new List<QualityInspectionRecord>();
        var cleanupPatrols = new List<InspectionPatrol>();
        var cleanupFeedbacks = new List<NonconformingFeedback>();
        var cleanupWeighingIds = new HashSet<int>();
        if (blockedGroups.Count > 0)
        {
            var removeGroupIds = entity.ProcessGroups
                .Where(pg => !pairedGroupIds.Contains(pg.Id))
                .Select(pg => pg.Id)
                .ToList();

            cleanupRemovedProcessNames = entity.ProcessGroups
                .Where(pg => removeGroupIds.Contains(pg.Id))
                .OrderBy(pg => pg.SequenceNumber).ThenBy(pg => pg.Id)
                .Select(pg => processNameMap.TryGetValue(pg.ProcessName, out var cn) ? cn : pg.ProcessName)
                .Distinct()
                .ToList();

            cleanupProdRecords = await _context.ProductionRecords
                .Where(r => removeGroupIds.Contains(r.ProcessGroupId))
                .ToListAsync();

            cleanupOutsources = await _context.SectionOutsources
                .Include(s => s.OutsourceRecoveries)
                .Where(s => removeGroupIds.Contains(s.ProcessGroupId) || removeGroupIds.Contains(s.EndProcessGroupId))
                .ToListAsync();
            cleanupOutsourceRecoveries = cleanupOutsources.SelectMany(s => s.OutsourceRecoveries).ToList();

            cleanupInspections = await _context.QualityInspectionRecords
                .Include(r => r.Attachments)
                .Where(r => r.ProcessGroupId.HasValue && removeGroupIds.Contains(r.ProcessGroupId.Value))
                .ToListAsync();

            cleanupPatrols = await _context.InspectionPatrols
                .Include(p => p.Attachments)
                .Where(p => removeGroupIds.Contains(p.ProcessGroupId))
                .ToListAsync();

            cleanupFeedbacks = await _context.NonconformingFeedbacks
                .Include(f => f.Attachments)
                .Where(f => removeGroupIds.Contains(f.ProcessGroupId))
                .ToListAsync();

            cleanupWeighingIds = batchWeighingRows
                .Where(w => removeGroupIds.Contains(w.ProcessGroupId))
                .Select(w => w.Id)
                .ToHashSet();

            var impact = new BatchCleanupImpactDto
            {
                RemovedProcessNames = cleanupRemovedProcessNames,
                ProductionRecordCount = cleanupProdRecords.Count,
                SectionOutsourceCount = cleanupOutsources.Count,
                OutsourceRecoveryCount = cleanupOutsourceRecoveries.Count,
                QualityInspectionCount = cleanupInspections.Count,
                InspectionPatrolCount = cleanupPatrols.Count,
                NonconformingFeedbackCount = cleanupFeedbacks.Count,
                BatchWeighingCount = cleanupWeighingIds.Count
            };
            var cleanupToken = BuildCleanupToken(
                removeGroupIds,
                cleanupProdRecords.Select(r => r.Id),
                cleanupOutsources.Select(s => s.Id),
                cleanupOutsourceRecoveries.Select(r => r.Id),
                cleanupInspections.Select(r => r.Id),
                cleanupPatrols.Select(p => p.Id),
                cleanupFeedbacks.Select(f => f.Id),
                cleanupWeighingIds);

            if (!request.ForceDeleteRelated)
            {
                // 首次提交：不落库（下方尚未有任何 SaveChanges），返回统计供前端二次确认
                return new SaveBatchResponse
                {
                    RowVersion = entity.RowVersion,
                    Status = entity.Status,
                    RequiresCleanupConfirm = true,
                    CleanupImpact = impact,
                    CleanupToken = cleanupToken
                };
            }

            // 确认清理：令牌不一致说明两次提交之间关联记录已变化 → 中止，避免删除超出确认范围的数据
            if (!string.Equals(request.CleanupToken, cleanupToken, StringComparison.OrdinalIgnoreCase))
                throw new BusinessException("关联记录已发生变化，请重新确认后保存");

            // ① 删除附件磁盘文件（与各模块删除顺序一致：先文件后记录；生产记录附件沿用既有口径不删盘）
            if (_attachmentStorage != null)
            {
                foreach (var att in cleanupInspections.SelectMany(r => r.Attachments))
                    await _attachmentStorage.DeleteAsync(att.StoredName);
                foreach (var att in cleanupPatrols.SelectMany(r => r.Attachments))
                    await _attachmentStorage.DeleteAsync(att.StoredName);
                foreach (var att in cleanupFeedbacks.SelectMany(r => r.Attachments))
                    await _attachmentStorage.DeleteAsync(att.StoredName);
                foreach (var att in batchWeighingRows
                    .Where(w => cleanupWeighingIds.Contains(w.Id))
                    .SelectMany(w => w.Attachments))
                    await _attachmentStorage.DeleteAsync(att.StoredName);
            }

            // ② 巡检单删除前断开 Ncr 来源引用（FK NoAction，Ncr 本体保留）
            if (cleanupPatrols.Count > 0)
            {
                var patrolIds = cleanupPatrols.Select(p => p.Id).ToList();
                var linkedNcrs = await _context.Ncrs
                    .Where(n => n.InspectionPatrolId.HasValue && patrolIds.Contains(n.InspectionPatrolId.Value))
                    .ToListAsync();
                foreach (var ncr in linkedNcrs)
                    ncr.InspectionPatrolId = null;
            }

            // ③ 删除关联记录本体（随下方 3c 的 SaveChanges 一并提交）
            if (cleanupProdRecords.Count > 0)
                _context.ProductionRecords.RemoveRange(cleanupProdRecords);
            if (cleanupOutsourceRecoveries.Count > 0)
                _context.OutsourceRecoveries.RemoveRange(cleanupOutsourceRecoveries);
            if (cleanupOutsources.Count > 0)
                _context.SectionOutsources.RemoveRange(cleanupOutsources);
            if (cleanupInspections.Count > 0)
                _context.QualityInspectionRecords.RemoveRange(cleanupInspections);
            if (cleanupPatrols.Count > 0)
                _context.InspectionPatrols.RemoveRange(cleanupPatrols);
            if (cleanupFeedbacks.Count > 0)
                _context.NonconformingFeedbacks.RemoveRange(cleanupFeedbacks);
        }

        // 成检行唯一性：最终行集 = 未被请求行复用的保留行 + 请求行
        var finalInspectionCount = retainedGroups
                .Count(pg => !pairedGroupIds.Contains(pg.Id) && IsFinalInspectionGroupName(pg.ProcessName, processNameMap))
            + requestGroups.Count(g => IsFinalInspectionGroupName(g.ProcessName, processNameMap));
        if (finalInspectionCount > 1)
            throw new BusinessException("同一批次仅允许一条「成检」生产模式");

        // 3c. 先提交删除（未配对的旧行），避免后续 INSERT 与旧记录主键冲突
        //     未配对旧行（含已确认清理关联记录的原被引用行）及其称重记录一并删除；
        //     未确认清理时 blockedGroups 已在上方抛出，此处不会误删被引用行。
        var removableGroups = entity.ProcessGroups
            .Where(pg => !pairedGroupIds.Contains(pg.Id))
            .ToList();
        if (removableGroups.Count > 0)
        {
            var removableIds = removableGroups.Select(pg => pg.Id).ToHashSet();
            var weighingsToRemove = batchWeighingRows
                .Where(w => removableIds.Contains(w.ProcessGroupId))
                .ToList();
            if (weighingsToRemove.Count > 0)
                _context.BatchWeighings.RemoveRange(weighingsToRemove);
            _context.ProcessGroups.RemoveRange(removableGroups);
        }
        await _context.SaveChangesAsync();

        // 清理关联记录后的缓存失效（与各模块删除路径同口径）：
        // 定尺记录 / 定尺成检记录删除 → 定尺联通视图与定尺筛选缓存失效；巡检 / 自检反馈 → 筛选上下文缓存失效
        if (cleanupProdRecords.Any(r => r.SectionName == SectionKeys.CutToLength)
            || cleanupInspections.Any(r =>
                string.Equals(r.SectionName, nameof(SectionKeys.Inspection), StringComparison.OrdinalIgnoreCase)
                && InspectionModeHelper.IsFinalInspectionMode(r.ProcessName)
                && !string.IsNullOrWhiteSpace(r.FixedLength)))
        {
            _fixedLengthWorkOrderService?.InvalidateCaches();
            _cache.Remove(CacheKeys.ProductionRecordCutLineFilterContexts);
        }
        if (cleanupPatrols.Count > 0)
            _cache.Remove(CacheKeys.InspectionPatrolFilterContexts);
        if (cleanupFeedbacks.Count > 0)
            _cache.Remove(CacheKeys.NonconformingFeedbackFilterContexts);
        if (blockedGroups.Count > 0)
        {
            await _operationLogService.AddLogAsync("Batch", id, "清理关联记录",
                $"删除生产模式「{string.Join("、", cleanupRemovedProcessNames)}」时一并清理关联记录："
                + $"生产记录{cleanupProdRecords.Count}个、委外记录{cleanupOutsources.Count}个（含回收记录{cleanupOutsourceRecoveries.Count}条）、"
                + $"检验记录{cleanupInspections.Count}个、巡检记录{cleanupPatrols.Count}个、"
                + $"自检反馈{cleanupFeedbacks.Count}个、称重记录{cleanupWeighingIds.Count}个", entity.ProductionBatchNo);
        }

        // 3d. 创建新生产模式
        //  - 已配对到保留的被引用行 → 原地更新（并修正序号，消除历史缺口）
        //  - 未配对 → 新增插入（旧记录已在 3c 删除，同序列号可安全插入）
        // 新增行先收集，待原地更新落盘后再插入（见下方第 4 步）
        var newGroups = new List<ProcessGroup>();
        for (int i = 0; i < requestGroups.Count; i++)
        {
            var pgReq = requestGroups[i];
            var seq = i + 1;

            // 若该位置已配对到被引用的保留行，原地更新（并顺带修正序号，消除历史缺口）
            pairedGroups.TryGetValue(i, out var existingReferenced);
            if (existingReferenced != null)
            {
                existingReferenced.SequenceNumber = seq;
                existingReferenced.ProcessName = pgReq.ProcessName;
                existingReferenced.ManufacturingSpec = pgReq.ManufacturingSpec;
                existingReferenced.OuterDiameterTolerance = pgReq.OuterDiameterTolerance;
                existingReferenced.WallThicknessTolerance = pgReq.WallThicknessTolerance;
                existingReferenced.ManufacturingLength = pgReq.ManufacturingLength;
                existingReferenced.CuttingTreatment = pgReq.CuttingTreatment;
                existingReferenced.InnerDieSpec = pgReq.InnerDieSpec;
                existingReferenced.HeatTreatmentTemp = pgReq.HeatTreatmentTemp;
                existingReferenced.HeatTreatmentSoak = pgReq.HeatTreatmentSoak;
                existingReferenced.Remark = pgReq.Remark;
                existingReferenced.ColdRolling = pgReq.ColdRolling;
                existingReferenced.OilPipeCut = pgReq.OilPipeCut;
                existingReferenced.Degrease = pgReq.Degrease;
                existingReferenced.EmulsionWash = pgReq.EmulsionWash;
                existingReferenced.UltrasonicWash = pgReq.UltrasonicWash;
                existingReferenced.ClothPolish = pgReq.ClothPolish;
                existingReferenced.BrightAnnealing = pgReq.BrightAnnealing;
                existingReferenced.Solution = pgReq.Solution;
                existingReferenced.Straighten = pgReq.Straighten;
                existingReferenced.CutToLength = pgReq.CutToLength;
                existingReferenced.ThicknessMeasure = pgReq.ThicknessMeasure;
                existingReferenced.Pickle = pgReq.Pickle;
                existingReferenced.OuterPolish = pgReq.OuterPolish;
                existingReferenced.InnerPolish = pgReq.InnerPolish;
                existingReferenced.InnerGrinding = pgReq.InnerGrinding;
                existingReferenced.OuterSpotGrinding = pgReq.OuterSpotGrinding;
                existingReferenced.SandBlasting = pgReq.SandBlasting;
                existingReferenced.ShotBlasting = pgReq.ShotBlasting;
                existingReferenced.Inspection = pgReq.Inspection;
                existingReferenced.WeldingHead = pgReq.WeldingHead;
                existingReferenced.Welding = pgReq.Welding;
                existingReferenced.Lubrication = pgReq.Lubrication;
                existingReferenced.Packing = pgReq.Packing;
                existingReferenced.Warehouse = pgReq.Warehouse;
                existingReferenced.Extra1 = pgReq.Extra1;
                existingReferenced.Extra2 = pgReq.Extra2;
                // 6 个库内自定义工段（2026-09-27 提升为一等工段）
                existingReferenced.ColdDraw = pgReq.ColdDraw;
                existingReferenced.EndCutting = pgReq.EndCutting;
                existingReferenced.InspectionSpare1 = pgReq.InspectionSpare1;
                existingReferenced.InspectionSpare2 = pgReq.InspectionSpare2;
                existingReferenced.Chamfering = pgReq.Chamfering;
                existingReferenced.OtherDeformation = pgReq.OtherDeformation;
                existingReferenced.PMIInspection = pgReq.PMIInspection;
                existingReferenced.Endoscopy = pgReq.Endoscopy;
                existingReferenced.HydrostaticPressure = pgReq.HydrostaticPressure;
                existingReferenced.UnderwaterPneumatic = pgReq.UnderwaterPneumatic;
                existingReferenced.EddyCurrent = pgReq.EddyCurrent;
                existingReferenced.Ultrasonic = pgReq.Ultrasonic;
                existingReferenced.PortColoring = pgReq.PortColoring;
                continue;
            }

            var pg = new ProcessGroup
            {
                ProductionBatchId = id,
                SequenceNumber = seq,
                ProcessName = pgReq.ProcessName,
                ManufacturingSpec = pgReq.ManufacturingSpec,
                OuterDiameterTolerance = pgReq.OuterDiameterTolerance,
                WallThicknessTolerance = pgReq.WallThicknessTolerance,
                ManufacturingLength = pgReq.ManufacturingLength,
                CuttingTreatment = pgReq.CuttingTreatment,
                InnerDieSpec = pgReq.InnerDieSpec,
                HeatTreatmentTemp = pgReq.HeatTreatmentTemp,
                HeatTreatmentSoak = pgReq.HeatTreatmentSoak,
                Remark = pgReq.Remark,
                ColdRolling = pgReq.ColdRolling,
                OilPipeCut = pgReq.OilPipeCut,
                Degrease = pgReq.Degrease,
                EmulsionWash = pgReq.EmulsionWash,
                UltrasonicWash = pgReq.UltrasonicWash,
                ClothPolish = pgReq.ClothPolish,
                BrightAnnealing = pgReq.BrightAnnealing,
                Solution = pgReq.Solution,
                Straighten = pgReq.Straighten,
                CutToLength = pgReq.CutToLength,
                ThicknessMeasure = pgReq.ThicknessMeasure,
                Pickle = pgReq.Pickle,
                OuterPolish = pgReq.OuterPolish,
                InnerPolish = pgReq.InnerPolish,
                InnerGrinding = pgReq.InnerGrinding,
                OuterSpotGrinding = pgReq.OuterSpotGrinding,
                SandBlasting = pgReq.SandBlasting,
                ShotBlasting = pgReq.ShotBlasting,
                Inspection = pgReq.Inspection,
                WeldingHead = pgReq.WeldingHead,
                Welding = pgReq.Welding,
                Lubrication = pgReq.Lubrication,
                Packing = pgReq.Packing,
                Warehouse = pgReq.Warehouse,
                Extra1 = pgReq.Extra1,
                Extra2 = pgReq.Extra2,
                // 6 个库内自定义工段（2026-09-27 提升为一等工段）
                ColdDraw = pgReq.ColdDraw,
                EndCutting = pgReq.EndCutting,
                InspectionSpare1 = pgReq.InspectionSpare1,
                InspectionSpare2 = pgReq.InspectionSpare2,
                Chamfering = pgReq.Chamfering,
                OtherDeformation = pgReq.OtherDeformation,
                PMIInspection = pgReq.PMIInspection,
                Endoscopy = pgReq.Endoscopy,
                HydrostaticPressure = pgReq.HydrostaticPressure,
                UnderwaterPneumatic = pgReq.UnderwaterPneumatic,
                EddyCurrent = pgReq.EddyCurrent,
                Ultrasonic = pgReq.Ultrasonic,
                PortColoring = pgReq.PortColoring
            };
            ApplyFinalInspectionRowDefaults(pg, entity.LengthStatus, processNameMap);
            newGroups.Add(pg);
        }

        // ===== 4. 提交生产模式变更 =====
        // 先落盘原地更新（含序号修正），再插入新增行：
        // 否则同一次 SaveChanges 中 INSERT 可能先于 UPDATE 执行，与 UK_ProcessGroup_Seq 产生瞬时唯一键冲突。
        await _context.SaveChangesAsync();
        if (newGroups.Count > 0)
        {
            _context.ProcessGroups.AddRange(newGroups);
            await _context.SaveChangesAsync();
        }

        // Note: FinalInspection 冗余字段已删除、NCR 工单号/牌号/规格改为查询时 JOIN 生产批次，
        // 故批次改工单号后无需再同步下游记录

        // 记录 6 个监控字段的变更日志（仅记录实际变化的字段）
        var changes = new List<string>();
        if (entity.WorkOrderNo != oldWorkOrderNo) changes.Add($"工单号: {oldWorkOrderNo} → {entity.WorkOrderNo}");
        if (entity.ProductionType != oldProductionType) changes.Add($"生产类型: {oldProductionType} → {entity.ProductionType}");
        if (entity.ManufacturingItem != oldManufacturingItem) changes.Add($"制造物品: {oldManufacturingItem} → {entity.ManufacturingItem}");
        if (entity.ProductionRatio != oldProductionRatio) changes.Add($"制成倍数: {oldProductionRatio} → {entity.ProductionRatio}");
        if (entity.CurrentValidQty != oldValidQty) changes.Add($"领料支数: {oldValidQty} → {entity.CurrentValidQty}");
        if (entity.CurrentValidWeight != oldValidWeight) changes.Add($"领料重量: {oldValidWeight?.ToString("G29")} → {entity.CurrentValidWeight?.ToString("G29")}kg");
        if (changes.Count > 0)
            await _operationLogService.AddLogAsync("Batch",id, "变更", string.Join("; ", changes), entity.ProductionBatchNo);


        // ===== 5. 生产模式已变更，刷新批次跟踪字段 =====
        await _productionRecordService.BatchUpdateBatchTrackingAsync(new[] { id });

        _logger.LogInformation("批量保存生产批次 {ProductionBatchNo} (Id={Id}), 生产模式={GroupCount}",
            entity.ProductionBatchNo, id, requestGroups.Count);

        await TryRefreshExecutionSummaryAsync(entity.WorkOrderNo);
        // 工单号变更时旧工单的投料量/可用余量须一并重算（同 OutboundWriteService 双刷模式）
        if (!string.IsNullOrEmpty(oldWorkOrderNo)
            && !string.Equals(oldWorkOrderNo, entity.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
            await TryRefreshExecutionSummaryAsync(oldWorkOrderNo);

        // 用料计划总览产能工量依赖完成批次有效产出与执行读模型档位，批次变更后一并重算
        await TryRefreshListSummaryAsync(entity.SalesOrderNo);
        if (!string.IsNullOrEmpty(oldSalesOrderNo)
            && !string.Equals(oldSalesOrderNo, entity.SalesOrderNo, StringComparison.OrdinalIgnoreCase))
            await TryRefreshListSummaryAsync(oldSalesOrderNo);

        return new SaveBatchResponse
        {
            RowVersion = entity.RowVersion,
            Status = entity.Status
        };
    }

    // ========== 批次拆分（编辑页拆分模式） ==========

    public async Task<string> GetNextSplitBatchNoAsync(int sourceBatchId)
    {
        var sourceBatchNo = await _context.ProductionBatches.AsNoTracking()
            .Where(b => b.Id == sourceBatchId)
            .Select(b => b.ProductionBatchNo)
            .FirstOrDefaultAsync();
        if (sourceBatchNo == null)
            throw new BusinessException($"源生产批次不存在 (Id={sourceBatchId})");

        var prefix = sourceBatchNo;
        var length = prefix.Length + 1;

        // SQL 端按 StartsWith 粗筛（库排序规则不区分大小写），内存按 Ordinal 前缀 + 长度 + 单个大写字母精确判定
        var candidates = await _context.ProductionBatches.AsNoTracking()
            .Where(b => b.ProductionBatchNo.StartsWith(prefix) && b.ProductionBatchNo.Length == length)
            .Select(b => b.ProductionBatchNo)
            .ToListAsync();

        var used = new HashSet<char>();
        foreach (var no in candidates)
        {
            if (no.Length != length) continue;
            if (!no.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var c = no[prefix.Length];
            if (c >= 'A' && c <= 'Z')
                used.Add(c);
        }

        for (var c = 'A'; c <= 'Z'; c++)
        {
            if (!used.Contains(c))
                return prefix + c;
        }

        throw new BusinessException($"原生产批号「{prefix}」的分批号（A-Z）已全部使用，无法继续拆分");
    }

    public async Task<ProductionBatchListDto> SplitBatchAsync(int sourceBatchId, SplitBatchRequest request)
    {
        var source = await _context.ProductionBatches
            .AsNoTracking()
            .Include(b => b.ProcessGroups)
            .FirstOrDefaultAsync(b => b.Id == sourceBatchId);
        if (source == null)
            throw new BusinessException($"源生产批次不存在 (Id={sourceBatchId})");

        // 批号规则：原生产批号 + 单个大写字母（A-Z）
        var splitNo = (request.ProductionBatchNo ?? "").Trim();
        var prefix = source.ProductionBatchNo;
        var validNo = splitNo.Length == prefix.Length + 1
            && splitNo.StartsWith(prefix, StringComparison.Ordinal)
            && splitNo[prefix.Length] >= 'A' && splitNo[prefix.Length] <= 'Z';
        if (!validNo)
            throw new BusinessException($"拆分生产批号必须为原生产批号「{prefix}」后加单个大写字母（A-Z）");
        if (await _context.ProductionBatches.AsNoTracking().AnyAsync(b => b.ProductionBatchNo == splitNo))
            throw new BusinessException($"生产批号「{splitNo}」已存在");

        // 投料来源：固定为一条「来自原批次」的编号拆分行
        var splitRows = request.SourceItems;
        var splitRow = splitRows?.Count == 1 ? splitRows[0] : null;
        if (splitRow == null
            || splitRow.SourceType != BatchInputType.SplitFromNumber
            || splitRow.SourceProductionBatchId != sourceBatchId)
            throw new BusinessException("批次拆分的投料来源必须是原批次的单一「编号拆分」行");
        if (splitRow.InputQuantity <= 0 || splitRow.InputWeight <= 0)
            throw new BusinessException("拆分批次领料支数与领料重量必须大于0");
        await ValidateSourceItemsAsync(splitRows, null);

        // ===== 子批次默认复制原批次全部字段（读取/跟踪派生字段不复制，随后由跟踪刷新重算） =====
        var child = new ProductionBatch
        {
            ProductionBatchNo = splitNo,
            Status = BatchStatus.None,
            TagNo = source.TagNo,
            OpeningDate = source.OpeningDate,
            ProductionType = source.ProductionType,
            ManufacturingItem = source.ManufacturingItem,
            ProductionRatio = source.ProductionRatio,
            IsForceCompleted = false,
            Remark3 = source.Remark3,
            Remark2 = source.Remark2,
            Remark = source.Remark,

            WorkOrderNo = source.WorkOrderNo,
            ProcessingOrderNo = source.ProcessingOrderNo,
            SalesOrderNo = source.SalesOrderNo,
            SignDate = source.SignDate,
            Salesman = source.Salesman,
            CustomerShortName = source.CustomerShortName,
            DeliveryDate = source.DeliveryDate,
            DelayPenalty = source.DelayPenalty,
            MaterialName = source.MaterialName,
            SettlementMethod = source.SettlementMethod,
            StandardCode = source.StandardCode,
            DeliveryState = source.DeliveryState,
            DeliveryStateAppendix = source.DeliveryStateAppendix,
            ManufacturingStatus = source.ManufacturingStatus,
            ManufacturingStatusAppendix = source.ManufacturingStatusAppendix,
            StandardGrade = source.StandardGrade,
            PlantGrade = source.PlantGrade,
            Specification = source.Specification,
            LengthStatus = source.LengthStatus,
            MinLength = source.MinLength,
            MaxLength = source.MaxLength,
            TotalQuantity = source.TotalQuantity,
            TotalMeters = source.TotalMeters,
            TotalWeight = source.TotalWeight,
            ProductUnitWeight = source.ProductUnitWeight,
            TotalItemCount = source.TotalItemCount,
            ItemDetails = source.ItemDetails,
            TechnicalRequirements = source.TechnicalRequirements,

            OuterDiameterNegative = source.OuterDiameterNegative,
            OuterDiameterPositive = source.OuterDiameterPositive,
            WallThicknessNegative = source.WallThicknessNegative,
            WallThicknessPositive = source.WallThicknessPositive,
            SurfaceQuality = source.SurfaceQuality,
            LengthDeviation = source.LengthDeviation,
            Straightness = source.Straightness,
            Ovality = source.Ovality,
            Roughness = source.Roughness,
            PipeCap = source.PipeCap,
            PmiInspection = source.PmiInspection,
            SurfaceInspection = source.SurfaceInspection,
            Endoscopy = source.Endoscopy,
            HydrostaticTest = source.HydrostaticTest,
            UnderwaterPressure = source.UnderwaterPressure,
            EddyCurrent = source.EddyCurrent,
            UltrasonicTest = source.UltrasonicTest,
            PortColoring = source.PortColoring,
            PrintingContent = source.PrintingContent,
            ColorMarkRequirement = source.ColorMarkRequirement,
            OtherRequirement = source.OtherRequirement,

            SourceInventoryBatchNo = source.SourceInventoryBatchNo,
            SourceMaterialType = source.SourceMaterialType,
            SourceName = source.SourceName,
            SourceHeatNo = source.SourceHeatNo,
            SourcePlantGrade = source.SourcePlantGrade,
            SourceSpecification = source.SourceSpecification,
            SourceLengthStatus = source.SourceLengthStatus,
            SourceUnitWeight = source.SourceUnitWeight,
            SourceRemark = source.SourceRemark,
            // 源生产批号 = 直接父批次（拆分行 SourceProductionBatchId 同源），供投料信息展示/检索/导出
            SourceProductionNo = source.ProductionBatchNo,

            InputQuantity = splitRow.InputQuantity,
            InputWeight = splitRow.InputWeight,
            InputType = BatchInputType.SplitFromNumber,
            CurrentValidQty = splitRow.InputQuantity,
            CurrentValidWeight = (int?)splitRow.InputWeight,
        };

        // ===== 请求字段覆盖（语义同 SaveAllAsync 头部覆盖：null = 保留原批次值） =====
        child.TagNo = request.TagNo ?? child.TagNo;
        child.OpeningDate = request.OpeningDate?.Date ?? child.OpeningDate;
        child.Remark3 = request.Remark3 ?? child.Remark3;
        child.Remark2 = request.Remark2 ?? child.Remark2;
        child.ProductionType = request.ProductionType?.ToString() ?? child.ProductionType;
        child.Remark = request.Remark ?? child.Remark;
        child.ManufacturingItem = request.ManufacturingItem ?? child.ManufacturingItem;
        child.SourceInventoryBatchNo = request.SourceInventoryBatchNo ?? child.SourceInventoryBatchNo;
        child.SourceMaterialType = request.SourceMaterialType ?? child.SourceMaterialType;
        child.SourceName = request.SourceName ?? child.SourceName;
        child.SourceHeatNo = request.SourceHeatNo ?? child.SourceHeatNo;
        child.SourcePlantGrade = request.SourcePlantGrade ?? child.SourcePlantGrade;
        child.SourceSpecification = request.SourceSpecification ?? child.SourceSpecification;
        child.SourceLengthStatus = request.SourceLengthStatus?.ToString() ?? child.SourceLengthStatus;
        child.SourceUnitWeight = request.SourceUnitWeight ?? child.SourceUnitWeight;
        child.SourceRemark = request.SourceRemark ?? child.SourceRemark;
        if (request.ProductionRatio.HasValue) child.ProductionRatio = request.ProductionRatio.Value;

        // 工单冗余字段（「非工单」时允许清空；正常时保留守卫防覆盖）
        var isNonWorkOrder = request.WorkOrderNo == NotWorkOrder;
        child.WorkOrderNo = request.WorkOrderNo ?? (isNonWorkOrder ? "" : child.WorkOrderNo);
        child.SalesOrderNo = request.SalesOrderNo ?? (isNonWorkOrder ? "" : child.SalesOrderNo);
        child.SignDate = request.SignDate ?? (isNonWorkOrder ? default : child.SignDate);
        child.Salesman = request.Salesman ?? (isNonWorkOrder ? "" : child.Salesman);
        child.CustomerShortName = isNonWorkOrder ? request.CustomerShortName : (request.CustomerShortName ?? child.CustomerShortName);
        child.DeliveryDate = request.DeliveryDate ?? (isNonWorkOrder ? default : child.DeliveryDate);
        child.DelayPenalty = request.DelayPenalty ?? (isNonWorkOrder ? default : child.DelayPenalty);
        child.MaterialName = request.MaterialName?.ToString() ?? (isNonWorkOrder ? "" : child.MaterialName);
        child.SettlementMethod = request.SettlementMethod?.ToString() ?? (isNonWorkOrder ? "" : child.SettlementMethod);
        child.StandardCode = request.StandardCode ?? (isNonWorkOrder ? "" : child.StandardCode);
        child.DeliveryState = request.DeliveryState?.ToString() ?? (isNonWorkOrder ? "" : child.DeliveryState);
        // 附录为可清空字段（「（无）」= null）：整单快照保存，直接以请求值为准（同 SaveAllAsync）
        child.DeliveryStateAppendix = request.DeliveryStateAppendix;
        child.ManufacturingStatus = request.ManufacturingStatus?.ToString() ?? (isNonWorkOrder ? "" : child.ManufacturingStatus);
        child.ManufacturingStatusAppendix = request.ManufacturingStatusAppendix;
        child.StandardGrade = request.StandardGrade ?? (isNonWorkOrder ? null : child.StandardGrade);
        child.PlantGrade = request.PlantGrade ?? (isNonWorkOrder ? "" : child.PlantGrade);
        child.Specification = request.Specification ?? (isNonWorkOrder ? "" : child.Specification);
        child.OuterDiameterNegative = request.OuterDiameterNegative ?? (isNonWorkOrder ? default : child.OuterDiameterNegative);
        child.OuterDiameterPositive = request.OuterDiameterPositive ?? (isNonWorkOrder ? default : child.OuterDiameterPositive);
        child.WallThicknessNegative = request.WallThicknessNegative ?? (isNonWorkOrder ? default : child.WallThicknessNegative);
        child.WallThicknessPositive = request.WallThicknessPositive ?? (isNonWorkOrder ? default : child.WallThicknessPositive);
        child.LengthStatus = request.LengthStatus?.ToString() ?? (isNonWorkOrder ? "" : child.LengthStatus);
        child.MinLength = isNonWorkOrder ? request.MinLength : (request.MinLength ?? child.MinLength);
        child.MaxLength = isNonWorkOrder ? request.MaxLength : (request.MaxLength ?? child.MaxLength);
        child.TotalQuantity = request.TotalQuantity ?? (isNonWorkOrder ? default : child.TotalQuantity);
        child.TotalMeters = request.TotalMeters ?? (isNonWorkOrder ? default : child.TotalMeters);
        child.TotalWeight = request.TotalWeight ?? (isNonWorkOrder ? default : child.TotalWeight);
        child.TotalItemCount = request.TotalItemCount ?? (isNonWorkOrder ? default : child.TotalItemCount);
        child.ItemDetails = isNonWorkOrder ? request.ItemDetails : (request.ItemDetails ?? child.ItemDetails);
        child.TechnicalRequirements = request.TechnicalRequirements?.ToString() ?? (isNonWorkOrder ? "" : child.TechnicalRequirements);

        // 技术要求快照 18 列（前端可编辑）
        child.SurfaceQuality = isNonWorkOrder ? request.SurfaceQuality : (request.SurfaceQuality ?? child.SurfaceQuality);
        child.LengthDeviation = isNonWorkOrder ? request.LengthDeviation : (request.LengthDeviation ?? child.LengthDeviation);
        child.Straightness = isNonWorkOrder ? request.Straightness : (request.Straightness ?? child.Straightness);
        child.Ovality = isNonWorkOrder ? request.Ovality : (request.Ovality ?? child.Ovality);
        child.Roughness = isNonWorkOrder ? request.Roughness : (request.Roughness ?? child.Roughness);
        child.PipeCap = isNonWorkOrder ? request.PipeCap : (request.PipeCap ?? child.PipeCap);
        child.PmiInspection = request.PmiInspection ?? child.PmiInspection;
        child.SurfaceInspection = request.SurfaceInspection ?? child.SurfaceInspection;
        child.Endoscopy = request.Endoscopy ?? child.Endoscopy;
        child.HydrostaticTest = request.HydrostaticTest ?? child.HydrostaticTest;
        child.UnderwaterPressure = request.UnderwaterPressure ?? child.UnderwaterPressure;
        child.EddyCurrent = request.EddyCurrent ?? child.EddyCurrent;
        child.UltrasonicTest = request.UltrasonicTest ?? child.UltrasonicTest;
        child.PortColoring = request.PortColoring ?? child.PortColoring;
        child.PrintingContent = isNonWorkOrder ? request.PrintingContent : (request.PrintingContent ?? child.PrintingContent);
        child.ColorMarkRequirement = isNonWorkOrder ? request.ColorMarkRequirement : (request.ColorMarkRequirement ?? child.ColorMarkRequirement);
        child.OtherRequirement = isNonWorkOrder ? request.OtherRequirement : (request.OtherRequirement ?? child.OtherRequirement);

        // ===== 子批次拆分不变量（覆盖任何请求值） =====
        child.ProductionBatchNo = splitNo;
        child.Status = BatchStatus.None;
        child.IsForceCompleted = false;
        child.InputType = BatchInputType.SplitFromNumber;
        child.InputQuantity = splitRow.InputQuantity;
        child.InputWeight = splitRow.InputWeight;
        child.CurrentValidQty = splitRow.InputQuantity;
        child.CurrentValidWeight = (int?)splitRow.InputWeight;
        child.SourceProductionNo = source.ProductionBatchNo;

        // ===== 生产模式：请求带值则按请求替换，否则复制原批次生产模式 =====
        var sourceGroups = source.ProcessGroups.OrderBy(pg => pg.SequenceNumber).ToList();

        // 生产模式校验（与 CreateAsync / SaveAllAsync 同口径）与断切倍率累乘校验
        // （拆分入口此前完全未校验，2602-068B 建成「制成倍数 4 / 断切倍率累乘 2」即由此漏网）
        var hasRequestGroups = request.ProcessGroups != null && request.ProcessGroups.Count > 0;
        IReadOnlyDictionary<string, string>? reqProcessNameMap = null;
        if (hasRequestGroups)
        {
            reqProcessNameMap = await _processDefService.GetProcessNameMapAsync();
            ValidateProcessGroupValues(request.ProcessGroups!, reqProcessNameMap, await GetProcessMainSectionMapAsync());
            EnsureSingleFinalInspectionGroup(request.ProcessGroups!, reqProcessNameMap);
        }
        var finalCuttingRates = hasRequestGroups
            ? request.ProcessGroups!.Select(pg => pg.CuttingTreatment)
            : sourceGroups.Select(s => s.CuttingTreatment);
        var cuttingProduct = CalculateCuttingRateProduct(finalCuttingRates);
        if (cuttingProduct != child.ProductionRatio)
            throw new BusinessException($"断切倍率累乘（{cuttingProduct.ToString("G29")}）与制成倍数（{child.ProductionRatio}）不一致，请核对各生产模式的断切倍率");

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            _context.ProductionBatches.Add(child);
            await _context.SaveChangesAsync();

            var groupsToAdd = new List<ProcessGroup>();
            if (request.ProcessGroups != null && request.ProcessGroups.Count > 0)
            {
                for (int i = 0; i < request.ProcessGroups.Count; i++)
                {
                    var pgReq = request.ProcessGroups[i];
                    var pg = new ProcessGroup
                    {
                        ProductionBatchId = child.Id,
                        SequenceNumber = i + 1,
                        ProcessName = pgReq.ProcessName,
                        ManufacturingSpec = pgReq.ManufacturingSpec,
                        OuterDiameterTolerance = pgReq.OuterDiameterTolerance,
                        WallThicknessTolerance = pgReq.WallThicknessTolerance,
                        ManufacturingLength = pgReq.ManufacturingLength,
                        CuttingTreatment = pgReq.CuttingTreatment,
                        InnerDieSpec = pgReq.InnerDieSpec,
                        HeatTreatmentTemp = pgReq.HeatTreatmentTemp,
                        HeatTreatmentSoak = pgReq.HeatTreatmentSoak,
                        Remark = pgReq.Remark,
                        ColdRolling = pgReq.ColdRolling,
                        OilPipeCut = pgReq.OilPipeCut,
                        Degrease = pgReq.Degrease,
                        EmulsionWash = pgReq.EmulsionWash,
                        UltrasonicWash = pgReq.UltrasonicWash,
                        ClothPolish = pgReq.ClothPolish,
                        BrightAnnealing = pgReq.BrightAnnealing,
                        Solution = pgReq.Solution,
                        Straighten = pgReq.Straighten,
                        CutToLength = pgReq.CutToLength,
                        ThicknessMeasure = pgReq.ThicknessMeasure,
                        Pickle = pgReq.Pickle,
                        OuterPolish = pgReq.OuterPolish,
                        InnerPolish = pgReq.InnerPolish,
                        InnerGrinding = pgReq.InnerGrinding,
                        OuterSpotGrinding = pgReq.OuterSpotGrinding,
                        SandBlasting = pgReq.SandBlasting,
                        ShotBlasting = pgReq.ShotBlasting,
                        Inspection = pgReq.Inspection,
                        WeldingHead = pgReq.WeldingHead,
                        Welding = pgReq.Welding,
                        Lubrication = pgReq.Lubrication,
                        Packing = pgReq.Packing,
                        Warehouse = pgReq.Warehouse,
                        Extra1 = pgReq.Extra1,
                        Extra2 = pgReq.Extra2,
                        ColdDraw = pgReq.ColdDraw,
                        EndCutting = pgReq.EndCutting,
                        InspectionSpare1 = pgReq.InspectionSpare1,
                        InspectionSpare2 = pgReq.InspectionSpare2,
                        Chamfering = pgReq.Chamfering,
                        OtherDeformation = pgReq.OtherDeformation,
                        PMIInspection = pgReq.PMIInspection,
                        Endoscopy = pgReq.Endoscopy,
                        HydrostaticPressure = pgReq.HydrostaticPressure,
                        UnderwaterPneumatic = pgReq.UnderwaterPneumatic,
                        EddyCurrent = pgReq.EddyCurrent,
                        Ultrasonic = pgReq.Ultrasonic,
                        PortColoring = pgReq.PortColoring
                    };
                    ApplyFinalInspectionRowDefaults(pg, child.LengthStatus, reqProcessNameMap);
                    groupsToAdd.Add(pg);
                }
            }
            else
            {
                for (int i = 0; i < sourceGroups.Count; i++)
                {
                    var s = sourceGroups[i];
                    groupsToAdd.Add(new ProcessGroup
                    {
                        ProductionBatchId = child.Id,
                        SequenceNumber = i + 1,
                        ProcessName = s.ProcessName,
                        ManufacturingSpec = s.ManufacturingSpec,
                        OuterDiameterTolerance = s.OuterDiameterTolerance,
                        WallThicknessTolerance = s.WallThicknessTolerance,
                        ManufacturingLength = s.ManufacturingLength,
                        CuttingTreatment = s.CuttingTreatment,
                        InnerDieSpec = s.InnerDieSpec,
                        HeatTreatmentTemp = s.HeatTreatmentTemp,
                        HeatTreatmentSoak = s.HeatTreatmentSoak,
                        Remark = s.Remark,
                        ColdRolling = s.ColdRolling,
                        OilPipeCut = s.OilPipeCut,
                        Degrease = s.Degrease,
                        EmulsionWash = s.EmulsionWash,
                        UltrasonicWash = s.UltrasonicWash,
                        ClothPolish = s.ClothPolish,
                        BrightAnnealing = s.BrightAnnealing,
                        Solution = s.Solution,
                        Straighten = s.Straighten,
                        CutToLength = s.CutToLength,
                        ThicknessMeasure = s.ThicknessMeasure,
                        Pickle = s.Pickle,
                        OuterPolish = s.OuterPolish,
                        InnerPolish = s.InnerPolish,
                        InnerGrinding = s.InnerGrinding,
                        OuterSpotGrinding = s.OuterSpotGrinding,
                        SandBlasting = s.SandBlasting,
                        ShotBlasting = s.ShotBlasting,
                        Inspection = s.Inspection,
                        WeldingHead = s.WeldingHead,
                        Welding = s.Welding,
                        Lubrication = s.Lubrication,
                        Packing = s.Packing,
                        Warehouse = s.Warehouse,
                        Extra1 = s.Extra1,
                        Extra2 = s.Extra2,
                        ColdDraw = s.ColdDraw,
                        EndCutting = s.EndCutting,
                        InspectionSpare1 = s.InspectionSpare1,
                        InspectionSpare2 = s.InspectionSpare2,
                        Chamfering = s.Chamfering,
                        OtherDeformation = s.OtherDeformation,
                        PMIInspection = s.PMIInspection,
                        Endoscopy = s.Endoscopy,
                        HydrostaticPressure = s.HydrostaticPressure,
                        UnderwaterPneumatic = s.UnderwaterPneumatic,
                        EddyCurrent = s.EddyCurrent,
                        Ultrasonic = s.Ultrasonic,
                        PortColoring = s.PortColoring
                    });
                }
            }

            if (groupsToAdd.Count > 0)
            {
                _context.ProcessGroups.AddRange(groupsToAdd);
                await _context.SaveChangesAsync();
            }

            // 投料来源明细：单条「来自原批次」的编号拆分行
            var links = await BuildSourceInventoryItemsAsync(child.Id, splitRows);
            if (links.Count > 0)
            {
                _context.ProductionBatchInventories.AddRange(links);
                await _context.SaveChangesAsync();
            }

            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        // 刷新批次跟踪字段
        await _productionRecordService.RefreshBatchTrackingFieldsAsync(child.Id);

        _logger.LogInformation("拆分创建生产批次 {ProductionBatchNo} (原批次: {SourceBatchNo})", splitNo, source.ProductionBatchNo);

        await _operationLogService.AddLogAsync("Batch", child.Id, "拆分", $"由原批次 {source.ProductionBatchNo} 拆分创建，领料支数={child.InputQuantity}, 领料重量={child.InputWeight?.ToString("G29")}kg", child.ProductionBatchNo);

        await TryRefreshExecutionSummaryAsync(child.WorkOrderNo);
        await TryRefreshListSummaryAsync(child.SalesOrderNo);

        return new ProductionBatchListDto
        {
            Id = child.Id,
            ProductionBatchNo = child.ProductionBatchNo,
            Status = child.Status,
            TagNo = child.TagNo,
            OpeningDate = child.OpeningDate,
            WorkOrderNo = child.WorkOrderNo,
            ProcessingOrderNo = child.ProcessingOrderNo,
            CreatedTime = child.CreatedTime,
            CreatedBy = child.CreatedBy
        };
    }

    public async Task<List<SplitAlertDto>> GetSplitAlertsAsync()
    {
        // 编号拆分来源行：子批次 → 源批次（直接父子关系，递归时按直接子批次统计）
        var splitLinks = await _context.ProductionBatchInventories.AsNoTracking()
            .Where(pbi => pbi.SourceType == BatchInputType.SplitFromNumber && pbi.SourceProductionBatchId != null)
            .Select(pbi => new { ChildId = pbi.ProductionBatchId, SourceId = pbi.SourceProductionBatchId!.Value })
            .ToListAsync();

        if (splitLinks.Count == 0)
            return new List<SplitAlertDto>();

        // 每个源批次的直接子批次（去重）
        var childrenBySource = splitLinks
            .GroupBy(l => l.SourceId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(l => l.ChildId).Distinct().ToList());

        var childIds = childrenBySource.Values.SelectMany(v => v).Distinct().ToList();
        var childWeights = new Dictionary<int, decimal>();
        foreach (var chunk in childIds.Chunk(1000))
        {
            var chunkList = chunk.ToList();
            var rows = await _context.ProductionBatches.AsNoTracking()
                .Where(b => chunkList.Contains(b.Id))
                .Select(b => new { b.Id, b.InputWeight })
                .ToListAsync();
            foreach (var r in rows)
                childWeights[r.Id] = r.InputWeight ?? 0m;
        }

        var sourceIds = childrenBySource.Keys.ToList();
        var sources = await _context.ProductionBatches.AsNoTracking()
            .Where(b => sourceIds.Contains(b.Id))
            .Select(b => new
            {
                b.Id,
                b.ProductionBatchNo,
                b.WorkOrderNo,
                b.Status,
                b.InputWeight
            })
            .ToListAsync();

        // 拆分重量可疑判定倍率（配置表 ProductionThreshold，缺省 1.1 / 0.8）
        var splitWeightMaxRatio = await GetConfigAsync("ProductionThreshold", "SplitWeightMaxRatio", 1.1m);
        var splitWeightMinRatio = await GetConfigAsync("ProductionThreshold", "SplitWeightMinRatio", 0.8m);

        var result = new List<SplitAlertDto>();
        foreach (var s in sources)
        {
            if (!childrenBySource.TryGetValue(s.Id, out var children) || children.Count == 0)
                continue;

            var x = s.InputWeight ?? 0m;
            var y = children.Count;
            var z = children.Sum(cid => childWeights.GetValueOrDefault(cid, 0m));

            var mustFix = !string.Equals(s.WorkOrderNo, NotWorkOrder, StringComparison.Ordinal)
                || s.Status != BatchStatus.Completed;
            var suspicious = z > x * splitWeightMaxRatio || z < x * splitWeightMinRatio;

            if (!mustFix && !suspicious)
                continue;

            result.Add(new SplitAlertDto
            {
                ProductionBatchId = s.Id,
                ProductionBatchNo = s.ProductionBatchNo,
                OriginalWeight = x,
                SplitCount = y,
                SplitWeight = z,
                MustBeNotWorkOrderAndCompleted = mustFix,
                QuantitySuspicious = suspicious
            });
        }

        var ordered = result.OrderBy(r => r.ProductionBatchNo, StringComparer.Ordinal).ToList();
        _logger.LogInformation("批次拆分通知查询完成: 共 {Count} 条", ordered.Count);
        return ordered;
    }

    // ========== 生产模式 ==========

    public async Task<List<ProcessGroupDto>> GetProcessGroupsAsync(int batchId)
    {
        var groups = await _context.ProcessGroups
            .AsNoTracking()
            .Where(pg => pg.ProductionBatchId == batchId)
            .OrderBy(pg => pg.SequenceNumber)
            .Select(pg => ToGroupDto(pg))
            .ToListAsync();

        return groups;
    }

    public async Task<ProcessGroupDto> AddProcessGroupAsync(int batchId, CreateProcessGroupRequest request)
    {
        var batch = await _context.ProductionBatches.FindAsync(batchId);
        if (batch == null)
            throw new BusinessException($"生产批次不存在 (Id={batchId})");

        // 「成检」生产模式行同批次唯一（2026-10-18）
        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        var finalInspectionDisplay = processNameMap.TryGetValue(ProcessKeys.AdditionalFinalInspection, out var fiName) && !string.IsNullOrWhiteSpace(fiName)
            ? fiName.Trim()
            : ProcessNames.AdditionalFinalInspection;
        if (IsFinalInspectionGroupName(request.ProcessName, processNameMap)
            && await _context.ProcessGroups.AnyAsync(pg => pg.ProductionBatchId == batchId
                && (pg.ProcessName == ProcessKeys.AdditionalFinalInspection
                    || pg.ProcessName == finalInspectionDisplay
                    || pg.ProcessName == ProcessNames.AdditionalFinalInspection)))
            throw new BusinessException("该批次已存在「成检」生产模式，不能重复添加");

        // 获取下一个序号
        var maxSeq = await _context.ProcessGroups
            .Where(pg => pg.ProductionBatchId == batchId)
            .MaxAsync(pg => (int?)pg.SequenceNumber) ?? 0;

        var entity = new ProcessGroup
        {
            ProductionBatchId = batchId,
            SequenceNumber = maxSeq + 1,
            ProcessName = request.ProcessName,
            ManufacturingSpec = request.ManufacturingSpec,
            OuterDiameterTolerance = request.OuterDiameterTolerance,
            WallThicknessTolerance = request.WallThicknessTolerance,
            ManufacturingLength = request.ManufacturingLength,
            CuttingTreatment = request.CuttingTreatment,
            InnerDieSpec = request.InnerDieSpec,
            HeatTreatmentTemp = request.HeatTreatmentTemp,
            HeatTreatmentSoak = request.HeatTreatmentSoak,
            Remark = request.Remark,
            ColdRolling = request.ColdRolling,
            OilPipeCut = request.OilPipeCut,
            Degrease = request.Degrease,
            EmulsionWash = request.EmulsionWash,
            UltrasonicWash = request.UltrasonicWash,
            ClothPolish = request.ClothPolish,
            BrightAnnealing = request.BrightAnnealing,
            Solution = request.Solution,
            Straighten = request.Straighten,
            CutToLength = request.CutToLength,
            ThicknessMeasure = request.ThicknessMeasure,
            Pickle = request.Pickle,
            OuterPolish = request.OuterPolish,
            InnerPolish = request.InnerPolish,
            InnerGrinding = request.InnerGrinding,
            OuterSpotGrinding = request.OuterSpotGrinding,
            SandBlasting = request.SandBlasting,
            ShotBlasting = request.ShotBlasting,
            Inspection = request.Inspection,
            WeldingHead = request.WeldingHead,
            Welding = request.Welding,
            Lubrication = request.Lubrication,
            Packing = request.Packing,
            Warehouse = request.Warehouse,
            Extra1 = request.Extra1,
            Extra2 = request.Extra2,
            // 6 个库内自定义工段（2026-09-27 提升为一等工段）
            ColdDraw = request.ColdDraw,
            EndCutting = request.EndCutting,
            InspectionSpare1 = request.InspectionSpare1,
            InspectionSpare2 = request.InspectionSpare2,
            Chamfering = request.Chamfering,
            OtherDeformation = request.OtherDeformation,
            PMIInspection = request.PMIInspection,
            Endoscopy = request.Endoscopy,
            HydrostaticPressure = request.HydrostaticPressure,
            UnderwaterPneumatic = request.UnderwaterPneumatic,
            EddyCurrent = request.EddyCurrent,
            Ultrasonic = request.Ultrasonic,
            PortColoring = request.PortColoring
        };

        ApplyFinalInspectionRowDefaults(entity, batch.LengthStatus, processNameMap);

        // 「包装入库」与「普通入库」互斥（2026-11-15，与 ValidateProcessGroupValues 同口径）
        if (entity.Packing.HasValue && entity.Warehouse.HasValue)
            throw new BusinessException($"生产模式第{entity.SequenceNumber}行：「包装入库」与「普通入库」只能二选一，不能同时填写");

        // 断切倍率单行校验（与 CreateAsync / SaveAllAsync 同口径）
        ValidateCuttingTreatment(entity.CuttingTreatment, entity.OilPipeCut, entity.CutToLength, $"生产模式第{entity.SequenceNumber}行：", entity.Remark);

        // 断切倍率累乘（空 = 1）必须等于制成倍数（追加后按全组重算）
        var existingRates = await _context.ProcessGroups
            .Where(pg => pg.ProductionBatchId == batchId)
            .Select(pg => pg.CuttingTreatment)
            .ToListAsync();
        var cuttingProduct = CalculateCuttingRateProduct(existingRates.Append(entity.CuttingTreatment));
        if (cuttingProduct != batch.ProductionRatio)
            throw new BusinessException($"断切倍率累乘（{cuttingProduct.ToString("G29")}）与制成倍数（{batch.ProductionRatio}）不一致，请核对各生产模式的断切倍率");

        _context.ProcessGroups.Add(entity);
        await _context.SaveChangesAsync();

        // 生产模式变更影响工段解析，刷新批次跟踪字段
        await _productionRecordService.BatchUpdateBatchTrackingAsync(new[] { batchId });

        // 有效生产模式数影响已完成批次有效产出折扣（产能工量），补刷用料计划总览读模型
        await TryRefreshListSummaryAsync(batch.SalesOrderNo);

        _logger.LogInformation("添加生产模式 {ProcessName} → 批次 {BatchId}", request.ProcessName, batchId);

        return ToGroupDto(entity);
    }

    /// <summary>是否为「成检」生产模式行（2026-10-18：成检判定的唯一依据，不再依赖 InspectionType 枚举）</summary>
    private static bool IsFinalInspectionGroupName(string? processName, IReadOnlyDictionary<string, string>? processNameMap = null)
        => IsSameProcessMode(processName, ProcessKeys.AdditionalFinalInspection, processNameMap);

    /// <summary>
    /// 生产模式名称是否等同于指定 Key（兼容英文 Key、配置显示名与静态中文三种写法）。
    /// 2026-12-29：批次生产模式统一存配置显示名（如「成检」「拉机」），前端下拉同步改显示名，
    /// 判定点不能再只比英文 Key，否则显示名数据全部失配。
    /// </summary>
    private static bool IsSameProcessMode(string? processName, string key, IReadOnlyDictionary<string, string>? processNameMap)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        var trimmed = processName.Trim();
        if (string.Equals(trimmed, key, StringComparison.OrdinalIgnoreCase)) return true;
        if (processNameMap != null && processNameMap.TryGetValue(key, out var display)
            && !string.IsNullOrWhiteSpace(display)
            && string.Equals(trimmed, display.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;
        var staticChinese = ProcessKeys.KeyToChinese.TryGetValue(key, out var cn) ? cn : null;
        return !string.IsNullOrWhiteSpace(staticChinese)
            && string.Equals(trimmed, staticChinese, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>「成检」生产模式行同批次唯一性校验（2026-10-18）</summary>
    private static void EnsureSingleFinalInspectionGroup(IReadOnlyCollection<CreateProcessGroupRequest> groups, IReadOnlyDictionary<string, string>? processNameMap = null)
    {
        if (groups.Count(g => IsFinalInspectionGroupName(g.ProcessName, processNameMap)) > 1)
            throw new BusinessException("同一批次仅允许一条「成检」生产模式");
    }

    /// <summary>
    /// 「成检」生产模式行按批次长度状态自动填工段（2026-10-17）：
    /// 定尺 = 表检1/内窥2/水压3/包装入库4；非定尺 = 表检1/内窥2/包装入库3。
    /// 仅在检验相关工段全空时填充，用户手工配置过则不覆盖。
    /// ⚠️ 2026-11-15：「包装入库」与「普通入库」互斥，默认不再填「普通入库」。
    /// </summary>
    private static void ApplyFinalInspectionRowDefaults(ProcessGroup pg, string? lengthStatus, IReadOnlyDictionary<string, string>? processNameMap = null)
    {
        if (!IsFinalInspectionGroupName(pg.ProcessName, processNameMap))
            return;
        if (pg.Inspection.HasValue || pg.Endoscopy.HasValue || pg.HydrostaticPressure.HasValue
            || pg.Packing.HasValue || pg.Warehouse.HasValue)
            return;

        var keys = FinalInspectionSectionDefaults.GetSectionKeys(lengthStatus);
        for (var i = 0; i < keys.Count; i++)
            pg.SetSectionNumber(keys[i], i + 1);
    }

    // ========== 查询 ==========

    public async Task<List<AvailableBatchDto>> GetAvailableBatchesAsync()
    {
        // 按 OutboundRecordId 粒度排除（新数据，有 OutboundRecordId 的记录）
        var linkedOutboundRecordIds = await _context.ProductionBatchInventories
            .Where(pbi => pbi.OutboundRecordId != null)
            .Select(pbi => pbi.OutboundRecordId!.Value)
            .Distinct()
            .ToListAsync();

        // 按 InventoryBatchId 粒度排除（旧数据，OutboundRecordId 为 null；拆分行无库存批次，天然不参与）
        var linkedInventoryBatchIds = await _context.ProductionBatchInventories
            .Where(pbi => pbi.OutboundRecordId == null && pbi.InventoryBatchId != null)
            .Select(pbi => pbi.InventoryBatchId!.Value)
            .Distinct()
            .ToListAsync();

        var available = (await _context.OutboundRecords
            .Where(o => o.OutboundType == OutboundType.ProductionPick)
            .Join(_context.InventoryBatches,
                o => o.InventoryBatchId,
                ib => ib.Id,
                (o, ib) => new { o, ib })
            .Where(x => !linkedOutboundRecordIds.Contains(x.o.Id)
                     && !linkedInventoryBatchIds.Contains(x.ib.Id))
            .Join(_context.Warehouses,
                x => x.ib.WarehouseId,
                w => w.Id,
                (x, w) => new { x.o, x.ib, w })
            .OrderBy(x => x.ib.InventoryBatchNo)
            .Select(x => new
            {
                x.ib.Id,
                OutboundRecordId = x.o.Id,
                x.ib.InventoryBatchNo,
                x.ib.WarehouseId,
                WarehouseName = x.w.Name,
                x.ib.MaterialForm,
                x.ib.QualityStatus,
                x.ib.InboundSource,
                x.ib.SourceName,
                x.ib.InboundDate,
                x.ib.HeatNo,
                x.o.OutboundQuantity,
                x.o.OutboundWeight,
                x.o.OutboundDate,
                OutboundRemark = x.o.Remark,
                WorkOrderNo = x.o.WorkOrderNo ?? x.ib.WorkOrderNo,
                x.ib.PlantGrade,
                x.ib.Specification,
                x.ib.LengthStatus,
                x.ib.UnitWeight
            })
            .ToListAsync())
            .Select(x => new AvailableBatchDto
            {
                Id = x.Id,
                OutboundRecordId = x.OutboundRecordId,
                InventoryBatchNo = x.InventoryBatchNo,
                WarehouseId = x.WarehouseId,
                WarehouseName = x.WarehouseName,
                // 2026-11-16 阶段 6：库存批物料形态直接取自三维
                MaterialType = x.MaterialForm,
                InboundSource = string.IsNullOrEmpty(x.InboundSource) ? null : x.InboundSource,
                SourceName = x.SourceName,
                InboundDate = x.InboundDate,
                HeatNo = x.HeatNo,
                OutboundQuantity = x.OutboundQuantity,
                OutboundWeight = x.OutboundWeight,
                OutboundDate = x.OutboundDate,
                OutboundRemark = x.OutboundRemark,
                WorkOrderNo = x.WorkOrderNo,
                PlantGrade = x.PlantGrade,
                Specification = x.Specification,
                LengthStatus = EnumHelper.TryParse<MES.Core.Enums.LengthStatus>(x.LengthStatus),
                UnitWeight = x.UnitWeight
            })
            .ToList();

        return available;
    }

    // ========== 编号生成 ==========

    public async Task<string> GetNextBatchNoAsync()
    {
        return await GenerateBatchNoAsync();
    }

    // ========== 获取上批次生产模式 ==========

    public async Task<List<CreateProcessGroupRequest>> GetLastBatchProcessGroupsAsync()
    {
        var lastBatch = await _context.ProductionBatches
            .AsNoTracking()
            .OrderByDescending(b => b.CreatedTime)
            .FirstOrDefaultAsync();

        if (lastBatch == null)
            return new List<CreateProcessGroupRequest>();

        var groups = await _context.ProcessGroups
            .AsNoTracking()
            .Where(pg => pg.ProductionBatchId == lastBatch.Id)
            .OrderBy(pg => pg.SequenceNumber)
            .Select(pg => new CreateProcessGroupRequest
            {
                ProcessName = pg.ProcessName,
                ManufacturingSpec = pg.ManufacturingSpec,
                OuterDiameterTolerance = pg.OuterDiameterTolerance,
                WallThicknessTolerance = pg.WallThicknessTolerance,
                ManufacturingLength = pg.ManufacturingLength,
                CuttingTreatment = pg.CuttingTreatment,
                InnerDieSpec = pg.InnerDieSpec,
                HeatTreatmentTemp = pg.HeatTreatmentTemp,
                HeatTreatmentSoak = pg.HeatTreatmentSoak,
                Remark = pg.Remark,
                ColdRolling = pg.ColdRolling,
                OilPipeCut = pg.OilPipeCut,
                Degrease = pg.Degrease,
                EmulsionWash = pg.EmulsionWash,
                UltrasonicWash = pg.UltrasonicWash,
                ClothPolish = pg.ClothPolish,
                BrightAnnealing = pg.BrightAnnealing,
                Solution = pg.Solution,
                Straighten = pg.Straighten,
                CutToLength = pg.CutToLength,
                ThicknessMeasure = pg.ThicknessMeasure,
                Pickle = pg.Pickle,
                OuterPolish = pg.OuterPolish,
                InnerPolish = pg.InnerPolish,
                InnerGrinding = pg.InnerGrinding,
                OuterSpotGrinding = pg.OuterSpotGrinding,
                SandBlasting = pg.SandBlasting,
                ShotBlasting = pg.ShotBlasting,
                Inspection = pg.Inspection,
                WeldingHead = pg.WeldingHead,
                Welding = pg.Welding,
                Lubrication = pg.Lubrication,
                Packing = pg.Packing,
                Warehouse = pg.Warehouse,
                Extra1 = pg.Extra1,
                Extra2 = pg.Extra2,
                // 6 个库内自定义工段（2026-09-27 提升为一等工段）
                ColdDraw = pg.ColdDraw,
                EndCutting = pg.EndCutting,
                InspectionSpare1 = pg.InspectionSpare1,
                InspectionSpare2 = pg.InspectionSpare2,
                Chamfering = pg.Chamfering,
                OtherDeformation = pg.OtherDeformation,
                PMIInspection = pg.PMIInspection,
                Endoscopy = pg.Endoscopy,
                HydrostaticPressure = pg.HydrostaticPressure,
                UnderwaterPneumatic = pg.UnderwaterPneumatic,
                EddyCurrent = pg.EddyCurrent,
                Ultrasonic = pg.Ultrasonic,
                PortColoring = pg.PortColoring
            })
            .ToListAsync();

        return groups;
    }

    // ========== 按生产批号获取生产模式 ==========

    public async Task<List<CreateProcessGroupRequest>> GetProcessGroupsByBatchNoAsync(string batchNo)
    {
        var batch = await _context.ProductionBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.ProductionBatchNo == batchNo);

        if (batch == null)
            return new List<CreateProcessGroupRequest>();

        var groups = await _context.ProcessGroups
            .AsNoTracking()
            .Where(pg => pg.ProductionBatchId == batch.Id)
            .OrderBy(pg => pg.SequenceNumber)
            .Select(pg => new CreateProcessGroupRequest
            {
                ProcessName = pg.ProcessName,
                ManufacturingSpec = pg.ManufacturingSpec,
                OuterDiameterTolerance = pg.OuterDiameterTolerance,
                WallThicknessTolerance = pg.WallThicknessTolerance,
                ManufacturingLength = pg.ManufacturingLength,
                CuttingTreatment = pg.CuttingTreatment,
                InnerDieSpec = pg.InnerDieSpec,
                HeatTreatmentTemp = pg.HeatTreatmentTemp,
                HeatTreatmentSoak = pg.HeatTreatmentSoak,
                Remark = pg.Remark,
                ColdRolling = pg.ColdRolling,
                OilPipeCut = pg.OilPipeCut,
                Degrease = pg.Degrease,
                EmulsionWash = pg.EmulsionWash,
                UltrasonicWash = pg.UltrasonicWash,
                ClothPolish = pg.ClothPolish,
                BrightAnnealing = pg.BrightAnnealing,
                Solution = pg.Solution,
                Straighten = pg.Straighten,
                CutToLength = pg.CutToLength,
                ThicknessMeasure = pg.ThicknessMeasure,
                Pickle = pg.Pickle,
                OuterPolish = pg.OuterPolish,
                InnerPolish = pg.InnerPolish,
                InnerGrinding = pg.InnerGrinding,
                OuterSpotGrinding = pg.OuterSpotGrinding,
                SandBlasting = pg.SandBlasting,
                ShotBlasting = pg.ShotBlasting,
                Inspection = pg.Inspection,
                WeldingHead = pg.WeldingHead,
                Welding = pg.Welding,
                Lubrication = pg.Lubrication,
                Packing = pg.Packing,
                Warehouse = pg.Warehouse,
                Extra1 = pg.Extra1,
                Extra2 = pg.Extra2,
                // 6 个库内自定义工段（2026-09-27 提升为一等工段）
                ColdDraw = pg.ColdDraw,
                EndCutting = pg.EndCutting,
                InspectionSpare1 = pg.InspectionSpare1,
                InspectionSpare2 = pg.InspectionSpare2,
                Chamfering = pg.Chamfering,
                OtherDeformation = pg.OtherDeformation,
                PMIInspection = pg.PMIInspection,
                Endoscopy = pg.Endoscopy,
                HydrostaticPressure = pg.HydrostaticPressure,
                UnderwaterPneumatic = pg.UnderwaterPneumatic,
                EddyCurrent = pg.EddyCurrent,
                Ultrasonic = pg.Ultrasonic,
                PortColoring = pg.PortColoring
            })
            .ToListAsync();

        return groups;
    }

    // ========== 打印 ==========

    public async Task<byte[]> PrintBatchAsync(int id)
    {
        var entity = await _context.ProductionBatches
            .AsNoTracking()
            .Include(b => b.ProcessGroups.OrderBy(pg => pg.SequenceNumber))
            .FirstOrDefaultAsync(b => b.Id == id);

        if (entity == null)
            throw new BusinessException($"生产批次不存在 (Id={id})");

        var groups = entity.ProcessGroups.Select(ToGroupDto).ToList();
        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();

        var columns = new List<PrintColumnDef>
        {
            new() { Key = "ProductionBatchNo", Label = "生产批号" },
            new() { Key = "TagNo", Label = "挂牌号" },
            new() { Key = "OpeningDate", Label = "开卡日期" },
            new() { Key = "CreatedTime", Label = "创建时间" },
            new() { Key = "WorkOrderNo", Label = "工单号" },
            new() { Key = "SalesOrderNo", Label = "订单号" },
            new() { Key = "ProductionType", Label = "生产类型" },
            new() { Key = "Status", Label = "状态" },
            new() { Key = "CurrentExecDate", Label = "截止执行日" },
            new() { Key = "CurrentGroupName", Label = "当前生产模式" },
            new() { Key = "CurrentSectionName", Label = "当前工段" },
            new() { Key = "CurrentEquipmentName", Label = "当前设备" },
            new() { Key = "CurrentOutsource", Label = "当前委外" },
            new() { Key = "CurrentSpec", Label = "当前规格" },
            new() { Key = "NextSectionName", Label = "下一工段" },
            new() { Key = "CorrespondingSpec", Label = "对应规格" },
            new() { Key = "NextProcess", Label = "下一生产模式" }
        };

        var items = new List<Dictionary<string, object>>
        {
            new()
            {
                ["ProductionBatchNo"] = entity.ProductionBatchNo,
                ["TagNo"] = entity.TagNo ?? "",
                ["OpeningDate"] = entity.OpeningDate?.ToString("yyyy-MM-dd") ?? "",
                ["CreatedTime"] = entity.CreatedTime,
                ["WorkOrderNo"] = entity.WorkOrderNo,
                ["SalesOrderNo"] = entity.SalesOrderNo,
                ["ProductionType"] =!string.IsNullOrEmpty(entity.ProductionType) && Enum.TryParse<ProductionType>(entity.ProductionType, out var pt) ? EnumHelper.GetDisplayName(pt) : (entity.ProductionType ?? ""),
                ["Status"] = EnumHelper.GetDisplayName(entity.Status),
                ["CurrentExecDate"] = entity.CurrentExecDate?.ToString("yyyy-MM-dd") ?? "",
                ["CurrentGroupName"] = ProcessDisplayText(entity.CurrentGroupName, processNameMap),
                ["CurrentSectionName"] = SectionDisplayText(entity.CurrentSectionName, sectionNameMap),
                ["CurrentEquipmentName"] = entity.CurrentEquipmentName ?? "",
                ["CurrentOutsource"] = entity.CurrentOutsource ?? "",
                ["CurrentSpec"] = entity.CurrentSpec ?? "",
                ["NextSectionName"] = SectionDisplayText(entity.NextSectionName, sectionNameMap),
                ["CorrespondingSpec"] = entity.CorrespondingSpec ?? "",
                ["NextProcess"] = ProcessDisplayText(entity.NextProcess, processNameMap)
            }
        };

        return TablePrintHelper.GeneratePdf($"生产批次 - {entity.ProductionBatchNo}", items, columns);
    }

    /// <summary>工段 Key/中文 → 打印显示中文（配置表优先，SectionKeys 兜底）</summary>
    /// <summary>
    /// 附录值归一化用于比较：空串/空白一律视为 null，使「空 = 空」判为相等
    /// </summary>
    private static string? NormalizeAppendix(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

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

    /// <summary>
    /// 流转判定原因用生产模式显示名：ProcessGroup.ProcessName 先经 ProcessKeys.ToKey 归一后查配置映射
    /// （兼容存量中文/别名写法；配置表未命中回退规范中文，再回退原值，保证文案不出现空串）
    /// </summary>
    private static string FlowModeDisplayName(string? processName, IReadOnlyDictionary<string, string>? processNameMap)
    {
        var pgKey = ProcessKeys.ToKey(processName) ?? processName;
        if (!string.IsNullOrEmpty(pgKey) && processNameMap != null && processNameMap.TryGetValue(pgKey!, out var cn) && !string.IsNullOrEmpty(cn))
            return cn;
        return ProcessKeys.ToChinese(processName) ?? processName ?? "";
    }

    /// <summary>
    /// 关联工单状态映射源：一次加载全量 WorkOrderNo→ScheduleStage（同一工单号摘要仅一条）
    /// </summary>
    private async Task<Dictionary<string, int>> LoadScheduleStageMapAsync()
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in await _context.WorkOrderExecutionSummaries.AsNoTracking().Select(e => new { e.WorkOrderNo, e.ScheduleStage }).ToListAsync())
            map[s.WorkOrderNo] = s.ScheduleStage;
        return map;
    }

    /// <summary>
    /// 流转判定映射（批次Id → (判定, 判定原因)）。判定规则：
    /// 规则1（日期归因一致性）：现最大执行序对应的位置日期（按「日」比较，忽略时刻）≠ 全量max日期 → 疑问；
    /// 规则2（生产模式不跳档，2026-12-27 取代原工段级 N-1/N-2 缺档）：存在严格更靠前的生产模式未执行、
    /// 其后有生产模式已执行 → 疑问（「已执行」= 该模式有生产记录 / 检验记录(ProcessGroupId 非空) / 被委外区间覆盖 /
    /// 成品包装记录(该模式含「包装入库」工段且命中最晚包装日)；并列序号不互相前置）；未产 → 正常；
    /// 规则3（变形类无主工段）：变形类生产模式（冷轧类→冷轧 / 冷拔类→冷拔 / 其它变形类→其它变形，取生产模式配置）
    /// 有执行记录但主工段既无生产记录也无委外覆盖 → 疑问。
    /// 附加特判：仓库入库为终点覆盖，位置日期=InboundDate；委外按「起始工段→截止工段」区间展开覆盖全部中间工位
    /// （多工段委外时加工实际贯穿区间），区间展开为空则回退截止单点；委外日期口径：已回收取回收日，未回收取发出日；
    /// 去油/酸洗行已并入生产记录：已出缸取完工日，未出缸取入缸（执行）日；
    /// 成品包装记录（2026-12-27）：批次生产模式含「包装入库」工段时，取最晚包装日按该工位全局序号参与规则1序号/日期比较
    /// （与进度跟踪 ComputeBatchTrackingCore 同源：主批号相等或附加批次「；」精确拆分命中）。
    /// 判定原因（Reason）：仅疑问时有值，多条以「；」拼接，供前端「疑问」Chip 悬停提示。
    /// </summary>
    private async Task<Dictionary<int, (string Judgment, string? Reason)>> BuildFlowJudgmentMapAsync(List<int> batchIds)
    {
        var map = new Dictionary<int, (string Judgment, string? Reason)>();
        if (batchIds.Count == 0) return map;

        var evidenceMap = await BuildFlowEvidenceMapAsync(batchIds);
        foreach (var e in evidenceMap.Values)
        {
            // 强制完成：人控短路，流转判定一律视为「正常」（与列表显示口径一致）
            if (e.IsForceCompleted)
            {
                map[e.BatchId] = (ProductionFlowKeys.Normal, null);
                continue;
            }
            var modes = e.Modes
                .Select(m => (m.SequenceNumber, m.Executed, m.MainSectionMissingWithOther, m.ModeName, m.RequiredSectionName))
                .ToList();
            map[e.BatchId] = ComputeFlowJudgment(e.SeqRecords, e.InboundDate, modes);
        }
        return map;
    }

    /// <summary>虚拟补账写入的备注标记（一次性维护入口；幂等：已有该工段记录即不再补）</summary>
    private const string VirtualBackfillRemark = "虚拟补账";

    /// <summary>虚拟补账写入的操作人（系统自动补录）</summary>
    private const string VirtualBackfillOperator = "系统";

    /// <summary>流转判定单批证据（内部）：承载流转判定与虚拟补账共享的取数结果</summary>
    private sealed class FlowBatchEvidence
    {
        public int BatchId { get; set; }
        public string ProductionBatchNo { get; set; } = null!;
        public string? TagNo { get; set; }
        public string PlantGrade { get; set; } = null!;
        public OrderMatch ManufacturingItem { get; set; }
        public string Specification { get; set; } = null!;
        public DateTime? OpeningDate { get; set; }
        public int? InputQuantity { get; set; }
        public decimal? InputWeight { get; set; }
        public int? CurrentValidQty { get; set; }
        public int? CurrentValidWeight { get; set; }
        public bool IsForceCompleted { get; set; }
        public List<ProcessGroup> ProcessGroups { get; set; } = new();
        public Dictionary<(int ProcessGroupId, string SectionKey), int> GlobalSeqMap { get; set; } = new();
        public List<(int Seq, DateTime Date)> SeqRecords { get; set; } = new();
        public DateTime? InboundDate { get; set; }
        public List<FlowModeEvidence> Modes { get; set; } = new();
        /// <summary>该批已有证据的 (生产模式Id, 工段 Key)：生产记录 / 检验记录 / 委外覆盖 / 成品包装（补账去重用）</summary>
        public HashSet<(int ProcessGroupId, string SectionKey)> RecordSections { get; set; } = new();
    }

    /// <summary>流转判定单模式证据（内部）</summary>
    private sealed class FlowModeEvidence
    {
        public int ProcessGroupId { get; set; }
        public int SequenceNumber { get; set; }
        public bool Executed { get; set; }
        public bool MainSectionMissingWithOther { get; set; }
        public string? ModeName { get; set; }
        /// <summary>变形类主工段 Key（冷轧类→冷轧 / 冷拔类→冷拔 / 其它变形类→其它变形）；非变形类为 null</summary>
        public string? RequiredSectionKey { get; set; }
        /// <summary>变形类主工段显示名</summary>
        public string? RequiredSectionName { get; set; }
        /// <summary>该模式内已落证据的工段：(工段 Key, 全局工位号, 日期)</summary>
        public List<(string SectionKey, int GlobalSeq, DateTime Date)> Evidence { get; set; } = new();
    }

    /// <summary>工段名归一为稳定 Key（SectionKeys 优先，检验项老枚举名兜底）</summary>
    private static string NormalizeFlowSectionKey(string? sectionName)
        => SectionKeys.ToKey(sectionName) ?? InspectionItemDefs.ToSectionKey(sectionName) ?? (sectionName ?? string.Empty);

    /// <summary>
    /// 流转判定/虚拟补账共享证据加载（分片 1000）：生产记录（含去油/酸洗行）+ 工段委外（区间展开）+
    /// 全部检验记录 + 仓库入库（含多批号合并入库）+ 成品包装记录，按批次聚合为 <see cref="FlowBatchEvidence"/>。
    /// </summary>
    private async Task<Dictionary<int, FlowBatchEvidence>> BuildFlowEvidenceMapAsync(List<int> batchIds)
    {
        var map = new Dictionary<int, FlowBatchEvidence>();
        if (batchIds.Count == 0) return map;

        // 生产模式配置：前置/主工段映射（冷轧类→冷轧 / 冷拔类→冷拔 / 其它变形类→其它变形），
        // 供规则3判定「变形类模式有执行但主工段缺失」与规则2补主工段（与生产记录前置校验、成检顺序校验同源；服务内已缓存）
        var sectionPrereqMap = await _processDefService.GetSectionPrerequisiteMapAsync();
        // 判定原因文案用显示名（配置表为权威）
        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();

        foreach (var chunk in batchIds.Chunk(1000))
        {
            var ids = chunk.ToList();

            // 批次元数据：批号 + 挂牌号 + 工厂牌号 + 制造物品 + 规格 + 开卡日期 + 投料/有效量 + 强制完成
            var batchMeta = await _context.ProductionBatches.AsNoTracking()
                .Where(b => ids.Contains(b.Id))
                .Select(b => new
                {
                    b.Id,
                    b.ProductionBatchNo,
                    b.TagNo,
                    b.PlantGrade,
                    b.ManufacturingItem,
                    b.Specification,
                    b.OpeningDate,
                    b.InputQuantity,
                    b.InputWeight,
                    b.CurrentValidQty,
                    b.CurrentValidWeight,
                    b.IsForceCompleted
                })
                .ToListAsync();

            // 0. 生产模式（用于把组内序号换算为跨模式可比的「全局工位号」）
            var processGroups = await _context.ProcessGroups.AsNoTracking()
                .Where(pg => ids.Contains(pg.ProductionBatchId))
                .ToListAsync();
            var pgsByBatch = processGroups
                .GroupBy(pg => pg.ProductionBatchId)
                .ToDictionary(g => g.Key, g => g.ToList());

            // 1. 生产记录（含去油/酸洗行）：序号 + 执行日 + 完工（出缸）日
            var prods = await _context.ProductionRecords.AsNoTracking()
                .Where(r => ids.Contains(r.ProductionBatchId))
                .Select(r => new { r.ProductionBatchId, r.ProcessGroupId, r.SectionName, r.SequenceNumber, r.ExecDate, r.CompletedDate })
                .ToListAsync();

            // 2. 工段委外：序号 + 发出日 + 回收数 + 最大回收日
            var outsources = await _context.SectionOutsources.AsNoTracking()
                .Where(o => ids.Contains(o.ProductionBatchId))
                .Select(o => new
                {
                    o.ProductionBatchId,
                    o.ProcessGroupId,
                    o.SectionName,
                    o.SequenceNumber,
                    // 多工段：流转判定取截止加工位置（回收/完工发生在截止工段）
                    o.EndProcessGroupId,
                    o.EndSectionName,
                    o.EndSequenceNumber,
                    o.SendOutDate,
                    RecoveryCount = o.OutsourceRecoveries.Count,
                    MaxRecoveryDate = o.OutsourceRecoveries.Select(r => (DateTime?)r.RecoveryDate).Max()
                })
                .ToListAsync();

            // 3. （去油/酸洗已并入生产记录，见上）

            // 4. 全部检验记录（过程 + 成品）：序号 + 检验日 —— 与批次进度三源合一同一口径
            var inspections = await _context.QualityInspectionRecords.AsNoTracking()
                .Where(pi => ids.Contains(pi.ProductionBatchId))
                .Select(pi => new { pi.ProductionBatchId, pi.ProcessGroupId, pi.SectionName, pi.SequenceNumber, pi.InspectionDate })
                .ToListAsync();

            // 5. 仓库入库：按生产批号匹配，物料类别内存动态判定（有效投料&gt;0 需物料类别一致，排除次品入库）
            var batchNos = batchMeta.Select(b => b.ProductionBatchNo).Where(n => n != null).Distinct().ToList();
            var inboundRows = await _context.InventoryBatches.AsNoTracking()
                .Where(ib => ib.ProductionBatchNo != null && batchNos.Contains(ib.ProductionBatchNo))
                .Select(ib => new { ib.ProductionBatchNo, ib.MaterialForm, ib.QualityStatus, ib.InboundDate })
                .ToListAsync();

            // 附加生产批号命中（多批号合并入库：主批号外的批号存在 AdditionalBatchEntries，仅成品库使用）
            // 2026-11-19：生效仓库由 FG 放宽为 FG + FG_STOCK（与入库写入侧守卫同步）
            var batchNoSet = batchNos.Where(n => n != null).Select(n => n!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (batchNoSet.Count > 0)
            {
                var additionalRows = await _context.InventoryBatches.AsNoTracking()
                    .Where(ib => ib.AdditionalBatchEntries != null
                                 && (ib.Warehouse.Code == WarehouseCodes.FinishedGoods
                                     || ib.Warehouse.Code == WarehouseCodes.FinishedStock))
                    .Select(ib => new { ib.AdditionalBatchEntries, ib.MaterialForm, ib.QualityStatus, ib.InboundDate })
                    .ToListAsync();

                foreach (var row in additionalRows)
                {
                    foreach (var entry in BatchEntryHelper.Parse(row.AdditionalBatchEntries))
                    {
                        if (batchNoSet.Contains(entry.ProductionBatchNo))
                            inboundRows.Add(new
                            {
                                ProductionBatchNo = (string?)entry.ProductionBatchNo,
                                row.MaterialForm,
                                row.QualityStatus,
                                row.InboundDate
                            });
                    }
                }
            }

            var inboundByNo = inboundRows
                .GroupBy(ib => ib.ProductionBatchNo!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            // 6. 成品包装：「包装入库」工位的数据源（与进度跟踪 ComputeBatchTrackingCore 同源、同口径）：
            //    命中原主批号相等，或附加批次（「；」/「;」分隔）含该生产批号；工位日期取最晚包装日
            var packagingDateByNo = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            if (batchNos.Count > 0)
            {
                var packagingRows = await _context.FinishedPackagingRecords.AsNoTracking()
                    .Where(r => (r.ProductionBatchNo != null && batchNos.Contains(r.ProductionBatchNo))
                                || r.AdditionalBatchNos != null)
                    .Select(r => new { r.ProductionBatchNo, r.AdditionalBatchNos, r.PackagingDate })
                    .ToListAsync();

                foreach (var row in packagingRows)
                {
                    var matchedNos = new List<string>();
                    if (!string.IsNullOrWhiteSpace(row.ProductionBatchNo) && batchNoSet.Contains(row.ProductionBatchNo))
                        matchedNos.Add(row.ProductionBatchNo);
                    if (!string.IsNullOrWhiteSpace(row.AdditionalBatchNos))
                    {
                        foreach (var extra in row.AdditionalBatchNos.Split(new[] { '；', ';' },
                            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            if (batchNoSet.Contains(extra))
                                matchedNos.Add(extra);
                        }
                    }
                    foreach (var no in matchedNos)
                    {
                        if (!packagingDateByNo.TryGetValue(no, out var prev) || row.PackagingDate > prev)
                            packagingDateByNo[no] = row.PackagingDate;
                    }
                }
            }

            var prodsByBatch = prods.GroupBy(r => r.ProductionBatchId).ToDictionary(g => g.Key, g => g.ToList());
            var outByBatch = outsources.GroupBy(o => o.ProductionBatchId).ToDictionary(g => g.Key, g => g.ToList());
            var inspByBatch = inspections.GroupBy(i => i.ProductionBatchId).ToDictionary(g => g.Key, g => g.ToList());

            foreach (var meta in batchMeta)
            {
                var pgs = pgsByBatch.GetValueOrDefault(meta.Id) ?? new List<ProcessGroup>();
                var evidence = new FlowBatchEvidence
                {
                    BatchId = meta.Id,
                    ProductionBatchNo = meta.ProductionBatchNo ?? string.Empty,
                    TagNo = meta.TagNo,
                    PlantGrade = meta.PlantGrade,
                    ManufacturingItem = meta.ManufacturingItem,
                    Specification = meta.Specification,
                    OpeningDate = meta.OpeningDate,
                    InputQuantity = meta.InputQuantity,
                    InputWeight = meta.InputWeight,
                    CurrentValidQty = meta.CurrentValidQty,
                    CurrentValidWeight = meta.CurrentValidWeight,
                    IsForceCompleted = meta.IsForceCompleted,
                    ProcessGroups = pgs
                };

                // 强制完成：人控短路（流转判定视为「正常」、虚拟补账跳过）
                if (meta.IsForceCompleted)
                {
                    map[meta.Id] = evidence;
                    continue;
                }

                // 生产模式内部工段序号各自从 1 开始 → 统一换算为全局工位号后再比较
                var globalSeqMap = pgs.BuildGlobalSectionSequenceMap();
                evidence.GlobalSeqMap = globalSeqMap;
                var batchProds = prodsByBatch.GetValueOrDefault(meta.Id) ?? new();
                var batchOuts = outByBatch.GetValueOrDefault(meta.Id) ?? new();
                var batchInsps = inspByBatch.GetValueOrDefault(meta.Id) ?? new();
                var evidenceByPg = new Dictionary<int, List<(string SectionKey, int GlobalSeq, DateTime Date)>>();

                // 记录（生产记录/检验记录/委外覆盖/成品包装）落入证据：登记已有工段（补账去重）+ 同模式工段日期（规则3 取日期）
                void AddEvidence(int pgId, string? sectionName, DateTime date)
                {
                    if (pgId <= 0 || string.IsNullOrWhiteSpace(sectionName)) return;
                    var key = NormalizeFlowSectionKey(sectionName);
                    if (string.IsNullOrEmpty(key)) return;
                    evidence.RecordSections.Add((pgId, key));
                    if (globalSeqMap.GetGlobalSectionSequence(pgId, sectionName) is not { } seq) return;
                    if (!evidenceByPg.TryGetValue(pgId, out var list))
                        evidenceByPg[pgId] = list = new List<(string, int, DateTime)>();
                    list.Add((key, seq, date));
                }

                // 成品包装：「包装入库」工位（与进度跟踪 ComputeBatchTrackingCore 同源、同口径）——
                // 批次生产模式含该工段且在包装记录中命中（主批号相等或附加批次含该批号）才计入，日期取最晚包装日
                DateTime? packagingDate = null;
                (int ProcessGroupId, int Sequence)? packingSection = null;
                if (meta.ProductionBatchNo != null && packagingDateByNo.TryGetValue(meta.ProductionBatchNo, out var packDate))
                {
                    packagingDate = packDate;
                    foreach (var pg in pgs.OrderBy(p => p.SequenceNumber).ThenBy(p => p.Id))
                    {
                        if (globalSeqMap.TryGetValue((pg.Id, SectionKeys.Packing), out var packSeq))
                        {
                            packingSection = (pg.Id, packSeq);
                            break;
                        }
                    }
                }

                var seqRecords = new List<(int Seq, DateTime Date)>();
                var executedPgIds = new HashSet<int>();
                var coveredSections = new HashSet<(int ProcessGroupId, string SectionKey)>();
                // CompletedDate 仅去油/酸洗行有值（出缸日）；为空表示仍在浸泡中，回退入缸（执行）日
                foreach (var r in batchProds)
                {
                    var recordDate = r.CompletedDate ?? r.ExecDate;
                    seqRecords.Add((globalSeqMap.GetGlobalSectionSequence(r.ProcessGroupId, r.SectionName) ?? r.SequenceNumber,
                        recordDate));
                    executedPgIds.Add(r.ProcessGroupId);
                    AddEvidence(r.ProcessGroupId, r.SectionName, recordDate);
                }
                foreach (var o in batchOuts)
                {
                    // 委外区间 [起始工段, 截止工段]：加工贯穿区间内全部工位 → 逐工位落记录并覆盖模式/工段
                    var outsourceDate = o.RecoveryCount > 0 && o.MaxRecoveryDate is { } rd ? rd : o.SendOutDate;
                    var endPgId = o.EndProcessGroupId > 0 ? o.EndProcessGroupId : o.ProcessGroupId;
                    var endSection = string.IsNullOrEmpty(o.EndSectionName) ? o.SectionName : o.EndSectionName;
                    var covered = ProcessModeExecutionHelper.ExpandCoveredSections(
                        globalSeqMap, o.ProcessGroupId, o.SectionName, o.EndProcessGroupId, o.EndSectionName);
                    foreach (var (pgId, sectionKey) in covered)
                    {
                        executedPgIds.Add(pgId);
                        coveredSections.Add((pgId, sectionKey));
                        if (globalSeqMap.GetGlobalSectionSequence(pgId, sectionKey) is { } seq)
                            seqRecords.Add((seq, outsourceDate));
                        AddEvidence(pgId, sectionKey, outsourceDate);
                    }
                    // 兜底：截止工位不在批次映射内（全局序号缺失）时用委外记录自带的截止序号
                    if (covered.Count == 0 || globalSeqMap.GetGlobalSectionSequence(endPgId, endSection) == null)
                    {
                        seqRecords.Add((o.EndSequenceNumber, outsourceDate));
                        if (covered.Count == 0) AddEvidence(endPgId, endSection, outsourceDate);
                    }
                }
                foreach (var i in batchInsps)
                {
                    seqRecords.Add((globalSeqMap.GetGlobalSectionSequence(i.ProcessGroupId ?? 0, i.SectionName) ?? i.SequenceNumber, i.InspectionDate));
                    if (i.ProcessGroupId is { } inspPgId)
                    {
                        executedPgIds.Add(inspPgId);
                        AddEvidence(inspPgId, i.SectionName, i.InspectionDate);
                    }
                }
                // 成品包装：计入全局序号/日期（规则1）与该模式执行集（规则2/3）+ 已有工段（补账去重）
                if (packingSection.HasValue && packagingDate.HasValue)
                {
                    executedPgIds.Add(packingSection.Value.ProcessGroupId);
                    seqRecords.Add((packingSection.Value.Sequence, packagingDate.Value));
                    AddEvidence(packingSection.Value.ProcessGroupId, SectionKeys.Packing, packagingDate.Value);
                }

                // 生产模式级状态：已执行（任一生产/检验记录或委外覆盖）+ 变形类主工段缺失
                // （该模式有执行记录，但主工段既无生产记录也无委外覆盖；主工段映射来自生产模式配置）
                var modes = new List<FlowModeEvidence>(pgs.Count);
                foreach (var pg in pgs.OrderBy(p => p.SequenceNumber).ThenBy(p => p.Id))
                {
                    var executed = executedPgIds.Contains(pg.Id);
                    var mainMissing = false;
                    string? requiredSectionKey = null;
                    string? requiredSectionDisplay = null;
                    var pgKey = ProcessKeys.ToKey(pg.ProcessName) ?? pg.ProcessName;
                    if (!string.IsNullOrEmpty(pgKey) && sectionPrereqMap.TryGetValue(pgKey!, out var prereqSection))
                    {
                        requiredSectionKey = prereqSection;
                        requiredSectionDisplay = SectionDisplayText(prereqSection, sectionNameMap);
                    }
                    if (executed && requiredSectionKey != null)
                    {
                        var hasMain = coveredSections.Contains((pg.Id, requiredSectionKey))
                            || batchProds.Any(r => r.ProcessGroupId == pg.Id
                                && string.Equals(SectionKeys.ToKey(r.SectionName) ?? r.SectionName, requiredSectionKey, StringComparison.OrdinalIgnoreCase));
                        mainMissing = !hasMain;
                    }
                    modes.Add(new FlowModeEvidence
                    {
                        ProcessGroupId = pg.Id,
                        SequenceNumber = pg.SequenceNumber,
                        Executed = executed,
                        MainSectionMissingWithOther = mainMissing,
                        ModeName = FlowModeDisplayName(pg.ProcessName, processNameMap),
                        RequiredSectionKey = requiredSectionKey,
                        RequiredSectionName = requiredSectionDisplay,
                        Evidence = evidenceByPg.GetValueOrDefault(pg.Id) ?? new()
                    });
                }

                // 入库特判：有效投料>0 时需「成品 + 合格」入库（2026-11-16 阶段 6：制造物品三档均为成品）
                DateTime? inboundDate = null;
                if (meta.ProductionBatchNo != null && inboundByNo.TryGetValue(meta.ProductionBatchNo, out var inbs))
                {
                    var matched = meta.CurrentValidWeight > 0
                        ? inbs.Where(i => i.MaterialForm == MaterialForm.Finished && i.QualityStatus == QualityStatus.Qualified).ToList()
                        : inbs;
                    if (matched.Count > 0)
                        inboundDate = matched.Max(i => i.InboundDate);
                }

                evidence.SeqRecords = seqRecords;
                evidence.InboundDate = inboundDate;
                evidence.Modes = modes;
                map[meta.Id] = evidence;
            }
        }
        return map;
    }

    /// <summary>
    /// 流转判定虚拟补账（一次性维护入口）：针对规则2「跳生产模式」与规则3「变形类无主工段」自动补插内部生产记录
    /// （Remark="虚拟补账"，不补工段委外；规则1 日期错位不处理，由人工调整）。幂等：候选由库内现有证据实时推导。
    /// </summary>
    public async Task<FlowJudgmentBackfillResult> VirtualBackfillFlowJudgmentAsync(bool dryRun = false)
    {
        var result = new FlowJudgmentBackfillResult { DryRun = dryRun };

        var sectionPrereqMap = await _processDefService.GetSectionPrerequisiteMapAsync();
        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();

        var batchIds = await _context.ProductionBatches.AsNoTracking()
            .Where(b => !b.IsForceCompleted)
            .Select(b => b.Id)
            .ToListAsync();

        var evidenceMap = await BuildFlowEvidenceMapAsync(batchIds);

        var records = new List<ProductionRecord>();
        var plannedKeys = new HashSet<(int BatchId, int ProcessGroupId, string SectionKey)>();

        string ModeDisplayOf(FlowBatchEvidence e, FlowModeEvidence mode)
        {
            if (!string.IsNullOrEmpty(mode.ModeName)) return mode.ModeName!;
            var pg = e.ProcessGroups.FirstOrDefault(p => p.Id == mode.ProcessGroupId);
            return pg != null ? FlowModeDisplayName(pg.ProcessName, processNameMap) : $"第{mode.SequenceNumber}道";
        }

        void AddCandidate(FlowBatchEvidence e, ProcessGroup pg, string sectionKey, int sectionSequence,
            DateTime execDate, string reasonType, string modeDisplay)
        {
            if (!plannedKeys.Add((e.BatchId, pg.Id, sectionKey))) return;

            var productStatus = ProductStatusHelper.Calculate(
                pg.ProcessName, pg.ManufacturingSpec, e.ManufacturingItem, e.ProcessGroups, e.Specification);
            var qty = e.CurrentValidQty ?? e.InputQuantity;
            var weight = (decimal?)e.CurrentValidWeight ?? e.InputWeight;

            records.Add(new ProductionRecord
            {
                ProductionBatchId = e.BatchId,
                ProcessGroupId = pg.Id,
                ProcessName = pg.ProcessName,
                ManufacturingSpec = pg.ManufacturingSpec,
                SectionName = sectionKey,
                SequenceNumber = sectionSequence,
                ExecDate = execDate.Date,
                Quantity = qty,
                Weight = weight,
                ProductStatus = productStatus,
                ProductionBatchNo = e.ProductionBatchNo,
                TagNo = e.TagNo,
                PlantGrade = e.PlantGrade,
                Remark = VirtualBackfillRemark,
                DataSource = DataSourceKeys.Manual,
                Operator = VirtualBackfillOperator
            });

            result.Items.Add(new FlowJudgmentBackfillItem
            {
                ProductionBatchId = e.BatchId,
                ProductionBatchNo = e.ProductionBatchNo,
                ProcessGroupId = pg.Id,
                ModeSequence = pg.SequenceNumber,
                ProcessName = modeDisplay,
                ReasonType = reasonType,
                SectionName = sectionKey,
                SectionNameDisplay = SectionDisplayText(sectionKey, sectionNameMap),
                SequenceNumber = sectionSequence,
                ExecDate = execDate.Date,
                Quantity = qty,
                Weight = weight
            });
        }

        foreach (var e in evidenceMap.Values
            .OrderBy(x => x.ProductionBatchNo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.BatchId))
        {
            if (e.IsForceCompleted) continue;

            // ---------- 规则2（缺生产模式）：严格更靠前且未执行的模式 → 补 1 条生产记录 ----------
            var maxExecutedSeq = e.Modes.Where(m => m.Executed).Select(m => (int?)m.SequenceNumber).DefaultIfEmpty(null).Max();
            if (maxExecutedSeq.HasValue)
            {
                foreach (var mode in e.Modes
                    .Where(m => m.SequenceNumber < maxExecutedSeq.Value && !m.Executed)
                    .OrderBy(m => m.SequenceNumber).ThenBy(m => m.ProcessGroupId))
                {
                    var modeDisplay = ModeDisplayOf(e, mode);
                    var pg = e.ProcessGroups.FirstOrDefault(p => p.Id == mode.ProcessGroupId);
                    if (pg == null)
                    {
                        result.Warnings.Add($"批次 {e.ProductionBatchNo} {modeDisplay}：生产模式行不存在，跳过补账");
                        continue;
                    }
                    var sections = pg.GetNonEmptySectionKeys();
                    if (sections.Count == 0)
                    {
                        result.Warnings.Add($"批次 {e.ProductionBatchNo} {modeDisplay}：生产模式未配置工段，跳过补账");
                        continue;
                    }

                    // 变形类模式（有主工段配置）直接补主工段；其余补该模式第 1 个工段
                    (string SectionKey, int SequenceNumber) chosen;
                    if (!string.IsNullOrEmpty(mode.RequiredSectionKey))
                    {
                        var mainIdx = sections.FindIndex(s => string.Equals(s.SectionKey, mode.RequiredSectionKey, StringComparison.OrdinalIgnoreCase));
                        if (mainIdx >= 0)
                        {
                            chosen = sections[mainIdx];
                        }
                        else
                        {
                            chosen = sections[0];
                            result.Warnings.Add($"批次 {e.ProductionBatchNo} {modeDisplay}：主工段「{SectionDisplayText(mode.RequiredSectionKey, sectionNameMap)}」未在该生产模式工段中配置，改补第1个工段");
                        }
                    }
                    else
                    {
                        chosen = sections[0];
                    }

                    if (e.RecordSections.Contains((pg.Id, chosen.SectionKey)))
                    {
                        result.Warnings.Add($"批次 {e.ProductionBatchNo} {modeDisplay}：工段「{SectionDisplayText(chosen.SectionKey, sectionNameMap)}」已有记录，跳过补账");
                        continue;
                    }
                    if (!e.OpeningDate.HasValue)
                    {
                        result.Warnings.Add($"批次 {e.ProductionBatchNo} {modeDisplay}：开卡日期为空，跳过补账");
                        continue;
                    }
                    AddCandidate(e, pg, chosen.SectionKey, chosen.SequenceNumber, e.OpeningDate.Value.Date, "缺生产模式", modeDisplay);
                }
            }

            // ---------- 规则3（变形类无主工段）：补主工段生产记录 ----------
            foreach (var mode in e.Modes
                .Where(m => m.MainSectionMissingWithOther)
                .OrderBy(m => m.SequenceNumber).ThenBy(m => m.ProcessGroupId))
            {
                var modeDisplay = ModeDisplayOf(e, mode);
                var pg = e.ProcessGroups.FirstOrDefault(p => p.Id == mode.ProcessGroupId);
                if (pg == null || string.IsNullOrEmpty(mode.RequiredSectionKey))
                {
                    result.Warnings.Add($"批次 {e.ProductionBatchNo} {modeDisplay}：主工段配置缺失，跳过补账");
                    continue;
                }
                var sections = pg.GetNonEmptySectionKeys();
                var mainIdx = sections.FindIndex(s => string.Equals(s.SectionKey, mode.RequiredSectionKey, StringComparison.OrdinalIgnoreCase));
                if (mainIdx < 0)
                {
                    result.Warnings.Add($"批次 {e.ProductionBatchNo} {modeDisplay}：主工段「{SectionDisplayText(mode.RequiredSectionKey, sectionNameMap)}」未在该生产模式工段中配置，跳过补账");
                    continue;
                }
                var mainSection = sections[mainIdx];
                if (e.RecordSections.Contains((pg.Id, mainSection.SectionKey)))
                {
                    result.Warnings.Add($"批次 {e.ProductionBatchNo} {modeDisplay}：主工段「{SectionDisplayText(mainSection.SectionKey, sectionNameMap)}」已有记录，跳过补账");
                    continue;
                }

                // 日期：同一生产模式内、主工段之后工段证据的最大日期（不跨到后续生产模式）
                DateTime? execDate = null;
                if (e.GlobalSeqMap.TryGetValue((pg.Id, mainSection.SectionKey), out var mainGlobalSeq))
                {
                    var downstream = mode.Evidence
                        .Where(x => x.GlobalSeq > mainGlobalSeq)
                        .Select(x => x.Date)
                        .ToList();
                    if (downstream.Count > 0)
                        execDate = downstream.Max();
                }
                // 同模式内无下游证据 → 回退同模式最大证据日期 → 再回退开卡日期
                if (!execDate.HasValue && mode.Evidence.Count > 0)
                    execDate = mode.Evidence.Max(x => x.Date);
                if (!execDate.HasValue)
                    execDate = e.OpeningDate;
                if (!execDate.HasValue)
                {
                    result.Warnings.Add($"批次 {e.ProductionBatchNo} {modeDisplay}：主工段补账无可用日期（同模式无下游证据且开卡日期为空），跳过补账");
                    continue;
                }

                AddCandidate(e, pg, mainSection.SectionKey, mainSection.SequenceNumber, execDate.Value.Date, "缺主工段", modeDisplay);
            }
        }

        if (dryRun || records.Count == 0)
        {
            if (dryRun)
                _logger.LogInformation("流转判定虚拟补账预演：候选 {Count} 条，告警 {Warn} 条", result.Items.Count, result.Warnings.Count);
            return result;
        }

        var affectedBatchIds = records.Select(r => r.ProductionBatchId).Distinct().ToList();
        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            _context.ProductionRecords.AddRange(records);
            await _context.SaveChangesAsync();
            // 刷新受影响批次的跟踪字段（当前工段/推进状态等），同事务内完成
            await _productionRecordService.BatchUpdateBatchTrackingAsync(affectedBatchIds);
            if (_context.ChangeTracker.HasChanges())
                await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            result.InsertedCount = records.Count;
            _logger.LogInformation("流转判定虚拟补账完成：新增 {Count} 条生产记录（涉及 {BatchCount} 个批次）", records.Count, affectedBatchIds.Count);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "流转判定虚拟补账失败，已回滚");
            throw;
        }

        // 事务提交后全量刷新工单执行读模型（+ 用料计划总览）：
        // RefreshAllAsync 内部经 IServiceScopeFactory 新建作用域/连接，必须排在提交之后（见 DataFixService 同款注释）
        try
        {
            await _workOrderExecutionService.RefreshAllAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "流转判定虚拟补账后刷新工单执行读模型失败");
            result.Warnings.Add("工单执行读模型刷新失败，请手动重新生成摘要");
        }
        if (_listSummaryService != null)
        {
            try
            {
                await _listSummaryService.RefreshAllAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "流转判定虚拟补账后刷新用料计划总览失败");
                result.Warnings.Add("用料计划总览刷新失败，请手动重新生成摘要");
            }
        }

        return result;
    }

    /// <summary>
    /// 单批次流转判定（纯内存计算，便于测试）：(正常/疑问, 判定原因)。入库特判：有入库则位置日期=InboundDate（终点覆盖）。
    /// 规则1（日期归因一致性）：位置日期（按日比较）≠ 全量 max 日期 → 疑问；
    /// 规则2（生产模式不跳档，取代原工段级 N-1/N-2 缺档）：存在严格更靠前的生产模式未执行、其后有生产模式已执行 → 疑问
    /// （「已执行」= 该模式有生产记录 / 检验记录(ProcessGroupId 非空) / 被委外区间覆盖 / 成品包装记录；并列序号不互相前置）；
    /// 规则3（变形类无主工段）：变形类生产模式有执行记录但主工段既无生产记录也无委外覆盖 → 疑问；
    /// 未产/无模式记录 → 正常。
    /// 原因 Reason：仅疑问时有值（多条以「；」拼接），正常时为 null。
    /// </summary>
    private static (string Judgment, string? Reason) ComputeFlowJudgment(
        IReadOnlyList<(int Seq, DateTime Date)> seqRecords,
        DateTime? inboundDate,
        IReadOnlyList<(int SequenceNumber, bool Executed, bool MainSectionMissingWithOther, string? ModeName, string? RequiredSectionName)>? modes = null)
    {
        bool hasWarehouse = inboundDate.HasValue;
        bool hasAny = seqRecords.Count > 0 || hasWarehouse;
        if (!hasAny) return (ProductionFlowKeys.Normal, null); // 未产

        // 6 表全量 max 日期（含入库）
        DateTime? globalMax = null;
        foreach (var r in seqRecords)
            if (globalMax == null || r.Date > globalMax) globalMax = r.Date;
        if (hasWarehouse && (globalMax == null || inboundDate!.Value > globalMax))
            globalMax = inboundDate;

        // 位置日期：有入库 → InboundDate；否则取最大执行序所在记录的最大日期
        DateTime? positionDate;
        if (hasWarehouse)
        {
            positionDate = inboundDate;
        }
        else
        {
            var maxSeq = seqRecords.Max(r => r.Seq);
            positionDate = seqRecords.Where(r => r.Seq == maxSeq).Max(r => r.Date);
        }

        var reasons = new List<string>();

        // 规则1：位置日期 ≠ 全量 max（按日比较，同一交易日的不同时刻视为一致）→ 疑问
        if (positionDate!.Value.Date != globalMax!.Value.Date)
            reasons.Add($"日期错位：进度位置日期 {positionDate.Value:yyyy-MM-dd} 早于最晚记录日期 {globalMax.Value:yyyy-MM-dd}");

        if (modes is { Count: > 0 })
        {
            // 规则2：生产模式不跳档 —— 存在严格更靠前的模式未执行，而其后已存在已执行模式 → 疑问
            // （只认严格更小序号为前序：并列号异常存量按同一道处理，不互相前置）
            var maxExecutedSeq = int.MinValue;
            foreach (var m in modes)
                if (m.Executed && m.SequenceNumber > maxExecutedSeq) maxExecutedSeq = m.SequenceNumber;
            if (maxExecutedSeq != int.MinValue)
            {
                var missingModes = modes
                    .Where(m => m.SequenceNumber < maxExecutedSeq && !m.Executed)
                    .OrderBy(m => m.SequenceNumber)
                    .Select(m => string.IsNullOrEmpty(m.ModeName)
                        ? $"第{m.SequenceNumber}道"
                        : $"第{m.SequenceNumber}道「{m.ModeName}」")
                    .ToList();
                if (missingModes.Count > 0)
                    reasons.Add($"跳生产模式：{string.Join("、", missingModes)}未执行");
            }

            // 规则3：变形类生产模式有执行记录但主工段缺失 → 疑问
            var missingMains = modes
                .Where(m => m.MainSectionMissingWithOther)
                .OrderBy(m => m.SequenceNumber)
                .Select(m =>
                {
                    var mode = string.IsNullOrEmpty(m.ModeName) ? $"第{m.SequenceNumber}道" : $"第{m.SequenceNumber}道「{m.ModeName}」";
                    return string.IsNullOrEmpty(m.RequiredSectionName)
                        ? $"{mode}缺主工段记录"
                        : $"{mode}缺「{m.RequiredSectionName}」记录";
                })
                .ToList();
            if (missingMains.Count > 0)
                reasons.Add($"变形类无主工段：{string.Join("、", missingMains)}");
        }

        return reasons.Count > 0
            ? (ProductionFlowKeys.Doubt, string.Join("；", reasons))
            : (ProductionFlowKeys.Normal, null);
    }

    public async Task<byte[]> PrintBatchSelectedAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var entities = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => ids.Contains(b.Id))
            .OrderBy(b => b.CreatedTime)
            .ToListAsync();

        if (entities.Count == 0)
            throw new BusinessException("未找到选中的批次数据");

        var cols = columns?.Count > 0 ? columns : GetDefaultBatchPrintColumns();
        var summaryMap = await LoadScheduleStageMapAsync();
        var flowJudgmentMap = (await BuildFlowJudgmentMapAsync(entities.Select(b => b.Id).ToList()))
            .ToDictionary(kv => kv.Key, kv => kv.Value.Judgment);
        // ⚠️ 必须传显示映射：工段/生产模式显示名以配置表为权威，
        // 仅靠 SectionKeys 兜底会让配置表自定义工段（冷拔/切头尾/喷印/色标/倒角/其它变形，不在 SectionKeys.All）
        // 与改过名的工段在批量打印里显示英文 Key（与单条打印 PrintBatchAsync 口径一致）
        var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
        var processNameMap = await _processDefService.GetProcessNameMapAsync();
        var items = BuildBatchDictItems(entities, cols, summaryMap, flowJudgmentMap, sectionNameMap, processNameMap);
        return TablePrintHelper.GeneratePdf("生产批次", items, cols);
    }

    private static List<PrintColumnDef> GetDefaultBatchPrintColumns() => new()
    {
        new() { Key = "ProductionBatchNo", Label = "生产批号" },
        new() { Key = "TagNo", Label = "挂牌号" },
        new() { Key = "OpeningDate", Label = "开卡日期" },
        new() { Key = "CreatedTime", Label = "创建时间" },
        new() { Key = "WorkOrderNo", Label = "工单号" },
        new() { Key = "SalesOrderNo", Label = "订单号" },
        new() { Key = "ProductionType", Label = "生产类型" },
        new() { Key = "Status", Label = "状态" },
        new() { Key = "CurrentExecDate", Label = "截止执行日" },
        new() { Key = "CurrentGroupName", Label = "当前生产模式" },
        new() { Key = "CurrentSectionName", Label = "当前工段" },
        new() { Key = "CurrentEquipmentName", Label = "当前设备" },
        new() { Key = "CurrentOutsource", Label = "当前委外" },
        new() { Key = "CurrentSpec", Label = "当前规格" },
        new() { Key = "NextSectionName", Label = "下一工段" },
        new() { Key = "CorrespondingSpec", Label = "对应规格" },
        new() { Key = "NextProcess", Label = "下一生产模式" }
    };

    private static List<Dictionary<string, object>> BuildBatchDictItems(List<ProductionBatch> entities, List<PrintColumnDef> columns, Dictionary<string, int>? summaryMap = null, Dictionary<int, string>? flowJudgmentMap = null, IReadOnlyDictionary<string, string>? sectionNameMap = null, IReadOnlyDictionary<string, string>? processNameMap = null)
    {
        return entities.Select(b =>
        {
            var dict = new Dictionary<string, object>();
            foreach (var col in columns)
            {
                dict[col.Key] = GetBatchFieldValue(b, col.Key, summaryMap, flowJudgmentMap, sectionNameMap, processNameMap);
            }
            return dict;
        }).ToList();
    }

    private static object GetBatchFieldValue(ProductionBatch b, string key, Dictionary<string, int>? summaryMap = null, Dictionary<int, string>? flowJudgmentMap = null, IReadOnlyDictionary<string, string>? sectionNameMap = null, IReadOnlyDictionary<string, string>? processNameMap = null)
    {
        // 使用 switch 表达式处理字段映射 + 枚举转换
        return (key switch
        {
            // 批次基本信息
            "ProductionBatchNo" => b.ProductionBatchNo,
            "TagNo" => (object?)b.TagNo ?? "",
            "OpeningDate" => (object?)(b.OpeningDate?.ToString("yyyy-MM-dd") ?? ""),
            "Status" => EnumHelper.GetDisplayName(b.Status),
            "ProductionType" => TryGetEnumDisplay<ProductionType>(b.ProductionType),
            "ManufacturingItem" => EnumHelper.GetDisplayName(b.ManufacturingItem),
            "ProductionRatio" => b.ProductionRatio,
            "IsForceCompleted" => b.IsForceCompleted,
            "CurrentValidQty" => (object?)b.CurrentValidQty ?? DBNull.Value,
            "CurrentValidWeight" => (object?)b.CurrentValidWeight ?? DBNull.Value,
            "Remark" => (object?)b.Remark ?? "",
            "CreatedBy" => b.CreatedBy,
            "CreatedTime" => b.CreatedTime,
            "UpdatedTime" => b.UpdatedTime,
            "UpdatedBy" => b.UpdatedBy,
            "CurrentExecDate" => (object?)b.CurrentExecDate ?? DBNull.Value,
            "CurrentSectionCompleted" => (object?)b.CurrentSectionCompleted ?? DBNull.Value,
            "CutRequirement" => b.CutRequirement,
            "CutExecution" => (object?)b.CutExecution ?? DBNull.Value,
            "ProcessInspectionDefectQty" => (object?)b.ProcessInspectionDefectQty ?? DBNull.Value,
            "CutQuantity" => (object?)b.CutQuantity ?? DBNull.Value,
            // 2026-11-12：余料未切量（纯标识文本，空值输出空串，不参与任何判定）
            "UncutRemainderRemark" => (object?)b.UncutRemainderRemark ?? "",
            "CutDoubt" => b.IsForceCompleted ? EnumHelper.GetDisplayName(CutDoubtType.Normal) : b.CutDoubt.HasValue ? EnumHelper.GetDisplayName(b.CutDoubt.Value) : "",
            "RemainingWorkDays" => b.RemainingWorkDays,
            "TotalWorkDays" => b.TotalWorkDays,

            // 工单信息
            "WorkOrderNo" => b.WorkOrderNo,
            "SalesOrderNo" => b.SalesOrderNo,
            "ProcessingOrderNo" => (object?)b.ProcessingOrderNo ?? "",
            "SignDate" => b.SignDate == default ? "" : b.SignDate.ToString("yyyy-MM-dd"),
            "Salesman" => b.Salesman,
            "CustomerShortName" => (object?)b.CustomerShortName ?? "",
            "DeliveryDate" => b.DeliveryDate == default ? "" : b.DeliveryDate.ToString("yyyy-MM-dd"),
            "DelayPenalty" => b.DelayPenalty,
            "MaterialName" => TryGetEnumDisplay<PipeManufacturingType>(b.MaterialName),
            "SettlementMethod" => TryGetEnumDisplay<SettlementMethod>(b.SettlementMethod),
            "StandardCode" => b.StandardCode,
            "DeliveryState" => TryGetEnumDisplay<DeliveryState>(b.DeliveryState),
            "DeliveryStateAppendix" => (object?)b.DeliveryStateAppendix ?? "",
            "ManufacturingStatus" => TryGetEnumDisplay<DeliveryState>(b.ManufacturingStatus),
            "ManufacturingStatusAppendix" => (object?)b.ManufacturingStatusAppendix ?? "",
            "StandardGrade" => (object?)b.StandardGrade ?? "",
            "PlantGrade" => b.PlantGrade,
            "Specification" => b.Specification,
            "LengthStatus" => TryGetEnumDisplay<Core.Enums.LengthStatus>(b.LengthStatus),
            "TotalQuantity" => b.TotalQuantity,
            "TotalMeters" => b.TotalMeters,
            "TotalWeight" => b.TotalWeight,
            "MinLength" => (object?)b.MinLength ?? DBNull.Value,
            "MaxLength" => (object?)b.MaxLength ?? DBNull.Value,
            "OuterDiameterNegative" => b.OuterDiameterNegative,
            "OuterDiameterPositive" => b.OuterDiameterPositive,
            "WallThicknessNegative" => b.WallThicknessNegative,
            "WallThicknessPositive" => b.WallThicknessPositive,
            "TotalItemCount" => b.TotalItemCount,
            "ItemDetails" => (object?)b.ItemDetails ?? "",
            "TechnicalRequirements" => TryGetEnumDisplay<RequirementType>(b.TechnicalRequirements),

            // 生产执行（生产模式/工段英文 Key → 中文，与单条打印 ProcessDisplayText/SectionDisplayText 兜底口径一致）
            "CurrentGroupName" => ProcessDisplayText(b.CurrentGroupName, processNameMap),
            "CurrentSectionName" => SectionDisplayText(b.CurrentSectionName, sectionNameMap),
            "CurrentEquipmentName" => (object?)b.CurrentEquipmentName ?? "",
            "CurrentOutsource" => (object?)b.CurrentOutsource ?? "",
            "CurrentSpec" => (object?)b.CurrentSpec ?? "",
            "NextSectionName" => SectionDisplayText(b.NextSectionName, sectionNameMap),
            "CorrespondingSpec" => (object?)b.CorrespondingSpec ?? "",
            "NextProcess" => ProcessDisplayText(b.NextProcess, processNameMap),

            // 仓库信息
            "SourceInventoryBatchNo" => (object?)b.SourceInventoryBatchNo ?? "",
            "SourceMaterialType" => (object?)b.SourceMaterialType?.ToString() ?? "",
            "SourceName" => (object?)b.SourceName ?? "",
            "SourceHeatNo" => (object?)b.SourceHeatNo ?? "",
            "SourcePlantGrade" => (object?)b.SourcePlantGrade ?? "",
            "SourceSpecification" => (object?)b.SourceSpecification ?? "",
            "SourceLengthStatus" => TryGetEnumDisplay<Core.Enums.LengthStatus>(b.SourceLengthStatus),
            "SourceUnitWeight" => (object?)b.SourceUnitWeight ?? DBNull.Value,
            "InputType" => EnumHelper.GetDisplayName(b.InputType),
            "SourceProductionNo" => (object?)b.SourceProductionNo ?? "",
            "InputQuantity" => (object?)b.InputQuantity ?? DBNull.Value,
            "InputWeight" => (object?)b.InputWeight ?? DBNull.Value,
            "SourceRemark" => (object?)b.SourceRemark ?? DBNull.Value,
            "TheoreticalOutputQty" => (object?)b.TheoreticalOutputQty ?? DBNull.Value,
            "PreLossOutputQty" => b.PreLossOutputQty.HasValue ? b.PreLossOutputQty.Value.ToString() : "-",
            "TheoreticalOutputWeight" => (object?)b.TheoreticalOutputWeight ?? DBNull.Value,
            "TheoreticalUnitWeight" => (object?)b.TheoreticalUnitWeight ?? DBNull.Value,
            "RealtimeTheoreticalOutputQty" => b.RealtimeTheoreticalOutputQty?.ToString() ?? "",
            "RealtimePreLossOutputQty" => b.RealtimePreLossOutputQty.HasValue ? b.RealtimePreLossOutputQty.Value.ToString() : "-",
            "RealtimeTheoreticalOutputWeight" => b.RealtimeTheoreticalOutputWeight?.ToString() ?? "",
            "RealtimeTheoreticalDefectQty" => (object?)b.RealtimeTheoreticalDefectQty ?? DBNull.Value,
            "RealtimeTheoreticalDefectWeight" => (object?)b.RealtimeTheoreticalDefectWeight ?? DBNull.Value,
            "QuantityBalance" => b.IsForceCompleted ? EnumHelper.GetDisplayName(BatchQuantityBalanceStatus.Normal) : b.QuantityBalance.HasValue ? EnumHelper.GetDisplayName(b.QuantityBalance.Value) : "",

            // 质量（与列表 DTO 显示口径一致）
            "ProductUnitWeight" => (object?)b.ProductUnitWeight ?? DBNull.Value,
            "Remark2" => (object?)b.Remark2 ?? "",
            "Remark3" => (object?)b.Remark3 ?? "",

            // 关联工单状态（派生自工单执行状况读模型，与列表 DTO 显示口径一致）
            "ScheduleStage" => BuildScheduleStagePrintDisplay(b, summaryMap),
            "ExecutionMatch" => BuildExecutionMatchPrintDisplay(b, summaryMap),
            "FlowJudgment" => b.IsForceCompleted ? "正常" : flowJudgmentMap != null && flowJudgmentMap.TryGetValue(b.Id, out var fj) ? ProductionFlowKeys.ToChinese(fj) ?? "正常" : "正常",

            // 默认
            _ => ""
        })!;
    }

    /// <summary>打印：工单关注显示（null=略、-1=无此工单、0~4=工单暂停/工单完成/原料锁定/生产执行/成品检验）</summary>
    private static string BuildScheduleStagePrintDisplay(ProductionBatch b, Dictionary<string, int>? summaryMap)
    {
        if (b.WorkOrderNo == NotWorkOrder) return "略";
        if (summaryMap != null && summaryMap.TryGetValue(b.WorkOrderNo, out var stage))
            return IntStatusDisplayHelper.GetScheduleStageText(stage, "-");
        return "无此工单";
    }

    /// <summary>打印：执行匹配显示（错误=无此工单，或工单完成但批次现执行状态≠完成；其余正常）</summary>
    private static string BuildExecutionMatchPrintDisplay(ProductionBatch b, Dictionary<string, int>? summaryMap)
    {
        if (b.IsForceCompleted) return "正常";
        if (b.WorkOrderNo == NotWorkOrder) return "正常";
        if (summaryMap == null || !summaryMap.TryGetValue(b.WorkOrderNo, out var stage)) return "错误";
        return (stage == 1 && b.Status != BatchStatus.Completed) ? "错误" : "正常";
    }

    /// <summary>
    /// 尝试将字符串枚举值转为中文显示名，失败返回原始字符串
    /// </summary>
    private static string TryGetEnumDisplay<T>(string? value) where T : struct, Enum
    {
        return !string.IsNullOrEmpty(value) && Enum.TryParse<T>(value, out var result)
            ? EnumHelper.GetDisplayName(result)
            : (value ?? "");
    }

    public async Task<byte[]> PrintProcessCardAsync(ProcessCardPrintRequest request)
    {
        List<ProductionBatch> entities;

        if (request.Ids.Length > 0)
        {
            entities = await _context.ProductionBatches
                .AsNoTracking()
                .Include(b => b.ProcessGroups)
                .Where(b => request.Ids.Contains(b.Id))
                .OrderBy(b => b.CreatedTime)
                .ToListAsync();
        }
        else
        {
            entities = await _context.ProductionBatches
                .AsNoTracking()
                .Include(b => b.ProcessGroups)
                .OrderBy(b => b.CreatedTime)
                .ToListAsync();
        }

        if (entities.Count == 0)
            throw new BusinessException("未找到批次数据");

        var columns = await MergeProcessCardColumnsAsync(request.Columns);
        var style = await _processCardStyleDefinitionService.GetStyleMapAsync();
        return ProcessCardPrintHelper.GeneratePdf(entities, columns,
            sectionNameMap: await _sectionNameDisplay.GetSectionNameMapAsync(),
            processNameMap: await _processDefService.GetProcessNameMapAsync(),
            style: style);
    }

    /// <summary>
    /// 按「源订单号 + 工单项次首个序号」反查订单技术要求（ProductRequirement）。
    /// 开卡时用于把技术要求复制为批次实体快照；无源订单号/无项次/查不到 → null。
    /// </summary>
    private async Task<ProductRequirement?> LoadProductRequirementAsync(string? salesOrderNo, string? orderItemIds)
    {
        if (string.IsNullOrWhiteSpace(salesOrderNo) || string.IsNullOrWhiteSpace(orderItemIds))
            return null;

        var firstSeqText = orderItemIds.Split(',', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (firstSeqText == null || !int.TryParse(firstSeqText.Trim(), out var seq))
            return null;

        var orderNo = salesOrderNo.Trim();
        // ⚠️ 订单号走导航 SalesOrder.OrderNumber：OrderItem.OrderNumber 冗余快照列 UI 创建订单时从未赋值（真库实测有 NULL 行），
        //    按列比对会让新建订单的技术要求查不到 → 开卡快照落空、工艺卡技术要求整块空白
        return await (from oi in _context.OrderItems.AsNoTracking()
                      join pr in _context.ProductRequirements.AsNoTracking() on oi.Id equals pr.OrderItemId
                      where oi.SalesOrder.OrderNumber == orderNo && oi.Sequence == seq
                      select pr).FirstOrDefaultAsync();
    }

    /// <summary>
    /// 把订单技术要求（ProductRequirement）的 18 个快照字段复制到批次实体。
    /// 不含 4 个公差（批次已有同名字段、由工单路径带入，避免覆盖前端传入值）。
    /// ⚠️ 取值优先级：前端传入值（<paramref name="request"/>）&gt; 订单技术要求（<paramref name="pr"/>）&gt; 实体默认值。
    /// 前端在「工单技术要求」卡上修改后必须能落库，故此处一律以请求值优先（否则会被订单源静默覆写）。
    /// </summary>
    private static void ApplyTechRequirementSnapshot(ProductionBatch entity, ProductRequirement? pr, CreateProductionBatchRequest request)
    {
        entity.SurfaceQuality = request.SurfaceQuality ?? pr?.SurfaceQuality;
        entity.LengthDeviation = request.LengthDeviation ?? pr?.LengthDeviation;
        entity.Straightness = request.Straightness ?? pr?.Straightness;
        entity.Ovality = request.Ovality ?? pr?.Ovality;
        entity.Roughness = request.Roughness ?? pr?.Roughness;
        entity.PipeCap = request.PipeCap ?? pr?.PipeCap;

        entity.PmiInspection = request.PmiInspection ?? pr?.PmiInspection ?? entity.PmiInspection;
        entity.SurfaceInspection = request.SurfaceInspection ?? pr?.SurfaceInspection ?? entity.SurfaceInspection;
        entity.Endoscopy = request.Endoscopy ?? pr?.Endoscopy ?? entity.Endoscopy;
        entity.HydrostaticTest = request.HydrostaticTest ?? pr?.HydrostaticTest ?? entity.HydrostaticTest;
        entity.UnderwaterPressure = request.UnderwaterPressure ?? pr?.UnderwaterPressure ?? entity.UnderwaterPressure;
        entity.EddyCurrent = request.EddyCurrent ?? pr?.EddyCurrent ?? entity.EddyCurrent;
        entity.UltrasonicTest = request.UltrasonicTest ?? pr?.UltrasonicTest ?? entity.UltrasonicTest;
        entity.PortColoring = request.PortColoring ?? pr?.PortColoring ?? entity.PortColoring;

        entity.PrintingContent = request.PrintingContent ?? pr?.PrintingContent;
        entity.ColorMarkRequirement = request.ColorMarkRequirement ?? pr?.ColorMarkRequirement;
        entity.OtherRequirement = request.OtherRequirement ?? pr?.OtherRequirement;
    }

    /// <summary>
    /// 工艺卡列定义与格式设置配置表合并：以数据库配置（ProcessCardColumnDefinition）为权威覆盖请求列定义，
    /// 使格式设置（是否启用/所属行/列顺序/列权重）保存即生效。未配置的列（如新启用工段）保留请求值并补默认权重。
    /// </summary>
    private async Task<List<ProcessCardColumnDef>> MergeProcessCardColumnsAsync(List<ProcessCardColumnDef> requestColumns)
    {
        if (requestColumns == null || requestColumns.Count == 0)
            return requestColumns ?? new List<ProcessCardColumnDef>();

        var configMap = await _processCardColumnDefinitionService.GetConfigMapAsync();

        // 生产模式无配置行的列（如新增后尚未落配置表的工段）：请求值由前端按「序数」顺排，
        // 必然与配置表的固定 ColumnIndex 撞号（渲染色带/列位错乱）→ 统一顺延到配置表最大列号之后。
        var processGroupMaxIndex = configMap.Values
            .Where(v => v.BlockKey == "ProcessGroup")
            .Select(v => v.ColumnIndex)
            .DefaultIfEmpty(0)
            .Max();

        var result = new List<ProcessCardColumnDef>(requestColumns.Count);
        foreach (var col in requestColumns)
        {
            if (configMap.TryGetValue($"{col.BlockKey}|{col.Key}", out var cfg))
            {
                // 有配置行：以数据库配置为权威（Label/Visible/RowIndex/ColumnIndex/ColumnWeight 全覆盖）
                result.Add(new ProcessCardColumnDef
                {
                    BlockKey = col.BlockKey,
                    Key = col.Key,
                    Label = cfg.Label,
                    Visible = cfg.Visible,
                    RowIndex = cfg.RowIndex,
                    ColumnIndex = cfg.ColumnIndex,
                    ColumnWeight = cfg.ColumnWeight
                });
            }
            else
            {
                // 无配置行（如新启用工段）：保留请求值，列宽权重补 ProcessCardLayoutDefaults 兜底
                var weight = col.ColumnWeight > 0 ? col.ColumnWeight : ProcessCardLayoutDefaults.GetDefaultWeight(col.BlockKey, col.Key);
                var columnIndex = col.ColumnIndex;
                if (string.Equals(col.BlockKey, "ProcessGroup", StringComparison.Ordinal))
                    columnIndex = ++processGroupMaxIndex;
                result.Add(new ProcessCardColumnDef
                {
                    BlockKey = col.BlockKey,
                    Key = col.Key,
                    Label = col.Label,
                    Visible = col.Visible,
                    RowIndex = col.RowIndex > 0 ? col.RowIndex : 1,
                    ColumnIndex = columnIndex,
                    ColumnWeight = weight
                });
            }
        }
        return result;
    }

    /// <summary>
    /// 状态跟踪组可空字符串列筛选选项：非空值去重升序；存在空（null/空白）时在首位追加空值哨兵，
    /// 前端选中后用 isnull / in + IncludeNull 生成 IS NULL 条件。
    /// </summary>
    private static List<string> BuildNullableStringFilterList(IEnumerable<string?> source)
    {
        var materialized = source.ToList();
        var list = materialized
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!)
            .Distinct()
            .OrderBy(v => v)
            .ToList();
        if (materialized.Any(v => string.IsNullOrWhiteSpace(v)))
            list.Insert(0, FilterNull);
        return list;
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.BatchFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            // 注意：枚举列（ProductionType/Status/MaterialName 等）不在此处返回，
            // 由前端 EnumOptions fallback 直接提供带中文 Display 的选项，避免映射丢失。
            var results = await _context.ProductionBatches
                .AsNoTracking()
                .Select(b => new
                {
                    b.ProductionBatchNo,
                    b.TagNo,
                    b.OpeningDate,
                    b.WorkOrderNo,
                    b.ProcessingOrderNo,
                    b.SalesOrderNo,
                    b.CurrentExecDate,
                    b.CurrentGroupName,
                    b.CurrentSectionName,
                    b.CurrentEquipmentName,
                    b.CurrentOutsource,
                    b.CurrentSpec,
                    b.NextSectionName,
                    b.CorrespondingSpec,
                    b.NextProcess,
                    b.SignDate,
                    b.Salesman,
                    b.CustomerShortName,
                    b.DeliveryDate,
                    b.StandardCode,
                    b.StandardGrade,
                    b.PlantGrade,
                    b.Specification,
                    b.CreatedBy,
                    b.CreatedTime,
                    b.Remark,
                    b.UpdatedBy,
                    b.SourceInventoryBatchNo,
                    b.SourceProductionNo,
                    b.SourcePlantGrade,
                    b.SourceName,
                    b.SourceHeatNo,
                    b.SourceSpecification,
                    b.SourceLengthStatus,
                    b.Remark2,
                    b.Remark3,
                    b.UncutRemainderRemark,
                    b.DeliveryStateAppendix,
                    b.ManufacturingStatusAppendix
                })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["ProductionBatchNo"] = results.Select(x => x.ProductionBatchNo).Distinct().OrderBy(x => x).ToList(),
                ["TagNo"] = results.Select(x => x.TagNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["OpeningDate"] = results.Where(x => x.OpeningDate.HasValue)
                    .Select(x => x.OpeningDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["WorkOrderNo"] = results.Select(x => x.WorkOrderNo).Distinct().OrderBy(x => x).ToList(),
                ["ProcessingOrderNo"] = results.Select(x => x.ProcessingOrderNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SalesOrderNo"] = results.Select(x => x.SalesOrderNo).Distinct().OrderBy(x => x).ToList(),
                ["CurrentExecDate"] = results.Where(x => x.CurrentExecDate.HasValue)
                    .Select(x => x.CurrentExecDate!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                // 状态跟踪组可空字符串列：空（null/空白）以哨兵 "__EXCEL_FILTER_NULL__" 置首，供筛选下拉「空值」选项体现
                ["CurrentGroupName"] = BuildNullableStringFilterList(results.Select(x => x.CurrentGroupName)),
                ["CurrentSectionName"] = BuildNullableStringFilterList(results.Select(x => x.CurrentSectionName)),
                ["CurrentEquipmentName"] = BuildNullableStringFilterList(results.Select(x => x.CurrentEquipmentName)),
                ["CurrentOutsource"] = BuildNullableStringFilterList(results.Select(x => x.CurrentOutsource)),
                ["CurrentSpec"] = BuildNullableStringFilterList(results.Select(x => x.CurrentSpec)),
                ["NextSectionName"] = BuildNullableStringFilterList(results.Select(x => x.NextSectionName)),
                ["CorrespondingSpec"] = BuildNullableStringFilterList(results.Select(x => x.CorrespondingSpec)),
                ["NextProcess"] = BuildNullableStringFilterList(results.Select(x => x.NextProcess)),
                ["SignDate"] = results.Select(x => x.SignDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["Salesman"] = results.Select(x => x.Salesman).Distinct().OrderBy(x => x).ToList(),
                ["CustomerShortName"] = results.Select(x => x.CustomerShortName).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["DeliveryDate"] = results.Select(x => x.DeliveryDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(x => x).ToList(),
                ["StandardCode"] = results.Select(x => x.StandardCode).Distinct().OrderBy(x => x).ToList(),
                ["StandardGrade"] = results.Select(x => x.StandardGrade).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["PlantGrade"] = results.Select(x => x.PlantGrade).Distinct().OrderBy(x => x).ToList(),
                ["Specification"] = results.Select(x => x.Specification).Distinct().OrderBy(x => x).ToList(),
                ["CreatedBy"] = results.Select(x => x.CreatedBy).Distinct().OrderBy(x => x).ToList(),
                ["CreatedTime"] = results.Select(x => x.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")).Distinct().OrderBy(x => x).ToList(),
                ["Remark"] = results.Select(x => x.Remark).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["UpdatedBy"] = results.Select(x => x.UpdatedBy).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SourceInventoryBatchNo"] = results.Select(x => x.SourceInventoryBatchNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SourceProductionNo"] = results.Select(x => x.SourceProductionNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SourcePlantGrade"] = results.Select(x => x.SourcePlantGrade).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SourceName"] = results.Select(x => x.SourceName).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SourceHeatNo"] = results.Select(x => x.SourceHeatNo).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SourceSpecification"] = results.Select(x => x.SourceSpecification).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["SourceLengthStatus"] = results.Select(x => x.SourceLengthStatus).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["Remark2"] = results.Select(x => x.Remark2).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["Remark3"] = results.Select(x => x.Remark3).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["UncutRemainderRemark"] = results.Select(x => x.UncutRemainderRemark).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["DeliveryStateAppendix"] = results.Select(x => x.DeliveryStateAppendix).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
                ["ManufacturingStatusAppendix"] = results.Select(x => x.ManufacturingStatusAppendix).Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    // ========== 辅助方法 ==========

    /// <summary>
    /// 断切倍率累乘（空 = 1；支持最多 1 位小数）
    /// </summary>
    private static decimal CalculateCuttingRateProduct(IEnumerable<decimal?> rates)
    {
        decimal product = 1;
        foreach (var rate in rates)
            product *= rate ?? 1;
        return product;
    }

    /// <summary>
    /// 解析新建生产批号：手工录入仅在规则为「编辑」时允许（自由文本，去首尾空白，查重）；
    /// 留空则按规则自动生成。
    /// </summary>
    private async Task<string> ResolveCreateBatchNoAsync(string? manualBatchNo)
    {
        if (string.IsNullOrWhiteSpace(manualBatchNo))
            return await GenerateBatchNoAsync();

        var rule = await NumberingHelper.ResolveRuleAsync(_numberingRuleService, NumberingRuleKeys.BatchNo);
        if (rule.EditMode != MES.Core.Enums.NumberingEditMode.Editable)
            throw new BusinessException("生产批号规则为只读，不允许手工录入生产批号");

        var manual = manualBatchNo.Trim();
        if (manual.Length > NumberingRuleKeys.ManualNumberMaxLength)
            throw new BusinessException($"生产批号最长 {NumberingRuleKeys.ManualNumberMaxLength} 个字符");
        if (await _context.ProductionBatches.AnyAsync(b => b.ProductionBatchNo == manual))
            throw new BusinessException("生产批号已存在");
        return manual;
    }

    private async Task<string> GenerateBatchNoAsync()
    {
        var now = DateTime.Now;
        var rule = await NumberingHelper.ResolveRuleAsync(_numberingRuleService, NumberingRuleKeys.BatchNo);
        var pattern = rule.BuildPrefix(now);
        var seqDigits = rule.SeqDigits;
        var batchMaxSequence = (int)await GetConfigAsync("BatchSequence", "BatchMaxSequence", 9999m);

        // 查找当月最大序号
        var existingNos = await _context.ProductionBatches
            .Where(b => b.ProductionBatchNo.StartsWith(pattern))
            .Select(b => b.ProductionBatchNo)
            .ToListAsync();

        int nextSeq = MES.Core.Helpers.DocumentNumberHelper.ComputeMaxSequence(existingNos, pattern, seqDigits) + 1;

        if (nextSeq > batchMaxSequence)
            throw new BusinessException($"当月生产批号已用尽（最大序号 {batchMaxSequence}）");

        return DocumentNumberHelper.FormatSequence(pattern, nextSeq, seqDigits);
    }

    public async Task<List<DefectRateBatchDto>> GetDefectRateAlertsAsync()
    {
        // 缺陷率预警阈值（配置化，默认 3%）
        var defectRateAlarmRatio = await GetConfigAsync("ProductionThreshold", "DefectRateAlarmRatio", 0.03m);

        // 过程检验按批次分组，聚合次品支数和检验支数，取最新检验时间
        var defectGroups = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Where(InspectionRecordFilters.Process)
            .Where(p => p.Quantity.HasValue && p.Quantity.Value > 0)
            .GroupBy(p => p.ProductionBatchId)
            .Select(g => new
            {
                ProductionBatchId = g.Key,
                // 2026-11-02：严重次品支 = 原「返整+入备库+入次品库」三档合计
                TotalDefectQty = g.Sum(p => p.DefectTotalQuantity ?? 0),
                TotalInspectionQty = g.Sum(p => p.Quantity ?? 0),
                MaxInspectionTime = g.Max(p => (DateTimeOffset?)p.CreatedTime)
            })
            .Where(x => x.TotalInspectionQty > 0
                     && (decimal)x.TotalDefectQty / (decimal)x.TotalInspectionQty > defectRateAlarmRatio)
            .ToListAsync();

        if (defectGroups.Count == 0)
            return new List<DefectRateBatchDto>();

        var batchIds = defectGroups.Select(x => x.ProductionBatchId).ToList();

        // 关联批次表获取批次信息（排除已完成批次）
        var batches = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => batchIds.Contains(b.Id) && b.Status != BatchStatus.Completed)
            .Select(b => new { b.Id, b.ProductionBatchNo, b.WorkOrderNo, b.UpdatedTime })
            .ToListAsync();

        var batchMap = batches.ToDictionary(b => b.Id, b => b);

        // 消除逻辑：批次最后更新时间 >= 最新检验时间 → 已处理，不展示
        var result = defectGroups
            .Where(x => batchMap.ContainsKey(x.ProductionBatchId))
            .Where(x => batchMap[x.ProductionBatchId].UpdatedTime < x.MaxInspectionTime)
            .Select(x =>
            {
                var b = batchMap[x.ProductionBatchId];
                return new DefectRateBatchDto
                {
                    BatchId = x.ProductionBatchId,
                    ProductionBatchNo = b.ProductionBatchNo,
                    WorkOrderNo = b.WorkOrderNo ?? "-",
                    DefectRate = Math.Round((decimal)x.TotalDefectQty / (decimal)x.TotalInspectionQty * 100, 1)
                };
            })
            .OrderByDescending(d => d.DefectRate)
            .ToList();

        _logger.LogInformation("缺陷率预警查询完成: 发现 {Count} 个批次超阈值（已排除已处理批次）", result.Count);

        return result;
    }

    public async Task<List<ProductionBatchWorkOrderMismatchDto>> VerifyWorkOrderNosAsync()
    {
        // 获取所有生产批次中非空的工单号（排除NotWorkOrder标记）
        var batchWorkOrderNos = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => !string.IsNullOrEmpty(b.WorkOrderNo) && b.WorkOrderNo != NotWorkOrder)
            .Select(b => new BatchWorkOrderRef { BatchId = b.Id, ProductionBatchNo = b.ProductionBatchNo, WorkOrderNo = b.WorkOrderNo })
            .ToListAsync();

        if (batchWorkOrderNos.Count == 0)
            return new List<ProductionBatchWorkOrderMismatchDto>();

        // 获取所有存在的工单号
        var existingWorkOrderNos = await _context.WorkOrders
            .AsNoTracking()
            .Select(wo => wo.WorkOrderNo)
            .Distinct()
            .ToListAsync();

        var existingSet = new HashSet<string>(existingWorkOrderNos, StringComparer.OrdinalIgnoreCase);

        // 找出批次引用了但工单表中不存在的工单号
        var mismatches = batchWorkOrderNos
            .Where(b => !existingSet.Contains(b.WorkOrderNo))
            .Select(b => new ProductionBatchWorkOrderMismatchDto
            {
                BatchId = b.BatchId,
                ProductionBatchNo = b.ProductionBatchNo,
                WorkOrderNo = b.WorkOrderNo
            })
            .ToList();

        _logger.LogInformation("工单号验证完成: 共检查 {Total} 个批次, 发现 {Mismatch} 个不匹配",
            batchWorkOrderNos.Count, mismatches.Count);

        return mismatches;
    }

    /// <summary>
    /// 工单号校验用的内部载体（生产批次主表 + 关联工单子表 合并视角）
    /// </summary>
    private sealed class BatchWorkOrderRef
    {
        public int BatchId { get; set; }
        public string ProductionBatchNo { get; set; } = null!;
        public string WorkOrderNo { get; set; } = null!;
    }

    /// <summary>
    /// 校验：含「对外加工来料」时，生产类型必须为「对外加工」。
    /// <para>
    /// 对外加工批次的来料来自对外加工台账（<see cref="BatchInputType.EntrustedProcessing"/>），
    /// 其工单号口径为「非工单」、并需承载加工单号，故生产类型只能是对外加工。
    /// </para>
    /// </summary>
    private static void EnsureExternalProcessingTypeMatchesSources(List<SourceBatchItemRequest>? items, bool isExternalProcessing)
    {
        if (isExternalProcessing || items == null || items.Count == 0)
            return;

        if (items.Any(i => i.SourceType == BatchInputType.EntrustedProcessing))
            throw new BusinessException("含对外加工来料时，生产类型必须为「对外加工」");
    }

    /// <summary>
    /// 校验投料来源明细（按行类型分支）：仓库投料须有库存批次、编号拆分须有源生产批次；两类来源可并存。
    /// <para>
    /// 「编号拆分」改为「先拆再改」口径（2026-12-16）：仅校验源生产批次存在。
    /// 不再校验源批次的工单号 / 状态 / 入库工段 / 可用量，也不比较数量；
    /// 原批次是否「非工单 + 完成」及拆分数量疑问改为列表页实时通知提醒。
    /// </para>
    /// </summary>
    /// <param name="items">投料来源明细（null 或空直接返回）</param>
    /// <param name="selfBatchId">本批次 Id（编辑时用于排除「源批次=自身」）</param>
    private async Task ValidateSourceItemsAsync(List<SourceBatchItemRequest>? items, int? selfBatchId)
    {
        if (items == null || items.Count == 0)
            return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < items.Count; i++)
        {
            var src = items[i];
            var no = i + 1;

            if (src.SourceType == BatchInputType.SplitFromNumber)
            {
                if (!src.SourceProductionBatchId.HasValue || src.SourceProductionBatchId.Value <= 0)
                    throw new BusinessException($"第 {no} 行：编号拆分必须指定源生产批次");
                if (src.InventoryBatchId.HasValue)
                    throw new BusinessException($"第 {no} 行：编号拆分不能同时关联库存批次");
                if (selfBatchId.HasValue && src.SourceProductionBatchId.Value == selfBatchId.Value)
                    throw new BusinessException($"第 {no} 行：源生产批次不能是本批次自身");
                if (!seen.Add($"S:{src.SourceProductionBatchId.Value}"))
                    throw new BusinessException($"第 {no} 行：源生产批次重复");
            }
            else if (src.SourceType == BatchInputType.EntrustedProcessing)
            {
                if (!src.EntrustedOutboundRecordId.HasValue || src.EntrustedOutboundRecordId.Value <= 0)
                    throw new BusinessException($"第 {no} 行：对外加工投料必须指定「对外料投产」出库记录");
                if (src.InventoryBatchId.HasValue || src.SourceProductionBatchId.HasValue)
                    throw new BusinessException($"第 {no} 行：对外加工投料不能同时关联库存批次或源生产批次");
                if (!seen.Add($"E:{src.EntrustedOutboundRecordId.Value}"))
                    throw new BusinessException($"第 {no} 行：对外加工来料重复");
            }
            else
            {
                if (!src.InventoryBatchId.HasValue || src.InventoryBatchId.Value <= 0)
                    throw new BusinessException($"第 {no} 行：仓库投料必须指定库存批次");
                if (src.SourceProductionBatchId.HasValue)
                    throw new BusinessException($"第 {no} 行：仓库投料不能同时指定源生产批次");
                if (!seen.Add($"W:{src.InventoryBatchId.Value}:{src.OutboundRecordId?.ToString() ?? "-"}"))
                    throw new BusinessException($"第 {no} 行：来源重复");
            }
        }

        // 仓库投料行：出库即整单领用（口径 A）
        // 仓库侧先按需「分批出库」，故每次出库记录的重量即为该批次的领料重量；
        // 一次出库记录只能归属一张生产批次，且不允许部分领用。
        var warehouseRows = items
            .Where(s => s.SourceType == BatchInputType.Warehouse && s.InventoryBatchId.HasValue)
            .ToList();
        if (warehouseRows.Count > 0)
        {
            var outboundIds = warehouseRows
                .Where(s => s.OutboundRecordId.HasValue && s.OutboundRecordId.Value > 0)
                .Select(s => s.OutboundRecordId!.Value)
                .Distinct()
                .ToList();

            var outbounds = await _context.OutboundRecords.AsNoTracking()
                .Where(o => outboundIds.Contains(o.Id))
                .Select(o => new
                {
                    o.Id,
                    o.InventoryBatchId,
                    o.OutboundQuantity,
                    o.OutboundWeight
                })
                .ToListAsync();

            var linkedElsewhere = await _context.ProductionBatchInventories.AsNoTracking()
                .Where(p => p.OutboundRecordId != null
                         && outboundIds.Contains(p.OutboundRecordId.Value)
                         && (!selfBatchId.HasValue || p.ProductionBatchId != selfBatchId.Value))
                .Select(p => p.OutboundRecordId!.Value)
                .Distinct()
                .ToListAsync();

            for (var i = 0; i < items.Count; i++)
            {
                var src = items[i];
                if (src.SourceType != BatchInputType.Warehouse)
                    continue;

                var no = i + 1;
                if (!src.OutboundRecordId.HasValue || src.OutboundRecordId.Value <= 0)
                    throw new BusinessException($"第 {no} 行：仓库投料必须指定出库记录（请从「待投料-仓库出库」列表中选择）");

                var outbound = outbounds.FirstOrDefault(x => x.Id == src.OutboundRecordId.Value);
                if (outbound == null)
                    throw new BusinessException($"第 {no} 行：出库记录不存在");
                if (outbound.InventoryBatchId != src.InventoryBatchId)
                    throw new BusinessException($"第 {no} 行：出库记录与所选库存批次不匹配");
                if (linkedElsewhere.Contains(outbound.Id))
                    throw new BusinessException($"第 {no} 行：该出库记录已被其它生产批次领用");
                if (src.InputQuantity != outbound.OutboundQuantity || src.InputWeight != outbound.OutboundWeight)
                    throw new BusinessException(
                        $"第 {no} 行：仓库投料须整单领用（出库支数 {outbound.OutboundQuantity}，出库重量 {outbound.OutboundWeight.ToString("G29")}kg）");
            }
        }

        // 对外加工投料行：两段式 —— 引用既有「对外料投产」出库记录，整笔一对一领用
        // （先原料出库扣减结余，建批只反引该记录，不再扣减/不新建记录）
        var entrustedRows = items
            .Where(s => s.SourceType == BatchInputType.EntrustedProcessing)
            .ToList();
        if (entrustedRows.Count > 0)
        {
            var recIds = entrustedRows
                .Where(s => s.EntrustedOutboundRecordId.HasValue && s.EntrustedOutboundRecordId.Value > 0)
                .Select(s => s.EntrustedOutboundRecordId!.Value)
                .Distinct()
                .ToList();

            var records = await _context.EntrustedOutboundRecords.AsNoTracking()
                .Where(r => recIds.Contains(r.Id))
                .Select(r => new { r.Id, r.EntrustedInventoryBatchId, r.OutboundType, r.OutboundQuantity, r.OutboundWeight })
                .ToListAsync();

            var recBatchIds = records.Select(r => r.EntrustedInventoryBatchId).Distinct().ToList();
            var recStages = await _context.EntrustedInventoryBatches.AsNoTracking()
                .Where(b => recBatchIds.Contains(b.Id))
                .Select(b => new { b.Id, b.Stage, b.OrderNo, b.Sequence })
                .ToListAsync();

            // 该出库记录已被其它生产批次领用则不可再引用（编辑时排除自身，允许原样保存）
            var linkedElsewhere = await _context.ProductionBatchInventories.AsNoTracking()
                .Where(p => p.EntrustedOutboundRecordId != null
                         && recIds.Contains(p.EntrustedOutboundRecordId.Value)
                         && (!selfBatchId.HasValue || p.ProductionBatchId != selfBatchId.Value))
                .Select(p => p.EntrustedOutboundRecordId!.Value)
                .Distinct()
                .ToListAsync();

            for (var i = 0; i < items.Count; i++)
            {
                var src = items[i];
                if (src.SourceType != BatchInputType.EntrustedProcessing)
                    continue;

                var no = i + 1;
                if (!src.EntrustedOutboundRecordId.HasValue || src.EntrustedOutboundRecordId.Value <= 0)
                    throw new BusinessException($"第 {no} 行：对外加工投料必须指定「对外料投产」出库记录（请从「待投料-对外加工来料」列表中选择）");

                var rec = records.FirstOrDefault(x => x.Id == src.EntrustedOutboundRecordId.Value);
                if (rec == null)
                    throw new BusinessException($"第 {no} 行：对外加工出库记录不存在");
                if (rec.OutboundType != EntrustedOutboundType.RawIssue)
                    throw new BusinessException($"第 {no} 行：仅「对外料投产」出库记录可作为来料");
                var stage = recStages.FirstOrDefault(x => x.Id == rec.EntrustedInventoryBatchId)?.Stage;
                if (stage != EntrustedInventoryStage.Raw)
                    throw new BusinessException($"第 {no} 行：仅对外加工库-来料区出库记录可作为来料");
                if (linkedElsewhere.Contains(rec.Id))
                    throw new BusinessException($"第 {no} 行：该出库记录已被其它生产批次领用");
                if (src.InputQuantity != rec.OutboundQuantity || src.InputWeight != rec.OutboundWeight)
                    throw new BusinessException(
                        $"第 {no} 行：对外加工投料须整笔领用（出库支数 {rec.OutboundQuantity}，出库重量 {rec.OutboundWeight.ToString("G29")}kg）");
            }

            // 同一生产批次的多笔对外加工来料必须来自同一加工单号（OrderNo + Sequence）：
            // 加工单号作为与工单号并列的单值快照，跨单合并无法用单字段表达，直接拒绝。
            var processingOrderKeys = entrustedRows
                .Select(s => records.FirstOrDefault(x => x.Id == s.EntrustedOutboundRecordId!.Value))
                .Where(r => r != null)
                .Select(r =>
                {
                    var batch = recStages.FirstOrDefault(x => x.Id == r!.EntrustedInventoryBatchId);
                    return batch == null ? null : $"{batch.OrderNo}-{batch.Sequence:D2}";
                })
                .Where(k => k != null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (processingOrderKeys.Count > 1)
                throw new BusinessException("对外加工批次不能合并多个加工单的来料，请分开建批");
        }

        // 编号拆分的源批次存在性校验（2026-12-16「先拆再改」：不校验工单号/状态/入库工段/可用量，不比较数量）
        var splitIds = items
            .Where(s => s.SourceType == BatchInputType.SplitFromNumber && s.SourceProductionBatchId.HasValue)
            .Select(s => s.SourceProductionBatchId!.Value)
            .Distinct()
            .ToList();
        if (splitIds.Count == 0)
            return;

        var existingSplitIds = await _context.ProductionBatches.AsNoTracking()
            .Where(b => splitIds.Contains(b.Id))
            .Select(b => b.Id)
            .ToListAsync();

        for (int i = 0; i < items.Count; i++)
        {
            var src = items[i];
            if (src.SourceType != BatchInputType.SplitFromNumber || !src.SourceProductionBatchId.HasValue)
                continue;

            if (!existingSplitIds.Contains(src.SourceProductionBatchId.Value))
                throw new BusinessException($"第 {i + 1} 行：源生产批次不存在");
        }
    }

    /// <summary>
    /// 由来源明细推导批次级投料类型：含仓库投料行 → 仓库投料；
    /// 含对外加工投料行 → 对外加工投料；纯原批次拆分 → 编号拆分。
    /// </summary>
    private static BatchInputType DeriveInputType(List<SourceBatchItemRequest> items)
    {
        if (items.Any(s => s.SourceType == BatchInputType.Warehouse))
            return BatchInputType.Warehouse;
        if (items.Any(s => s.SourceType == BatchInputType.EntrustedProcessing))
            return BatchInputType.EntrustedProcessing;
        return BatchInputType.SplitFromNumber;
    }

    /// <summary>
    /// 全量替换生产批次的投料来源明细（2026-12-16「先拆再改」口径：不动源批次任何字段/量，不再扣减/回滚）。
    /// 对外加工投料行：两段式下出库记录独立存在，替换来源只解链（移除旧明细），不回退台账结余、不删除出库记录。
    /// </summary>
    /// <returns>新明细</returns>
    private async Task<List<ProductionBatchInventory>> ReplaceSourceItemsAsync(
        int productionBatchId, List<SourceBatchItemRequest>? items)
    {
        var oldLinks = await _context.ProductionBatchInventories
            .Where(pbi => pbi.ProductionBatchId == productionBatchId)
            .ToListAsync();
        if (oldLinks.Count > 0)
            _context.ProductionBatchInventories.RemoveRange(oldLinks);

        var links = await BuildSourceInventoryItemsAsync(productionBatchId, items);
        _context.ProductionBatchInventories.AddRange(links);
        return links;
    }

    /// <summary>
    /// 批次头「投料信息」以仓库/出库为准（2026-11-08）：取「首条仓库投料行」对应库存批次的
    /// 原料类型 / 炉号 / 工厂牌号。无仓库投料行（纯编号拆分）返回 null，不覆盖既有来源继承逻辑。
    /// </summary>
    private async Task<(MaterialForm? MaterialForm, string? HeatNo, string? PlantGrade)?> ResolveHeadSourceFromWarehouseAsync(
        List<SourceBatchItemRequest>? items)
    {
        var first = items?.FirstOrDefault(i => i.SourceType == BatchInputType.Warehouse && i.InventoryBatchId.HasValue);
        if (first == null)
            return null;

        var inventoryBatch = await _context.InventoryBatches
            .Where(x => x.Id == first.InventoryBatchId!.Value)
            .Select(x => new { x.MaterialForm, x.HeatNo, x.PlantGrade })
            .FirstOrDefaultAsync();
        if (inventoryBatch == null)
            return null;

        // 2026-11-16 阶段 6：批次头「原料类型」直接取库存批物料形态
        return (inventoryBatch.MaterialForm, inventoryBatch.HeatNo, inventoryBatch.PlantGrade);
    }

    /// <summary>
    /// 对外加工批次头「投料信息」取「首条对外加工投料行」对应来料台账批次的
    /// 物料形态 / 工厂牌号 / 规格 / 台账批号。无对外加工投料行返回 null。
    /// </summary>
    private async Task<(MaterialForm? MaterialForm, string? PlantGrade, string? Specification, string? EntrustedBatchNo)?> ResolveHeadSourceFromEntrustedAsync(
        List<SourceBatchItemRequest>? items)
    {
        var first = items?.FirstOrDefault(i => i.SourceType == BatchInputType.EntrustedProcessing && i.EntrustedOutboundRecordId.HasValue);
        if (first == null)
            return null;

        var eb = await (from r in _context.EntrustedOutboundRecords.AsNoTracking()
                        join b in _context.EntrustedInventoryBatches.AsNoTracking() on r.EntrustedInventoryBatchId equals b.Id
                        where r.Id == first.EntrustedOutboundRecordId!.Value
                        select new { b.MaterialForm, b.PlantGrade, b.Specification, b.EntrustedBatchNo })
                       .FirstOrDefaultAsync();
        if (eb == null)
            return null;

        return (eb.MaterialForm, eb.PlantGrade, eb.Specification, eb.EntrustedBatchNo);
    }

    /// <summary>
    /// 对外加工批次「加工单号」：取首条对外加工投料行所引用来料台账批次的
    /// {OrderNo}-{Sequence:D2}（ValidateSourceItemsAsync 已保证同批次各投料行同属一加工单）。
    /// 无对外加工投料行返回 null。
    /// </summary>
    private async Task<string?> ResolveEntrustedProcessingOrderNoAsync(List<SourceBatchItemRequest>? items)
    {
        var first = items?.FirstOrDefault(i =>
            i.SourceType == BatchInputType.EntrustedProcessing && i.EntrustedOutboundRecordId.HasValue);
        if (first == null)
            return null;

        var key = await (from r in _context.EntrustedOutboundRecords.AsNoTracking()
                         join b in _context.EntrustedInventoryBatches.AsNoTracking() on r.EntrustedInventoryBatchId equals b.Id
                         where r.Id == first.EntrustedOutboundRecordId!.Value
                         select new { b.OrderNo, b.Sequence })
                        .FirstOrDefaultAsync();
        return key == null ? null : $"{key.OrderNo}-{key.Sequence:D2}";
    }

    /// <summary>
    /// 用仓库出库快照覆盖批次头的投料信息区（原料类型 / 炉号 / 工厂牌号）。
    /// </summary>
    private static void ApplyHeadSourceFromWarehouse(
        ProductionBatch entity,
        (MaterialForm? MaterialForm, string? HeatNo, string? PlantGrade)? head)
    {
        if (!head.HasValue)
            return;
        entity.SourceMaterialType = head.Value.MaterialForm;
        entity.SourceHeatNo = head.Value.HeatNo;
        entity.SourcePlantGrade = head.Value.PlantGrade;
    }

    /// <summary>
    /// 构建投料来源明细实体：按行类型反查来源对象并复制快照字段。
    /// 仓库投料行快照取自库存批次；原批次拆分行快照取自源批次的「投料信息」区字段
    /// （拆出来的料=源批次所领的那批料），批号取源生产批号。
    /// </summary>
    private async Task<List<ProductionBatchInventory>> BuildSourceInventoryItemsAsync(int productionBatchId, List<SourceBatchItemRequest>? items)
    {
        var result = new List<ProductionBatchInventory>();
        if (items == null || items.Count == 0)
            return result;

        // 仓库投料行：反查库存批次（含仓库名）
        var ibIds = items.Where(i => i.SourceType == BatchInputType.Warehouse && i.InventoryBatchId.HasValue)
            .Select(i => i.InventoryBatchId!.Value).Distinct().ToList();
        var ibs = await _context.InventoryBatches
            .Where(ib => ibIds.Contains(ib.Id))
            .Include(ib => ib.Warehouse)
            .ToDictionaryAsync(ib => ib.Id);

        // 原批次拆分行：反查源生产批次
        var srcBatchIds = items.Where(i => i.SourceType == BatchInputType.SplitFromNumber && i.SourceProductionBatchId.HasValue)
            .Select(i => i.SourceProductionBatchId!.Value).Distinct().ToList();
        var srcBatches = await _context.ProductionBatches
            .Where(b => srcBatchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id);

        // 对外加工投料行：反查既有「对外料投产」出库记录（含台账批次，只引用不扣减/不新建）
        var entRecordIds = items.Where(i => i.SourceType == BatchInputType.EntrustedProcessing && i.EntrustedOutboundRecordId.HasValue)
            .Select(i => i.EntrustedOutboundRecordId!.Value).Distinct().ToList();
        var entRecords = await _context.EntrustedOutboundRecords
            .Where(r => entRecordIds.Contains(r.Id))
            .Include(r => r.EntrustedInventoryBatch)
            .ToDictionaryAsync(r => r.Id);

        foreach (var src in items)
        {
            if (src.SourceType == BatchInputType.SplitFromNumber)
            {
                srcBatches.TryGetValue(src.SourceProductionBatchId ?? 0, out var sb);
                result.Add(new ProductionBatchInventory
                {
                    ProductionBatchId = productionBatchId,
                    SourceType = BatchInputType.SplitFromNumber,
                    InventoryBatchId = null,
                    SourceProductionBatchId = src.SourceProductionBatchId,
                    OutboundRecordId = null,
                    InputQuantity = src.InputQuantity,
                    InputWeight = src.InputWeight,
                    // 源批次的「投料信息」区字段
                    SnapshotInventoryBatchNo = sb?.ProductionBatchNo,
                    SnapshotHeatNo = sb?.SourceHeatNo,
                    SnapshotPlantGrade = sb?.SourcePlantGrade,
                    SnapshotSpecification = sb?.SourceSpecification,
                    // 2026-11-16 阶段 6：快照改三维；拆分来源只有物料形态，质量等级/来源不可判留空
                    SnapshotMaterialForm = sb?.SourceMaterialType?.ToString(),
                    SnapshotQualityStatus = null,
                    SnapshotSourceName = sb?.SourceName,
                    SnapshotWarehouseName = null
                });
            }
            else if (src.SourceType == BatchInputType.EntrustedProcessing)
            {
                entRecords.TryGetValue(src.EntrustedOutboundRecordId ?? 0, out var rec);
                if (rec == null || rec.EntrustedInventoryBatch == null)
                    throw new BusinessException($"对外加工出库记录不存在 (Id={src.EntrustedOutboundRecordId})");
                var eb = rec.EntrustedInventoryBatch;

                // 两段式：领料量与出库记录一致（整笔一对一），此处只反引、不扣减、不新建出库记录
                result.Add(new ProductionBatchInventory
                {
                    ProductionBatchId = productionBatchId,
                    SourceType = BatchInputType.EntrustedProcessing,
                    InventoryBatchId = null,
                    SourceProductionBatchId = null,
                    OutboundRecordId = null,
                    EntrustedInventoryBatchId = eb.Id,
                    EntrustedInventoryBatch = eb,
                    EntrustedOutboundRecordId = rec.Id,
                    EntrustedOutboundRecord = rec,
                    InputQuantity = rec.OutboundQuantity,
                    InputWeight = rec.OutboundWeight,
                    SnapshotInventoryBatchNo = eb.EntrustedBatchNo,
                    SnapshotHeatNo = null,
                    SnapshotPlantGrade = eb.PlantGrade,
                    SnapshotSpecification = eb.Specification,
                    SnapshotMaterialForm = eb.MaterialForm.ToString(),
                    SnapshotQualityStatus = null,
                    SnapshotSourceName = eb.CustomerName,
                    // 对外加工来料不属内部仓库，固定标注「对外加工库-来料区」，避免明细「仓库」列空白
                    SnapshotWarehouseName = "对外加工库-来料区"
                });
            }
            else
            {
                ibs.TryGetValue(src.InventoryBatchId ?? 0, out var ib);
                result.Add(new ProductionBatchInventory
                {
                    ProductionBatchId = productionBatchId,
                    SourceType = BatchInputType.Warehouse,
                    InventoryBatchId = src.InventoryBatchId,
                    SourceProductionBatchId = null,
                    OutboundRecordId = src.OutboundRecordId,
                    InputQuantity = src.InputQuantity,
                    InputWeight = src.InputWeight,
                    SnapshotInventoryBatchNo = ib?.InventoryBatchNo,
                    SnapshotHeatNo = ib?.HeatNo,
                    SnapshotPlantGrade = ib?.PlantGrade,
                    SnapshotSpecification = ib?.Specification,
                    // 2026-11-16 阶段 6：快照改三维（直接取库存批三维）
                    SnapshotMaterialForm = ib?.MaterialForm.ToString(),
                    SnapshotQualityStatus = ib?.QualityStatus?.ToString(),
                    SnapshotSourceName = ib?.SourceName,
                    SnapshotWarehouseName = ib?.Warehouse?.Name
                });
            }
        }
        return result;
    }

    private static ProductionBatchDetailDto ToDetailDto(ProductionBatch entity)
    {
        return new ProductionBatchDetailDto
        {
            Id = entity.Id,
            ProductionBatchNo = entity.ProductionBatchNo,
            Status = entity.Status,
            TagNo = entity.TagNo,
            OpeningDate = entity.OpeningDate,
            ProductionType = EnumHelper.TryParse<MES.Core.Enums.ProductionType>(entity.ProductionType),
            ManufacturingItem = entity.ManufacturingItem,
            ProductionRatio = entity.ProductionRatio,
            IsForceCompleted = entity.IsForceCompleted,
            Remark3 = entity.Remark3,
            Remark2 = entity.Remark2,
            CurrentExecDate = entity.CurrentExecDate,
            CurrentGroupName = entity.CurrentGroupName,
            CurrentSectionName = entity.CurrentSectionName,
            CurrentEquipmentName = entity.CurrentEquipmentName,
            CurrentOutsource = entity.CurrentOutsource,
            CurrentSectionCompleted = entity.CurrentSectionCompleted,
            CurrentSpec = entity.CurrentSpec,
            NextSectionName = entity.NextSectionName,
            CorrespondingSpec = entity.CorrespondingSpec,
            NextProcess = entity.NextProcess,
            RemainingWorkDays = entity.RemainingWorkDays,
            TotalWorkDays = entity.TotalWorkDays,
            Remark = entity.Remark,

            // 工单冗余
            WorkOrderNo = entity.WorkOrderNo,
            ProcessingOrderNo = entity.ProcessingOrderNo,
            SalesOrderNo = entity.SalesOrderNo,
            SignDate = entity.SignDate,
            Salesman = entity.Salesman,
            CustomerShortName = entity.CustomerShortName,
            DeliveryDate = entity.DeliveryDate,
            DelayPenalty = entity.DelayPenalty,
            MaterialName = entity.MaterialName,
            // ⚠️ 空串/非法值必须落 null，禁止 ?? default（非工单批次 SettlementMethod 本就为空，
            //    用 default 会让详情页把它显示成枚举首成员「过磅」，而批次表里其实是空）
            SettlementMethod = EnumHelper.TryParse<SettlementMethod>(entity.SettlementMethod),
            StandardCode = entity.StandardCode,
            DeliveryState = EnumHelper.TryParse<DeliveryState>(entity.DeliveryState),
            DeliveryStateAppendix = entity.DeliveryStateAppendix,
            ManufacturingStatus = EnumHelper.TryParse<DeliveryState>(entity.ManufacturingStatus),
            ManufacturingStatusAppendix = entity.ManufacturingStatusAppendix,
            StandardGrade = entity.StandardGrade,
            PlantGrade = entity.PlantGrade,
            Specification = entity.Specification,
            OuterDiameterNegative = entity.OuterDiameterNegative,
            OuterDiameterPositive = entity.OuterDiameterPositive,
            WallThicknessNegative = entity.WallThicknessNegative,
            WallThicknessPositive = entity.WallThicknessPositive,
            LengthStatus = EnumHelper.TryParse<LengthStatus>(entity.LengthStatus),
            MinLength = entity.MinLength,
            MaxLength = entity.MaxLength,
            TotalQuantity = entity.TotalQuantity,
            TotalMeters = entity.TotalMeters,
            TotalWeight = entity.TotalWeight,
            ProductUnitWeight = entity.ProductUnitWeight,
            TotalItemCount = entity.TotalItemCount,
            ItemDetails = entity.ItemDetails,
            TechnicalRequirements = entity.TechnicalRequirements,

            // 技术要求快照（工单技术要求卡）
            SurfaceQuality = entity.SurfaceQuality,
            LengthDeviation = entity.LengthDeviation,
            Straightness = entity.Straightness,
            Ovality = entity.Ovality,
            Roughness = entity.Roughness,
            PipeCap = entity.PipeCap,
            PmiInspection = entity.PmiInspection,
            SurfaceInspection = entity.SurfaceInspection,
            Endoscopy = entity.Endoscopy,
            HydrostaticTest = entity.HydrostaticTest,
            UnderwaterPressure = entity.UnderwaterPressure,
            EddyCurrent = entity.EddyCurrent,
            UltrasonicTest = entity.UltrasonicTest,
            PortColoring = entity.PortColoring,
            PrintingContent = entity.PrintingContent,
            ColorMarkRequirement = entity.ColorMarkRequirement,
            OtherRequirement = entity.OtherRequirement,

            // 仓库冗余
            SourceInventoryBatchNo = entity.SourceInventoryBatchNo,
            SourceMaterialType = entity.SourceMaterialType,
            SourceName = entity.SourceName,
            SourceHeatNo = entity.SourceHeatNo,
            SourcePlantGrade = entity.SourcePlantGrade,
            SourceSpecification = entity.SourceSpecification,
            SourceLengthStatus = EnumHelper.TryParse<MES.Core.Enums.LengthStatus>(entity.SourceLengthStatus),
            SourceUnitWeight = entity.SourceUnitWeight,
            InputQuantity = entity.InputQuantity,
            InputWeight = entity.InputWeight,
            InputType = entity.InputType,
            SourceRemark = entity.SourceRemark,
            SourceProductionNo = entity.SourceProductionNo,
            CurrentValidQty = entity.CurrentValidQty,
            CurrentValidWeight = entity.CurrentValidWeight,
            TheoreticalOutputQty = entity.TheoreticalOutputQty,
            TheoreticalOutputWeight = entity.TheoreticalOutputWeight,
            TheoreticalUnitWeight = entity.TheoreticalUnitWeight,
            RealtimeTheoreticalOutputQty = entity.RealtimeTheoreticalOutputQty,
            RealtimeTheoreticalOutputWeight = entity.RealtimeTheoreticalOutputWeight,
            RealtimeTheoreticalDefectQty = entity.RealtimeTheoreticalDefectQty,
            RealtimeTheoreticalDefectWeight = entity.RealtimeTheoreticalDefectWeight,
            // 强制完成：人控短路，支数均衡/是否存疑一律视为「正常」
            QuantityBalance = entity.IsForceCompleted ? BatchQuantityBalanceStatus.Normal : entity.QuantityBalance,

            // 定尺跟踪
            CutRequirement = entity.CutRequirement,
            CutExecution = entity.CutExecution,
            ProcessInspectionDefectQty = entity.ProcessInspectionDefectQty,
            CutQuantity = entity.CutQuantity,
            UncutRemainderRemark = entity.UncutRemainderRemark,
            CutDoubt = entity.IsForceCompleted ? CutDoubtType.Normal : entity.CutDoubt,

            // 审计
            CreatedTime = entity.CreatedTime,
            CreatedBy = entity.CreatedBy,
            UpdatedTime = entity.UpdatedTime,
            UpdatedBy = entity.UpdatedBy,

            RowVersion = entity.RowVersion,

            ProcessGroups = entity.ProcessGroups?.Select(ToGroupDto).ToList() ?? new(),

            SourceItems = entity.ProductionBatchInventories?.OrderBy(pbi => pbi.Id).Select(pbi => new SourceBatchItemDto
            {
                SourceType = pbi.SourceType,
                InventoryBatchId = pbi.InventoryBatchId,
                SourceProductionBatchId = pbi.SourceProductionBatchId,
                EntrustedInventoryBatchId = pbi.EntrustedInventoryBatchId,
                EntrustedOutboundRecordId = pbi.EntrustedOutboundRecordId,
                OutboundRecordId = pbi.OutboundRecordId,
                // 优先读创建/编辑时复制的快照字段；历史数据快照为空时兜底回退实时 JOIN
                InventoryBatchNo = !string.IsNullOrEmpty(pbi.SnapshotInventoryBatchNo) ? pbi.SnapshotInventoryBatchNo : pbi.InventoryBatch?.InventoryBatchNo ?? "",
                HeatNo = !string.IsNullOrEmpty(pbi.SnapshotHeatNo) ? pbi.SnapshotHeatNo : pbi.InventoryBatch?.HeatNo,
                PlantGrade = !string.IsNullOrEmpty(pbi.SnapshotPlantGrade) ? pbi.SnapshotPlantGrade : pbi.InventoryBatch?.PlantGrade,
                Specification = !string.IsNullOrEmpty(pbi.SnapshotSpecification) ? pbi.SnapshotSpecification : pbi.InventoryBatch?.Specification,
                // 2026-11-16 阶段 6：优先读物料形态快照（历史数据快照为空时回退实时 JOIN）
                MaterialType = EnumHelper.TryParse<MaterialForm>(
                    !string.IsNullOrEmpty(pbi.SnapshotMaterialForm) ? pbi.SnapshotMaterialForm : pbi.InventoryBatch?.MaterialForm.ToString()),
                SourceName = !string.IsNullOrEmpty(pbi.SnapshotSourceName) ? pbi.SnapshotSourceName : pbi.InventoryBatch?.SourceName,
                WarehouseName = !string.IsNullOrEmpty(pbi.SnapshotWarehouseName) ? pbi.SnapshotWarehouseName : pbi.InventoryBatch?.Warehouse?.Name ?? "",
                InputQuantity = pbi.InputQuantity,
                InputWeight = pbi.InputWeight
            }).ToList() ?? new()
        };
    }

    private static ProcessGroupDto ToGroupDto(ProcessGroup entity)
    {
        return new ProcessGroupDto
        {
            Id = entity.Id,
            ProductionBatchId = entity.ProductionBatchId,
            SequenceNumber = entity.SequenceNumber,
            ProcessName = entity.ProcessName,
            ManufacturingSpec = entity.ManufacturingSpec,
            OuterDiameterTolerance = entity.OuterDiameterTolerance,
            WallThicknessTolerance = entity.WallThicknessTolerance,
            ManufacturingLength = entity.ManufacturingLength,
            CuttingTreatment = entity.CuttingTreatment,
            InnerDieSpec = entity.InnerDieSpec,
            HeatTreatmentTemp = entity.HeatTreatmentTemp,
            HeatTreatmentSoak = entity.HeatTreatmentSoak,
            Remark = entity.Remark,
            ColdRolling = entity.ColdRolling,
            OilPipeCut = entity.OilPipeCut,
            Degrease = entity.Degrease,
            EmulsionWash = entity.EmulsionWash,
            UltrasonicWash = entity.UltrasonicWash,
            ClothPolish = entity.ClothPolish,
            BrightAnnealing = entity.BrightAnnealing,
            Solution = entity.Solution,
            Straighten = entity.Straighten,
            CutToLength = entity.CutToLength,
            ThicknessMeasure = entity.ThicknessMeasure,
            Pickle = entity.Pickle,
            OuterPolish = entity.OuterPolish,
            InnerPolish = entity.InnerPolish,
            InnerGrinding = entity.InnerGrinding,
            OuterSpotGrinding = entity.OuterSpotGrinding,
            SandBlasting = entity.SandBlasting,
            ShotBlasting = entity.ShotBlasting,
            Inspection = entity.Inspection,
            WeldingHead = entity.WeldingHead,
            Welding = entity.Welding,
            Lubrication = entity.Lubrication,
            Packing = entity.Packing,
            Warehouse = entity.Warehouse,
            Extra1 = entity.Extra1,
            Extra2 = entity.Extra2,
            // 6 个库内自定义工段（2026-09-27 提升为一等工段）
            ColdDraw = entity.ColdDraw,
            EndCutting = entity.EndCutting,
            InspectionSpare1 = entity.InspectionSpare1,
            InspectionSpare2 = entity.InspectionSpare2,
            Chamfering = entity.Chamfering,
            OtherDeformation = entity.OtherDeformation,
            PMIInspection = entity.PMIInspection,
            Endoscopy = entity.Endoscopy,
            HydrostaticPressure = entity.HydrostaticPressure,
            UnderwaterPneumatic = entity.UnderwaterPneumatic,
            EddyCurrent = entity.EddyCurrent,
            Ultrasonic = entity.Ultrasonic,
            PortColoring = entity.PortColoring,
            CreatedTime = entity.CreatedTime,
            CreatedBy = entity.CreatedBy
        };
    }

    /// <summary>
    /// 生产模式数值验证：至少1个工段有值、同组不重复、组内序号从 1 连续、断切倍率须为 ≥1 的整数
    /// </summary>
    /// <remarks>
    /// 2026-10-16：取消「跨生产模式全局不重复 / 全局从1开始连续」，序号改为**纯组内顺序**
    /// （各生产模式可各自从 1 开始，仅要求同一组内不撞号）。
    /// 2026-11-01：补「组内序号 1..N 连续」——最大号必须等于组内非空工段数（跳号会让执行序号与显示错位）。
    /// </remarks>
    /// <summary>
    /// 构建「生产模式 Key → 主工段 SectionKey」映射（仅启用生产模式）。
    /// 供批次新建/编辑时校验各生产模式行是否包含其配置的主工段。
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> GetProcessMainSectionMapAsync()
    {
        var processes = await _processDefService.GetEnabledProcessesAsync();
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (processes == null) return map;
        foreach (var p in processes)
        {
            if (string.IsNullOrEmpty(p.MainSection)) continue;
            if (!string.IsNullOrEmpty(p.ProcessKey))
                map[p.ProcessKey] = p.MainSection;
            // 兼容配置显示名（2026-12-29 起批次生产模式存显示名，如「成检」「拉机」）
            if (!string.IsNullOrWhiteSpace(p.ProcessName))
                map[p.ProcessName.Trim()] = p.MainSection;
        }
        return map;
    }

    private static void ValidateProcessGroupValues(
        List<CreateProcessGroupRequest> processGroups,
        IReadOnlyDictionary<string, string>? processNameMap = null,
        IReadOnlyDictionary<string, string>? mainSectionMap = null)
    {
        var nameSpecCombos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < processGroups.Count; i++)
        {
            var pg = processGroups[i];
            // 键 = 工段 SectionKey，值 = 组内执行序号；既服务于「组内不重复」，也用于「主工段必填」判定
            var sectionValues = new Dictionary<string, int?>(StringComparer.Ordinal)
            {
                [SectionKeys.ColdRolling] = pg.ColdRolling,
                [SectionKeys.OilPipeCut] = pg.OilPipeCut,
                [SectionKeys.Degrease] = pg.Degrease,
                [SectionKeys.EmulsionWash] = pg.EmulsionWash,
                [SectionKeys.UltrasonicWash] = pg.UltrasonicWash,
                [SectionKeys.ClothPolish] = pg.ClothPolish,
                [SectionKeys.BrightAnnealing] = pg.BrightAnnealing,
                [SectionKeys.Solution] = pg.Solution,
                [SectionKeys.Straighten] = pg.Straighten,
                [SectionKeys.CutToLength] = pg.CutToLength,
                [SectionKeys.ThicknessMeasure] = pg.ThicknessMeasure,
                [SectionKeys.Pickle] = pg.Pickle,
                [SectionKeys.OuterPolish] = pg.OuterPolish,
                [SectionKeys.InnerPolish] = pg.InnerPolish,
                [SectionKeys.InnerGrinding] = pg.InnerGrinding,
                [SectionKeys.OuterSpotGrinding] = pg.OuterSpotGrinding,
                [SectionKeys.SandBlasting] = pg.SandBlasting,
                [SectionKeys.ShotBlasting] = pg.ShotBlasting,
                [SectionKeys.Inspection] = pg.Inspection,
                [SectionKeys.WeldingHead] = pg.WeldingHead,
                [SectionKeys.Welding] = pg.Welding,
                [SectionKeys.Lubrication] = pg.Lubrication,
                [SectionKeys.Packing] = pg.Packing,
                [SectionKeys.Warehouse] = pg.Warehouse,
                [SectionKeys.Extra1] = pg.Extra1,
                [SectionKeys.Extra2] = pg.Extra2,
                [SectionKeys.ColdDraw] = pg.ColdDraw,
                [SectionKeys.EndCutting] = pg.EndCutting,
                [SectionKeys.InspectionSpare1] = pg.InspectionSpare1,
                [SectionKeys.InspectionSpare2] = pg.InspectionSpare2,
                [SectionKeys.Chamfering] = pg.Chamfering,
                [SectionKeys.OtherDeformation] = pg.OtherDeformation,
                // 检验项与工段共用同一序号空间，同参与「组内不重复」校验
                [SectionKeys.PMIInspection] = pg.PMIInspection,
                [SectionKeys.Endoscopy] = pg.Endoscopy,
                [SectionKeys.HydrostaticPressure] = pg.HydrostaticPressure,
                [SectionKeys.UnderwaterPneumatic] = pg.UnderwaterPneumatic,
                [SectionKeys.EddyCurrent] = pg.EddyCurrent,
                [SectionKeys.Ultrasonic] = pg.Ultrasonic,
                [SectionKeys.PortColoring] = pg.PortColoring
            };
            var nonNullValues = sectionValues.Values.Where(v => v.HasValue).Select(v => v!.Value).ToList();

            if (nonNullValues.Count == 0)
                throw new BusinessException($"生产模式第{i + 1}行：至少需要1个工段有值");

            // 「包装入库」与「普通入库」互斥（2026-11-15）：同一生产模式只能二选一。
            // 包装入库的数据源 = 成品包装记录；普通入库 = 仓库入库记录，两者同填会让末站判定与入库口径打架。
            if (pg.Packing.HasValue && pg.Warehouse.HasValue)
                throw new BusinessException($"生产模式第{i + 1}行：「包装入库」与「普通入库」只能二选一，不能同时填写");

            if (nonNullValues.Distinct().Count() != nonNullValues.Count)
                throw new BusinessException($"生产模式第{i + 1}行：工段数值不能重复");

            // 组内序号必须从 1 开始连续编号（最大号 == 非空计数），防止出现 1/3/4/5 这类跳号
            if (nonNullValues.Max() != nonNullValues.Count)
                throw new BusinessException($"生产模式第{i + 1}行：工段序号必须从 1 开始连续编号（当前填写 {nonNullValues.Count} 个工段，最大序号为 {nonNullValues.Max()}）");

            // 「入库」工位必须是该生产模式的最后一个工段，且必须位于批次的最后一个生产模式
            // （2026-11-03：批次完成以入库为信号，中间入库会让后续工位无法判定是否已生产完）
            if (pg.Warehouse.HasValue)
            {
                if (pg.Warehouse.Value != nonNullValues.Max())
                    throw new BusinessException($"生产模式第{i + 1}行：「{SectionDefs.Warehouse}」工位必须是该生产模式的最后一个工段");

                if (i != processGroups.Count - 1)
                    throw new BusinessException($"生产模式第{i + 1}行：「{SectionDefs.Warehouse}」工位只能出现在批次的最后一个生产模式中");
            }

            // 拉机（IsColdDraw=1）首工段必须是「冷拔」，不允许错填「冷轧」
            if (IsSameProcessMode(pg.ProcessName, ProcessKeys.ColdDraw, processNameMap) && pg.ColdRolling.HasValue)
                throw new BusinessException($"生产模式第{i + 1}行：生产模式「{ProcessDisplayText(ProcessKeys.ColdDraw, processNameMap)}」不允许填写「{SectionDefs.ColdRolling}」工段，应改为「{SectionDefs.ColdDraw}」");

            ValidateCuttingTreatment(pg.CuttingTreatment, pg.OilPipeCut, pg.CutToLength, $"生产模式第{i + 1}行：", pg.Remark);

            // 生产模式名称不为空时制造规格必填
            if (!string.IsNullOrWhiteSpace(pg.ProcessName) && string.IsNullOrWhiteSpace(pg.ManufacturingSpec))
                throw new BusinessException($"生产模式第{i + 1}行：生产模式名称「{ProcessDisplayText(pg.ProcessName, processNameMap)}」已填写，制造规格不能为空");

            // 生产模式名称+制造规格在批次内唯一
            if (!string.IsNullOrWhiteSpace(pg.ProcessName))
            {
                var comboKey = $"{pg.ProcessName}|{pg.ManufacturingSpec ?? ""}";
                if (!nameSpecCombos.Add(comboKey))
                    throw new BusinessException($"生产模式第{i + 1}行：生产模式名称「{ProcessDisplayText(pg.ProcessName, processNameMap)}」+制造规格「{pg.ManufacturingSpec ?? ""}」组合已在其他生产模式中存在");
            }

            // 主工段必填（2026-12-02）：生产模式已配置主工段时，该行必须包含主工段，
            // 否则「在产节点待量」无法判定该生产模式是否待产（配置层已有 MainSection 映射）。
            if (!string.IsNullOrWhiteSpace(pg.ProcessName)
                && mainSectionMap != null
                && mainSectionMap.TryGetValue(pg.ProcessName, out var mainSectionKey)
                && !string.IsNullOrWhiteSpace(mainSectionKey)
                && (!sectionValues.TryGetValue(mainSectionKey, out var mainSectionSeq) || !mainSectionSeq.HasValue))
            {
                throw new BusinessException($"生产模式第{i + 1}行：生产模式「{ProcessDisplayText(pg.ProcessName, processNameMap)}」必须包含主工段「{SectionKeys.ToChinese(mainSectionKey) ?? mainSectionKey}」");
            }
        }
    }

    /// <summary>
    /// 断切倍率单行校验：只允许 ≥1、最多 1 位小数的数（空 = 1）；
    /// 只有「断切」或「定尺」工段才涉及断切倍率，有其中一个时必须填写；
    /// 断切倍率为小数时，该生产模式「备注」必填（记录不对称断切等说明）。
    /// </summary>
    private static void ValidateCuttingTreatment(decimal? cuttingTreatment, int? oilPipeCut, int? cutToLength, string rowLabel, string? remark = null)
    {
        if (cuttingTreatment is < 1)
            throw new BusinessException($"{rowLabel}断切倍率必须为 ≥1 的数（最多 1 位小数）");

        if (cuttingTreatment.HasValue && decimal.Round(cuttingTreatment.Value, 1) != cuttingTreatment.Value)
            throw new BusinessException($"{rowLabel}断切倍率最多只能有 1 位小数");

        if ((oilPipeCut.HasValue || cutToLength.HasValue) && !cuttingTreatment.HasValue)
            throw new BusinessException($"{rowLabel}已填写「{SectionDefs.OilPipeCut}」或「{SectionDefs.CutToLength}」工段，断切倍率不能为空");

        if (cuttingTreatment.HasValue
            && decimal.Truncate(cuttingTreatment.Value) != cuttingTreatment.Value
            && string.IsNullOrWhiteSpace(remark))
            throw new BusinessException($"{rowLabel}断切倍率为小数时，备注不能为空");
    }

    /// <summary>清理确认令牌：汇总待删生产模式与各类关联记录 ID（排序后 SHA256），防确认期间数据变化</summary>
    private static string BuildCleanupToken(
        IEnumerable<int> groupIds, IEnumerable<int> productionRecordIds, IEnumerable<int> outsourceIds,
        IEnumerable<int> outsourceRecoveryIds, IEnumerable<int> inspectionIds, IEnumerable<int> patrolIds,
        IEnumerable<int> feedbackIds, IEnumerable<int> weighingIds)
    {
        static string Ids(IEnumerable<int> ids) => string.Join(",", ids.OrderBy(x => x));
        var raw = $"pg:{Ids(groupIds)}|pr:{Ids(productionRecordIds)}|os:{Ids(outsourceIds)}|or:{Ids(outsourceRecoveryIds)}|qi:{Ids(inspectionIds)}|pt:{Ids(patrolIds)}|fb:{Ids(feedbackIds)}|bw:{Ids(weighingIds)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    #region 状态校验

    /// <summary>批次状态流转验证</summary>
    private static bool CanTransitionTo(BatchStatus current, BatchStatus target)
    {
        if (current == target) return true;
        return current switch
        {
            // 未产支持直接强制完成（人工跳过全部工段）
            BatchStatus.None => target is BatchStatus.InProgress or BatchStatus.Completed,
            BatchStatus.InProgress => target is BatchStatus.InFinalInspection or BatchStatus.Suspended or BatchStatus.Completed,
            BatchStatus.InFinalInspection => target is BatchStatus.Completed or BatchStatus.Suspended,
            BatchStatus.Suspended => target is BatchStatus.InProgress or BatchStatus.InFinalInspection or BatchStatus.Completed,
            BatchStatus.Completed => target is BatchStatus.InProgress,
            _ => false
        };
    }

    #endregion
}
