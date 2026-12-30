using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Order;
using MES.Data.Entities.WorkOrder;
using MES.Services.Helpers;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace MES.Services.WorkOrder;

/// <summary>
/// 工单执行状况服务（只读查询 + 手动刷新）
/// </summary>
public class WorkOrderExecutionService : IWorkOrderExecutionService
{
    private readonly AppDbContext _context;
    private readonly ILogger<WorkOrderExecutionService> _logger;
    private readonly IConfigParameterService _configService;
    private readonly IProcessCycleDefaultService _processCycleDefaultService;
    private readonly IDailyOutputEstimateService _dailyOutputService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();
    private readonly IMemoryCache _cache;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IInspectionBoardQueryService _finalInspectionService;
    private readonly IProcessDefinitionService _processDefinitionService;

    public WorkOrderExecutionService(AppDbContext context, ILogger<WorkOrderExecutionService> logger,
        IConfigParameterService configService,
        IProcessCycleDefaultService processCycleDefaultService,
        IDailyOutputEstimateService dailyOutputService,
        IMemoryCache cache,
        IServiceScopeFactory serviceScopeFactory,
        IInspectionBoardQueryService finalInspectionService,
        IProcessDefinitionService processDefinitionService)
    {
        _context = context;
        _finalInspectionService = finalInspectionService;
        _logger = logger;
        _configService = configService;
        _processCycleDefaultService = processCycleDefaultService;
        _dailyOutputService = dailyOutputService;
        _cache = cache;
        _serviceScopeFactory = serviceScopeFactory;
        _processDefinitionService = processDefinitionService;
    }

    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        if (!_configMaps.TryGetValue(category, out var map))
        {
            map = await _configService.GetConfigMapAsync(category);
            _configMaps[category] = map;
        }
        return map.GetValueOrDefault(key, defaultValue);
    }

    public async Task<PagedResult<WorkOrderExecutionSummaryDto>> GetPagedAsync(QueryParams query, DateTime? signDateFrom = null, DateTime? signDateTo = null, DateTime? deliveryDateStart = null, DateTime? deliveryDateEnd = null)
    {
        var q = _context.Set<WorkOrderExecutionSummary>().AsQueryable();
        // 批七十一 三字段（标准牌号/交态附录/壁厚类型）读模型无列，统一回查源 WorkOrder（Option B：零迁移、恒实时）
        var workOrders = _context.Set<WoEntity>().AsNoTracking();
        // 订单执行阶段（「订单阶段」列）：按订单号关联订单读模型，与工单级 ScheduleStage 并列（2026-12-07）
        var orderSummaries = _context.OrderListSummaries.AsNoTracking();

        // 签订日期范围筛选
        if (signDateFrom.HasValue)
            q = q.Where(x => x.SignDate >= signDateFrom.Value);
        if (signDateTo.HasValue)
            q = q.Where(x => x.SignDate < signDateTo.Value.AddDays(1));

        // 交货日期范围筛选
        if (deliveryDateStart.HasValue)
            q = q.Where(x => x.DeliveryDate >= deliveryDateStart.Value);
        if (deliveryDateEnd.HasValue)
            q = q.Where(x => x.DeliveryDate < deliveryDateEnd.Value.AddDays(1));

        // 关键字搜索（匹配工单号/订单号/业务员/客户/规格等）
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            q = q.Where(x =>
                x.WorkOrderNo.Contains(kw) ||
                x.SalesOrderNo.Contains(kw) ||
                x.Salesman.Contains(kw) ||
                x.CustomerShortName.Contains(kw) ||
                x.SettlementMethod.Contains(kw) ||
                x.MaterialName.Contains(kw) ||
                x.DeliveryState.Contains(kw) ||
                x.LengthStatus.Contains(kw) ||
                x.PlantGrade.Contains(kw) ||
                x.Specification.Contains(kw) ||
                (x.UrgencyLevel != null && x.UrgencyLevel.Contains(kw)) ||
                (x.RawMaterialLockRemark != null && x.RawMaterialLockRemark.Contains(kw)) ||
                (x.ProductionAttentionProcess != null && x.ProductionAttentionProcess.Contains(kw)) ||
                (x.CurrentProcess != null && x.CurrentProcess.Contains(kw)) ||
                (x.NextProcess != null && x.NextProcess.Contains(kw)) ||
                (x.AdjustmentRemark != null && x.AdjustmentRemark.Contains(kw)) ||
                (x.ProductionFlowProperty != null && x.ProductionFlowProperty.Contains(kw)) ||
                (x.MaterialPlanProportion != null && x.MaterialPlanProportion.Contains(kw)) ||
                // 批七十一 三字段中的两个字符串字段：读模型无列，回查源 WorkOrder
                workOrders.Where(w => w.Id == x.WorkOrderId && (
                    (w.StandardGrade != null && w.StandardGrade.Contains(kw)) ||
                    (w.DeliveryStateAppendix != null && w.DeliveryStateAppendix.Contains(kw)))).Any());
        }

        // 排序
        q = q.ApplyFilters(query.Filters);

        // 批七十一 三字段（读模型无列，通用反射筛选覆盖不到）→ 关联子查询筛选
        q = ApplyWorkOrderFieldFilters(q, workOrders, query.Filters);

        // G3 计算列（计划/可投/缺失总重、用投料核查）为 DTO 计算属性，通用反射筛选覆盖不到，单独表达式筛选
        q = ApplyComputedFilters(q, query.Filters);

        // 「订单阶段」为跨表计算列，通用筛选/计算筛选均覆盖不到，单独按订单读模型筛选
        q = ApplyOrderScheduleStageFilter(q, orderSummaries, query.Filters);

        q = ApplySorting(q, workOrders, orderSummaries, query.SortBy, query.IsDescending);

        var totalCount = await q.CountAsync();
        var items = await q
            .Skip((query.PageIndex - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(e => new WorkOrderExecutionSummaryDto
            {
                Id = e.Id,
                WorkOrderId = e.WorkOrderId,
                WorkOrderNo = e.WorkOrderNo,
                LastRefreshTime = e.LastRefreshTime,

                // Group 1
                Salesman = e.Salesman,
                CustomerShortName = e.CustomerShortName,
                SignDate = e.SignDate,
                DeliveryDate = e.DeliveryDate,
                DelayPenalty = e.DelayPenalty,
                SettlementMethod = string.IsNullOrEmpty(e.SettlementMethod) ? default : Enum.Parse<SettlementMethod>(e.SettlementMethod),
                SalesOrderNo = e.SalesOrderNo,
                MaterialName = e.MaterialName,
                DeliveryState = string.IsNullOrEmpty(e.DeliveryState) ? default : Enum.Parse<DeliveryState>(e.DeliveryState),
                // 批七十一 三字段：读模型无列，回查源 WorkOrder（Option B：关联子查询，零迁移、恒实时）
                DeliveryStateAppendix = workOrders.Where(w => w.Id == e.WorkOrderId).Select(w => w.DeliveryStateAppendix).FirstOrDefault(),
                StandardGrade = workOrders.Where(w => w.Id == e.WorkOrderId).Select(w => w.StandardGrade).FirstOrDefault(),
                PlantGrade = e.PlantGrade,
                Specification = e.Specification,
                LengthStatus = string.IsNullOrEmpty(e.LengthStatus) ? default : Enum.Parse<LengthStatus>(e.LengthStatus),
                WallThicknessType = workOrders.Where(w => w.Id == e.WorkOrderId).Select(w => w.WallThicknessType).FirstOrDefault(),
                MinLength = e.MinLength,
                MaxLength = e.MaxLength,
                TotalItemCount = e.TotalItemCount,
                TotalQuantity = e.TotalQuantity,
                TotalMeters = e.TotalMeters,
                TotalWeight = e.TotalWeight,

                // Group 3
                MaterialPlanStatus = (MaterialPlanStatus)e.MaterialPlanStatus,
                MaterialPlanRate = e.MaterialPlanRate,
                ActualMaterialPlanRate = e.ActualMaterialPlanRate,
                ProductionPlanRate = e.ProductionPlanRate,
                PurchasePlanRate = e.PurchasePlanRate,
                EstimatedInputStatus = (MaterialPlanStatus)e.EstimatedInputStatus,
                MaterialPlanExecutionStatus = e.MaterialPlanExecutionStatus,
                MaterialPlanProportion = e.MaterialPlanProportion,
                TheoreticalCutoffDate = e.TheoreticalCutoffDate,
                CutoffArrivalDate = e.CutoffArrivalDate,

                // G4~G8: 5 种用料计划执行状况
                PiercingPlanWeight = e.PiercingPlanWeight,
                PiercingSubOutWeight = e.PiercingSubOutWeight,
                PiercingSubStatus = e.PiercingSubStatus,
                PiercingActualOrderWeight = e.PiercingActualOrderWeight,
                PiercingActualMaterialPlanRate = e.PiercingActualMaterialPlanRate,
                PiercingActualOrderQuantity = e.PiercingActualOrderQuantity,
                PiercingSubInWeight = e.PiercingSubInWeight,
                PiercingSubPendingWeight = e.PiercingSubPendingWeight,
                PiercingReturnStatus = e.PiercingReturnStatus,
                PiercingOutWeight = e.PiercingOutWeight,
                PiercingPendingOutWeight = e.PiercingPendingOutWeight,
                PiercingNonPickOutWeight = e.PiercingNonPickOutWeight,
                PiercingOutStatus = e.PiercingOutStatus,
                PiercingOutSelfUnopenedWeight = e.PiercingOutSelfUnopenedWeight,
                PiercingOutOtherUnopenedWeight = e.PiercingOutOtherUnopenedWeight,
                PiercingOutSelfUsedWeight = e.PiercingOutSelfUsedWeight,
                PiercingOutOtherUsedWeight = e.PiercingOutOtherUsedWeight,
                PiercingSubMfgRawWeight = e.PiercingSubMfgRawWeight,
                SemiPlanWeight = e.SemiPlanWeight,
                SemiOrderWeight = e.SemiOrderWeight,
                SemiOrderStatus = e.SemiOrderStatus,
                SemiActualOrderWeight = e.SemiActualOrderWeight,
                SemiActualMaterialPlanRate = e.SemiActualMaterialPlanRate,
                SemiActualOrderQuantity = e.SemiActualOrderQuantity,
                SemiInWeight = e.SemiInWeight,
                SemiPendingWeight = e.SemiPendingWeight,
                SemiInStatus = e.SemiInStatus,
                SemiOutWeight = e.SemiOutWeight,
                SemiPendingOutWeight = e.SemiPendingOutWeight,
                SemiNonPickOutWeight = e.SemiNonPickOutWeight,
                SemiOutStatus = e.SemiOutStatus,
                SemiOutSelfUnopenedWeight = e.SemiOutSelfUnopenedWeight,
                SemiOutOtherUnopenedWeight = e.SemiOutOtherUnopenedWeight,
                SemiOutSelfUsedWeight = e.SemiOutSelfUsedWeight,
                SemiOutOtherUsedWeight = e.SemiOutOtherUsedWeight,
                SemiSubMfgRawWeight = e.SemiSubMfgRawWeight,
                FinishPlanWeight = e.FinishPlanWeight,
                FinishOrderWeight = e.FinishOrderWeight,
                FinishOrderStatus = e.FinishOrderStatus,
                FinishActualOrderWeight = e.FinishActualOrderWeight,
                FinishActualMaterialPlanRate = e.FinishActualMaterialPlanRate,
                FinishActualOrderQuantity = e.FinishActualOrderQuantity,
                FinishInWeight = e.FinishInWeight,
                FinishPendingWeight = e.FinishPendingWeight,
                FinishInStatus = e.FinishInStatus,
                FinishOutWeight = e.FinishOutWeight,
                FinishPendingOutWeight = e.FinishPendingOutWeight,
                FinishNonPickOutWeight = e.FinishNonPickOutWeight,
                FinishOutStatus = e.FinishOutStatus,
                FinishOutSelfUnopenedWeight = e.FinishOutSelfUnopenedWeight,
                FinishOutOtherUnopenedWeight = e.FinishOutOtherUnopenedWeight,
                FinishOutSelfUsedWeight = e.FinishOutSelfUsedWeight,
                FinishOutOtherUsedWeight = e.FinishOutOtherUsedWeight,
                FinishSubMfgRawWeight = e.FinishSubMfgRawWeight,
                InventoryOutUnopenedWeight = e.InventoryOutUnopenedWeight,
                InventoryOutSelfUsedWeight = e.InventoryOutSelfUsedWeight,
                InventoryOutUnopenedQuantity = e.InventoryOutUnopenedQuantity,
                InventoryOutSelfUsedQuantity = e.InventoryOutSelfUsedQuantity,
                SplitInputWeight = e.SplitInputWeight,
                SplitInputQuantity = e.SplitInputQuantity,
                // G4 估算用料基数（2026-12-30 起落库）
                UnpurchasedWeight = e.UnpurchasedWeight,
                UnpurchasedMaterialPlanRate = e.UnpurchasedMaterialPlanRate,
                PurchasedPendingMaterialPlanRate = e.PurchasedPendingMaterialPlanRate,
                // Group 15 次品总量
                ProcessInspectionDefectQty = e.ProcessInspectionDefectQty,
                FinalInspectionDefectQty = e.FinalInspectionDefectQty,
                ConvertedFinishedDefectQty = e.ConvertedFinishedDefectQty,
                ConvertedFinishedDefectWeight = e.ConvertedFinishedDefectWeight,

                // Group 12
                FlowOutputRatio = e.FlowOutputRatio,
                FlowStatus = e.FlowStatus,
                FlowTotalBatchCount = e.FlowTotalBatchCount,
                FlowIncompleteBatchCount = e.FlowIncompleteBatchCount,
                FlowMaxRemainingWorkDays = e.FlowMaxRemainingWorkDays,

                // Group 15
                WarehousingStartDate = e.WarehousingStartDate,
                WarehousingEndDate = e.WarehousingEndDate,
                WarehousingTotalQty = e.WarehousingTotalQty,
                WarehousingTotalWeight = e.WarehousingTotalWeight,
                WoWarehousingStatus = e.WoWarehousingStatus,
                OrderWarehousingStatus = e.OrderWarehousingStatus,
                EffectiveInboundRatio = e.EffectiveInboundRatio,
                CriticalInboundRatio = e.CriticalInboundRatio,
                CriticalInboundStartDate = e.CriticalInboundStartDate,
                CriticalInboundEndDate = e.CriticalInboundEndDate,
                CriticalInboundQty = e.CriticalInboundQty,
                CriticalInboundWeight = e.CriticalInboundWeight,
                CriticalExemptTransferRatio = e.CriticalExemptTransferRatio,
                CriticalExemptTransferStartDate = e.CriticalExemptTransferStartDate,
                CriticalExemptTransferEndDate = e.CriticalExemptTransferEndDate,
                CriticalExemptTransferQty = e.CriticalExemptTransferQty,
                CriticalExemptTransferWeight = e.CriticalExemptTransferWeight,
                OrderInboundRatio = e.OrderInboundRatio,
                OrderInboundStartDate = e.OrderInboundStartDate,
                OrderInboundEndDate = e.OrderInboundEndDate,
                OrderInboundQty = e.OrderInboundQty,
                OrderInboundWeight = e.OrderInboundWeight,
                OrderExemptTransferRatio = e.OrderExemptTransferRatio,
                OrderExemptTransferStartDate = e.OrderExemptTransferStartDate,
                OrderExemptTransferEndDate = e.OrderExemptTransferEndDate,
                OrderExemptTransferQty = e.OrderExemptTransferQty,
                OrderExemptTransferWeight = e.OrderExemptTransferWeight,
                OrderScheduleStage = orderSummaries
                    .Where(s => s.OrderNumber == e.SalesOrderNo)
                    .Select(s => (int?)s.ScheduleStage)
                    .FirstOrDefault(),
                ScheduleStage = e.ScheduleStage,
                TotalRemainingWorkDays = e.TotalRemainingWorkDays,
                CapacityWorkDays = e.CapacityWorkDays,
                UrgencyLevel = e.UrgencyLevel,
                EstimatedProcessCompletionDate = e.EstimatedProcessCompletionDate,
                DaysDiffFromDelivery = e.DaysDiffFromDelivery,
                RawMaterialLockRemark = e.RawMaterialLockRemark,

                // Group 11
                InputStartDate = e.InputStartDate,
                InputEndDate = e.InputEndDate,
                TotalBatchCount = e.TotalBatchCount,
                InputQuantity = e.InputQuantity,
                InputWeight = e.InputWeight,
                TheoreticalOutputQty = e.TheoreticalOutputQty,
                PreLossOutputQty = e.PreLossOutputQty,
                TheoreticalOutputWeight = e.TheoreticalOutputWeight,
                InputOutputRatio = e.InputOutputRatio,
                InputStatus = e.InputStatus,

                // Group 13
                ValidBatchCount = e.ValidBatchCount,
                ValidInputQuantity = e.ValidInputQuantity,
                ValidInputWeight = e.ValidInputWeight,
                ValidOutputQty = e.ValidOutputQty,
                RealtimePreLossOutputQty = e.RealtimePreLossOutputQty,
                ValidOutputWeight = e.ValidOutputWeight,

                // Group 18: 在产节点待量（16 个生产模式；表达式树内必须三元，不能用 ?.）
                RoughTubeProcessing = e.PendingSections == null ? null : e.PendingSections.RoughTubeProcessing,
                InProcessRepair = e.PendingSections == null ? null : e.PendingSections.InProcessRepair,
                ColdRoll110 = e.PendingSections == null ? null : e.PendingSections.ColdRoll110,
                ColdRoll90 = e.PendingSections == null ? null : e.PendingSections.ColdRoll90,
                ColdRoll60 = e.PendingSections == null ? null : e.PendingSections.ColdRoll60,
                ColdRoll50 = e.PendingSections == null ? null : e.PendingSections.ColdRoll50,
                ColdRoll30 = e.PendingSections == null ? null : e.PendingSections.ColdRoll30,
                ColdRoll20 = e.PendingSections == null ? null : e.PendingSections.ColdRoll20,
                LD50 = e.PendingSections == null ? null : e.PendingSections.LD50,
                ThreeRollColdRoll = e.PendingSections == null ? null : e.PendingSections.ThreeRollColdRoll,
                LD15 = e.PendingSections == null ? null : e.PendingSections.LD15,
                ColdDraw = e.PendingSections == null ? null : e.PendingSections.ColdDraw,
                PipeBending = e.PendingSections == null ? null : e.PendingSections.PipeBending,
                PipeCorrugating = e.PendingSections == null ? null : e.PendingSections.PipeCorrugating,
                PipeFinning = e.PendingSections == null ? null : e.PendingSections.PipeFinning,
                AdditionalFinalInspection = e.PendingSections == null ? null : e.PendingSections.AdditionalFinalInspection,
                CurrentProcess = e.CurrentProcess,
                NextProcess = e.NextProcess,
                ProductionAttentionProcess = e.ProductionAttentionProcess,
                MaxBatchRemainingWorkDays = e.MaxBatchRemainingWorkDays,

                // Group 2
                IsUrging = e.IsUrging,
                IsBatchDelivery = e.IsBatchDelivery,
                IsPaused = e.IsPaused,
                IsForceCompleted = e.IsForceCompleted,
                AdjustmentRemark = e.AdjustmentRemark,
                ProductionFlowProperty = e.ProductionFlowProperty,

                // Group 19 委外制成品-生产侧
                SubProdMadeRatio = e.SubProdMadeRatio,
                SubProdStartDate = e.SubProdStartDate,
                SubProdRequireRecoveryDate = e.SubProdRequireRecoveryDate,
                SubProdRawQty = e.SubProdRawQty,
                SubProdRawWeight = e.SubProdRawWeight,
                SubProdTargetQty = e.SubProdTargetQty,
                SubProdTargetWeight = e.SubProdTargetWeight,
                SubProdRecoveryStatus = e.SubProdRecoveryStatus,
                SubProdRecoveryDeadline = e.SubProdRecoveryDeadline,
                SubProdRecoveredQty = e.SubProdRecoveredQty,
                SubProdRecoveredWeight = e.SubProdRecoveredWeight,

                // Group 20 委外制成品-检验侧
                SubInspMadeRatio = e.SubInspMadeRatio,
                SubInspStartDate = e.SubInspStartDate,
                SubInspRequireRecoveryDate = e.SubInspRequireRecoveryDate,
                SubInspRawQty = e.SubInspRawQty,
                SubInspRawWeight = e.SubInspRawWeight,
                SubInspTargetQty = e.SubInspTargetQty,
                SubInspTargetWeight = e.SubInspTargetWeight,
                SubInspRecoveryStatus = e.SubInspRecoveryStatus,
                SubInspRecoveryDeadline = e.SubInspRecoveryDeadline,
                SubInspRecoveredQty = e.SubInspRecoveredQty,
                SubInspRecoveredWeight = e.SubInspRecoveredWeight,
            })
            .ToListAsync();

        // 「订单工单分布」：仅显示列，分页后按本页涉及订单一次性分组回填（不做排序/筛选）
        await FillOrderWorkOrderDistributionAsync(items);

        return new PagedResult<WorkOrderExecutionSummaryDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<WorkOrderExecutionRefreshResultDto> RefreshAllAsync()
    {
        _logger.LogInformation("开始全量刷新工单执行状况汇总");

        // ===== 加载配置参数（替换硬编码常量） =====
        var warehouseConfig = await _configService.GetConfigMapAsync("WorkOrderWarehouseThreshold");
        var urgencyConfig = await _configService.GetConfigMapAsync("UrgencyThreshold");
        var processingDiscountConfig = await _configService.GetConfigMapAsync("ProcessingDiscount");
        var materialPlanStatusConfig = await _configService.GetConfigMapAsync("MaterialPlanStatus");

        // 交期排程天数与工艺周期兜底值同源于「周期-默认天数」单行配置（2026-11-04 自全局参数 WorkOrderDays 并入）
        var processCycleDefault = await _processCycleDefaultService.GetAsync();

        var completeRatio = warehouseConfig.GetValueOrDefault("CompleteRatio", 0.95m);
        var completeDeviation = warehouseConfig.GetValueOrDefault("CompleteDeviation", 100m);
        var completeOverRatio = warehouseConfig.GetValueOrDefault("CompleteOverRatio", 1.05m);
        var urgencyAPlus = urgencyConfig.GetValueOrDefault("APlus", 0m);
        var urgencyA = urgencyConfig.GetValueOrDefault("A", -5m);
        var urgencyB = urgencyConfig.GetValueOrDefault("B", -10m);
        var urgencyC = urgencyConfig.GetValueOrDefault("C", -17m);
        var groupDiscountRate = processingDiscountConfig.GetValueOrDefault("GroupDiscountRate", 0.025m);
        var supplySatisfiedRate = materialPlanStatusConfig.GetValueOrDefault("SupplySatisfiedRate", 100m);
        var fixedSatisfied = materialPlanStatusConfig.GetValueOrDefault("FixedSatisfied", 112m);
        var nonFixedSatisfied = materialPlanStatusConfig.GetValueOrDefault("NonFixedSatisfied", 112m);
        var defaultProcessCycle = processCycleDefault.DefaultProcessCycle;

        var planToleranceConfig = await _configService.GetConfigMapAsync("MaterialPlanTolerance");
        var externalLower = planToleranceConfig.GetValueOrDefault("ExternalLower", 0.97m);
        var externalUpper = planToleranceConfig.GetValueOrDefault("ExternalUpper", 1.03m);
        var warehouseLower = planToleranceConfig.GetValueOrDefault("WarehouseLower", 0.90m);
        var warehouseUpper = planToleranceConfig.GetValueOrDefault("WarehouseUpper", 1.50m);

        // 在产节点待量节点集：配置驱动（启用生产模式，含「成检」）
        var pendingNodeDefs = ProductionPendingNodeHelper.BuildNodeDefs(await _processDefinitionService.GetEnabledProcessesAsync());
        // 流程名归一映射（ProcessGroup.ProcessName / CurrentGroupName 混存英文 Key 与显示名）
        var processAliasMap = await _processDefinitionService.GetProcessKeyAliasMapAsync();

        var workOrders = await _context.WorkOrders
            .AsNoTracking()
            .Where(wo => wo.Status != Core.Enums.WorkOrderStatus.NotGenerated)
            .ToListAsync();

        if (workOrders.Count == 0)
        {
            _logger.LogInformation("没有需要刷新的工单");
            return new WorkOrderExecutionRefreshResultDto { TotalWorkOrders = 0, RefreshedCount = 0 };
        }

        var workOrderIds = workOrders.Select(wo => wo.Id).ToHashSet();
        var workOrderNos = workOrders.Select(wo => wo.WorkOrderNo).ToHashSet();

        // 批量加载关联的批次数据（批次通过 WorkOrderNo 关联工单）
        // 防御过滤：对外加工批次（ProductionType=ExternalProcessing）本厂代工、不属工单执行读模型
        var batches = await _context.ProductionBatches
            .AsNoTracking()
            .Include(b => b.ProcessGroups)
            .Where(b => workOrderNos.Contains(b.WorkOrderNo)
                     && (b.ProductionType == null || b.ProductionType != ProductionTypeKeys.ExternalProcessing))
            .ToListAsync();

        // 按 WorkOrderNo 分组（OrdinalIgnoreCase 防止 SQL 大小写不敏感与内存查找不一致）
        var batchesByWo = batches
            .GroupBy(b => b.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 批次侧链内批次（投料来源=委外制成品回收批）→ 不参与工单流转比，避免与委外制成比重复计量
        var chainInnerBatchIds = await LoadChainInnerBatchIdsAsync(workOrderNos);

        // 构建客户名称字典（直接从 SalesOrder 快照字段读取）
        var salesOrders = await _context.SalesOrders
            .AsNoTracking()
            .Where(so => workOrders.Select(w => w.SalesOrderNo).Contains(so.OrderNumber))
            .ToListAsync();

        var customerShortNameByWo = new Dictionary<int, string>();
        var customerSalesmanByWo = new Dictionary<int, string>();
        foreach (var wo in workOrders)
        {
            var so = salesOrders.FirstOrDefault(s => s.OrderNumber.Equals(wo.SalesOrderNo, StringComparison.OrdinalIgnoreCase));
            customerShortNameByWo[wo.Id] = so?.CustomerShortName ?? "";
            customerSalesmanByWo[wo.Id] = so?.Salesman ?? "";
        }

        // 批量加载采购订单（用于 Group 10 物料执行实时信息）
        var purchaseOrders = await _context.PurchaseOrders
            .AsNoTracking()
            .Where(po => po.SourceWorkOrderNo != null
                      && workOrderNos.Contains(po.SourceWorkOrderNo)
                      && po.Status != Core.Enums.PurchaseOrderStatus.Completed)
            .ToListAsync();

        // 批量加载委外回收明细（用于 Group 10 物料执行实时信息，与采购订单逻辑相同）
        var returnItems = await _context.SubcontractReturnItems
            .AsNoTracking()
            .Where(ri => ri.SourceWorkOrderNo != null
                      && workOrderNos.Contains(ri.SourceWorkOrderNo))
            .ToListAsync();

        var riByWoNo = returnItems
            .GroupBy(ri => ri.SourceWorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 加载全部采购订单（含已完成，用于 G5~G6 用料计划执行状况）
        var allPurchaseOrders = await _context.PurchaseOrders
            .AsNoTracking()
            .Where(po => po.SourceWorkOrderNo != null
                      && workOrderNos.Contains(po.SourceWorkOrderNo))
            .ToListAsync();
        var allPoByWoNo = allPurchaseOrders
            .GroupBy(po => po.SourceWorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 批量加载用料计划总览读模型（G3 字段已预计算，直接读取避免重算）
        var workOrderListSummaries = await _context.Set<WorkOrderListSummary>()
            .AsNoTracking()
            .Where(s => workOrderIds.Contains(s.WorkOrderId))
            .ToListAsync();
        var execSummaryByWoId = workOrderListSummaries.ToDictionary(s => s.WorkOrderId);

        // ===== 批量加载 5 种用料计划（用于 G4~G8 用料计划执行状况） =====
        var piercingPlans = await _context.RoundBarPiercingPlans
            .AsNoTracking().Where(p => workOrderIds.Contains(p.WorkOrderId)).ToListAsync();
        var piercingByWoId = piercingPlans.GroupBy(p => p.WorkOrderId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var semiPlans = await _context.PurchaseSemiPlans
            .AsNoTracking().Where(p => workOrderIds.Contains(p.WorkOrderId)).ToListAsync();
        var semiByWoId = semiPlans.GroupBy(p => p.WorkOrderId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var finishPlans = await _context.PurchaseFinishedPlans
            .AsNoTracking().Where(p => workOrderIds.Contains(p.WorkOrderId)).ToListAsync();
        var finishByWoId = finishPlans.GroupBy(p => p.WorkOrderId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 批量加载仓库进库批次（G4~G6 截止到料日：SourceOrderNo 非空，经采购/委外来源单号映射回工单号）
        var arrivalDateByWoNo = await BuildArrivalDateByWorkOrderNoAsync(allPurchaseOrders, returnItems);

        // 批量加载 G4~G6 新增口径辅助聚合（仓库到料批出库量 / 出库三档）
        var g4g8Aux = await LoadG4G8AuxDataAsync(workOrderNos);

        // 批量加载 G7 库料使用（入方视角）与 G8 批号拆分投料
        // 按采购关联判定：来源入库批工单号 = 领用工单号（采购/委外单来源工单号）→ 本工单自有料，不计库料使用；与用料计划无关
        var invUsage = await LoadInventoryUsageDataAsync(workOrderNos);
        var splitInputByWoNo = await LoadSplitInputDataAsync(workOrderNos);

        // 批量加载成品检验数据（用于 Group 20 成检不合格，仅 "订单成品" 物料）
        // 通过 ProductionBatch 关联获取工单信息（避免实体冗余字段）
        var finalInspections = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Include(fi => fi.ProductionBatch)
            .Where(InspectionRecordFilters.Final)
            .Where(fi => (fi.ProductionBatch.ManufacturingItem == OrderMatch.Order || fi.ProductionBatch.ManufacturingItem == OrderMatch.Critical)
                      && fi.ProductionBatch.WorkOrderNo != null
                      && workOrderNos.Contains(fi.ProductionBatch.WorkOrderNo))
            .ToListAsync();
        var fiByWoNo = finalInspections
            .GroupBy(fi => fi.ProductionBatch.WorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 批量加载过程检验数据（用于 G15 次品总量「过程检侧」，仅订单成品物料批次，经批次关联工单）
        var processInspections = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Include(pi => pi.ProductionBatch)
            .Where(InspectionRecordFilters.Process)
            .Where(pi => (pi.ProductionBatch.ManufacturingItem == OrderMatch.Order || pi.ProductionBatch.ManufacturingItem == OrderMatch.Critical)
                      && pi.ProductionBatch.WorkOrderNo != null
                      && workOrderNos.Contains(pi.ProductionBatch.WorkOrderNo))
            .ToListAsync();
        var piByWoNo = processInspections
            .GroupBy(pi => pi.ProductionBatch.WorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 批量加载成品入库数据（InventoryBatch，用于 Group 15 成品入库）
        // 2026-11-16 阶段 6：库存批已无 MaterialType 列，订单成品 = 成品 + 合格
        // 2026-11-19 借料：生产统计一律按生产批次工单（A）归集；无生产批号（外购成品等）回落入库工单号。
        // 2026-11-20：「订单成品入库」只认订单成品区（FG）；外来成品待检区（EXTERNAL_FG）本质是原料来料，不计入。
        // 2026-12-06 免检转入：备料成品区（FG_STOCK）的批一律无归属工单，免检出库给目标工单后
        // 该成品属于目标工单（B），不得按源生产批工单（A）归集；其余来源保持生产批优先。
        var inventoryBatchRows = await (
            from ib in _context.InventoryBatches.AsNoTracking()
            join pb in _context.ProductionBatches.AsNoTracking()
                on ib.ProductionBatchNo equals pb.ProductionBatchNo into pbs
            from pb in pbs.DefaultIfEmpty()
            where ib.MaterialForm == MaterialForm.Finished
               && ib.QualityStatus == QualityStatus.Qualified
               && ib.Warehouse.Code == WarehouseCodes.FinishedGoods
               && (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                       ? ib.WorkOrderNo
                       : (pb.WorkOrderNo ?? ib.WorkOrderNo)) != null
               && workOrderNos.Contains((ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                       ? ib.WorkOrderNo
                       : (pb.WorkOrderNo ?? ib.WorkOrderNo))!)
            select new
            {
                Batch = ib,
                WorkOrderNo = (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                    ? ib.WorkOrderNo
                    : (pb.WorkOrderNo ?? ib.WorkOrderNo))!
            })
            .ToListAsync();
        var ibByWoNo = inventoryBatchRows
            .GroupBy(x => x.WorkOrderNo)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Batch).ToList(), StringComparer.OrdinalIgnoreCase);

        var now = DateTime.Now;
        var summaries = new List<WorkOrderExecutionSummary>();

        foreach (var wo in workOrders)
        {
            var woBatches = batchesByWo.TryGetValue(wo.WorkOrderNo, out var b) ? b : new List<ProductionBatch>();

            fiByWoNo.TryGetValue(wo.WorkOrderNo, out var woFiList);

            // G15 次品总量：过程检/成检次品聚合（仅订单成品批次）
            piByWoNo.TryGetValue(wo.WorkOrderNo, out var woPiList);

            var summary = ComputeSummary(wo, customerShortNameByWo.TryGetValue(wo.Id, out var csn) ? csn : "", customerSalesmanByWo.TryGetValue(wo.Id, out var sm) ? sm : "", woBatches, supplySatisfiedRate, fixedSatisfied, nonFixedSatisfied, woPiList, woFiList, pendingNodeDefs, chainInnerBatchIds, processAliasMap);

            // G3: 从用料计划总览读预计算值（避免重算 4 张原始计划表）
            if (execSummaryByWoId.TryGetValue(wo.Id, out var listSummary))
            {
                summary.MaterialPlanStatus = listSummary.MaterialPlanStatus;
                summary.MaterialPlanRate = listSummary.MaterialPlanRate;
                summary.ProcessCycle = listSummary.MaxStandardCycle;
                summary.MaterialPlanProportion = listSummary.MaterialPlanProportion;
                summary.TheoreticalCutoffDate = listSummary.TheoreticalCutoffDate;
            }

            // G4 估算口径：成品比按生产侧/外购侧拆分（与 ComputeWorkOrderRate 同一实现），供估算总比与被挪用折算使用
            summary.ProductionPlanRate = PlanRateCalculator.ComputeProductionPlanRate(
                wo,
                semiByWoId.TryGetValue(wo.Id, out var semiForRate) ? semiForRate : new List<PurchaseSemiPlan>(),
                piercingByWoId.TryGetValue(wo.Id, out var pierceForRate) ? pierceForRate : new List<RoundBarPiercingPlan>());
            summary.PurchasePlanRate = PlanRateCalculator.ComputePurchasePlanRate(
                wo, finishByWoId.TryGetValue(wo.Id, out var finishForRate) ? finishForRate : new List<PurchaseFinishedPlan>());

            // ========== G4~G8: 5 种用料计划执行状况 ==========

            var allPoList = allPoByWoNo.TryGetValue(wo.WorkOrderNo, out var apo) ? apo : new List<PurchaseOrder>();
            var allRiList = riByWoNo.TryGetValue(wo.WorkOrderNo, out var ari) ? ari : new List<SubcontractReturnItem>();
            // 2026-12-30：三档「计划量」仍来自用料计划；计划量之外的列一律按工单号直取采购/委外单据（脱离用料计划范围）
            var piercingRiList = allRiList.Where(ri => ri.MaterialCategory == MaterialForm.RoughTube).ToList();
            var semiPoList = allPoList.Where(po => po.MaterialCategory is MaterialForm.RoughTube or MaterialForm.SemiFinished).ToList();
            var finishPoList = allPoList.Where(po => po.MaterialCategory == MaterialForm.Finished).ToList();

            // G4: 圆棒穿孔（对外 ±3%）
            if (piercingByWoId.TryGetValue(wo.Id, out var piercingList))
            {
                summary.PiercingPlanWeight = piercingList.Sum(p => p.RequiredWeight);
            }

            // 强制完成的委外子项：委外量按实回收计（2026-11-10，与 G5/G6 采购量按实收计同口径），
            // 否则「委外量 − 回收量」会残留永不到货的缺口
            var piercingOrderWeight = piercingRiList
                .Sum(ri => ri.IsForceCompleted ? ri.ReturnedWeight : (ri.RequiredWeight ?? 0m));
            var piercingReturnWeight = piercingRiList.Sum(ri => ri.ReturnedWeight);
            summary.PiercingActualOrderQuantity = piercingRiList
                .Sum(ri => ri.IsForceCompleted ? ri.ReturnedQuantity : (ri.RequiredQuantity ?? 0));

            summary.PiercingSubOutWeight = piercingOrderWeight;
            summary.PiercingActualOrderWeight = piercingOrderWeight;
            summary.PiercingActualMaterialPlanRate = PurchasePlanRatioHelper.ComputeMergedMaterialPlanRate(
                BuildSubcontractRatioLines(piercingRiList), wo.LengthStatus, wo.TotalQuantity, wo.TotalWeight);
            summary.PiercingSubStatus = ComputePlanStatus(piercingOrderWeight, summary.PiercingPlanWeight, externalLower, externalUpper);

            summary.PiercingSubInWeight = piercingReturnWeight;
            // 已购-未到（2026-12-30 改残差）：按档 Max(0, 档实购量 − 档到货量)
            summary.PiercingSubPendingWeight = Math.Max(0m, piercingOrderWeight - piercingReturnWeight);
            summary.PiercingReturnStatus = piercingOrderWeight > 0
                ? ComputePlanStatus(piercingReturnWeight, piercingOrderWeight, externalLower, externalUpper, treatZeroActualAsPartial: true)
                : 0;

            // 出库量/出库三档：委外回收入库批（圆棒+委外）按入库批工单号归属
            var piercingOutWeight = g4g8Aux.GetOutWeight(wo.WorkOrderNo, 4);
            summary.PiercingOutWeight = piercingOutWeight;
            summary.PiercingPendingOutWeight = g4g8Aux.GetPendingOut(wo.WorkOrderNo, 4);
            summary.PiercingNonPickOutWeight = g4g8Aux.GetNonPickOut(wo.WorkOrderNo, 4);
            summary.PiercingOutStatus = piercingReturnWeight > 0
                ? ComputePlanStatus(piercingOutWeight, piercingReturnWeight, warehouseLower, warehouseUpper, treatZeroActualAsPartial: true)
                : 0;
            summary.PiercingOutSelfUnopenedWeight = g4g8Aux.GetSelfUnopened(wo.WorkOrderNo, 4);
            summary.PiercingOutOtherUnopenedWeight = g4g8Aux.GetOtherUnopened(wo.WorkOrderNo, 4);
            summary.PiercingOutSelfUsedWeight = g4g8Aux.GetSelfUsed(wo.WorkOrderNo, 4);
            summary.PiercingOutOtherUsedWeight = g4g8Aux.GetOtherUsed(wo.WorkOrderNo, 4);
            summary.PiercingSubMfgRawWeight = g4g8Aux.GetSubMfgRaw(wo.WorkOrderNo, 4);

            // G5: 荒管采购（对外 ±3%）
            if (semiByWoId.TryGetValue(wo.Id, out var semiList))
            {
                summary.SemiPlanWeight = semiList.Sum(p => p.RequiredWeight);
            }

            // 强制完成的采购单：采购量按实收计（视为「这单就这样」），否则「采购量 − 到货量」会残留永不到货的缺口
            var semiOrderWeight = semiPoList
                .Sum(po => po.IsForceCompleted ? po.ReceivedWeight : po.Weight);
            var semiInWeight = semiPoList.Sum(po => po.ReceivedWeight);
            summary.SemiActualOrderQuantity = semiPoList
                .Sum(po => po.IsForceCompleted ? po.ReceivedQuantity : po.Quantity);

            summary.SemiOrderWeight = semiOrderWeight;
            summary.SemiActualOrderWeight = semiOrderWeight;
            summary.SemiActualMaterialPlanRate = PurchasePlanRatioHelper.ComputeMergedMaterialPlanRate(
                BuildPurchaseRatioLines(semiPoList), wo.LengthStatus, wo.TotalQuantity, wo.TotalWeight);
            summary.SemiOrderStatus = ComputePlanStatus(semiOrderWeight, summary.SemiPlanWeight, externalLower, externalUpper);

            summary.SemiInWeight = semiInWeight;
            // 已购-未到（2026-12-30 改残差）：按档 Max(0, 档实购量 − 档到货量)
            summary.SemiPendingWeight = Math.Max(0m, semiOrderWeight - semiInWeight);
            summary.SemiInStatus = semiOrderWeight > 0
                ? ComputePlanStatus(semiInWeight, semiOrderWeight, externalLower, externalUpper, treatZeroActualAsPartial: true)
                : 0;

            // 出库量/出库三档：荒管采购入库批（圆棒/荒管+采购）按入库批工单号归属
            var semiOutWeight = g4g8Aux.GetOutWeight(wo.WorkOrderNo, 5);
            summary.SemiOutWeight = semiOutWeight;
            summary.SemiPendingOutWeight = g4g8Aux.GetPendingOut(wo.WorkOrderNo, 5);
            summary.SemiNonPickOutWeight = g4g8Aux.GetNonPickOut(wo.WorkOrderNo, 5);
            summary.SemiOutStatus = semiInWeight > 0
                ? ComputePlanStatus(semiOutWeight, semiInWeight, warehouseLower, warehouseUpper, treatZeroActualAsPartial: true)
                : 0;
            summary.SemiOutSelfUnopenedWeight = g4g8Aux.GetSelfUnopened(wo.WorkOrderNo, 5);
            summary.SemiOutOtherUnopenedWeight = g4g8Aux.GetOtherUnopened(wo.WorkOrderNo, 5);
            summary.SemiOutSelfUsedWeight = g4g8Aux.GetSelfUsed(wo.WorkOrderNo, 5);
            summary.SemiOutOtherUsedWeight = g4g8Aux.GetOtherUsed(wo.WorkOrderNo, 5);
            summary.SemiSubMfgRawWeight = g4g8Aux.GetSubMfgRaw(wo.WorkOrderNo, 5);

            // G6: 成品采购（对外 ±3%）
            if (finishByWoId.TryGetValue(wo.Id, out var finishList))
            {
                summary.FinishPlanWeight = finishList.Sum(p => p.RequiredWeight);
            }

            // 强制完成的采购单：采购量按实收计（同 G5 口径）
            var finishOrderWeight = finishPoList
                .Sum(po => po.IsForceCompleted ? po.ReceivedWeight : po.Weight);
            var finishInWeight = finishPoList.Sum(po => po.ReceivedWeight);
            summary.FinishActualOrderQuantity = finishPoList
                .Sum(po => po.IsForceCompleted ? po.ReceivedQuantity : po.Quantity);

            summary.FinishOrderWeight = finishOrderWeight;
            summary.FinishActualOrderWeight = finishOrderWeight;
            summary.FinishActualMaterialPlanRate = PurchasePlanRatioHelper.ComputeMergedMaterialPlanRate(
                BuildPurchaseRatioLines(finishPoList), wo.LengthStatus, wo.TotalQuantity, wo.TotalWeight);
            summary.FinishOrderStatus = ComputePlanStatus(finishOrderWeight, summary.FinishPlanWeight, externalLower, externalUpper);

            summary.FinishInWeight = finishInWeight;
            // 已购-未到（2026-12-30 改残差）：按档 Max(0, 档实购量 − 档到货量)
            summary.FinishPendingWeight = Math.Max(0m, finishOrderWeight - finishInWeight);
            summary.FinishInStatus = finishOrderWeight > 0
                ? ComputePlanStatus(finishInWeight, finishOrderWeight, externalLower, externalUpper, treatZeroActualAsPartial: true)
                : 0;

            // 出库量/出库三档：成品采购入库批（成品+采购）按入库批工单号归属
            var finishOutWeight = g4g8Aux.GetOutWeight(wo.WorkOrderNo, 6);
            summary.FinishOutWeight = finishOutWeight;
            summary.FinishPendingOutWeight = g4g8Aux.GetPendingOut(wo.WorkOrderNo, 6);
            summary.FinishNonPickOutWeight = g4g8Aux.GetNonPickOut(wo.WorkOrderNo, 6);
            summary.FinishOutStatus = finishInWeight > 0
                ? ComputePlanStatus(finishOutWeight, finishInWeight, warehouseLower, warehouseUpper, treatZeroActualAsPartial: true)
                : 0;
            summary.FinishOutSelfUnopenedWeight = g4g8Aux.GetSelfUnopened(wo.WorkOrderNo, 6);
            summary.FinishOutOtherUnopenedWeight = g4g8Aux.GetOtherUnopened(wo.WorkOrderNo, 6);
            summary.FinishOutSelfUsedWeight = g4g8Aux.GetSelfUsed(wo.WorkOrderNo, 6);
            summary.FinishOutOtherUsedWeight = g4g8Aux.GetOtherUsed(wo.WorkOrderNo, 6);
            summary.FinishSubMfgRawWeight = g4g8Aux.GetSubMfgRaw(wo.WorkOrderNo, 6);

            // G4「实购成品比」：三档实购单据合并连加（分子合并后再除工单总量，只 Round/Clamp 一次）
            var allRatioLines = BuildSubcontractRatioLines(piercingRiList)
                .Concat(BuildPurchaseRatioLines(semiPoList))
                .Concat(BuildPurchaseRatioLines(finishPoList))
                .ToList();
            summary.ActualMaterialPlanRate = PurchasePlanRatioHelper.ComputeMergedMaterialPlanRate(
                allRatioLines, wo.LengthStatus, wo.TotalQuantity, wo.TotalWeight);
            // G4 估算用料基数（2026-12-31：未购量 / 未购料成品比按计划口径；已购未投料成品比按三档实购基数）
            FillEstimateBaseColumns(summary, wo, allRatioLines);

            // G7: 库料使用（入方视角：本工单从仓库领用的料；按采购关联排除来源入库批属于本工单的部分）
            // 开卡支数按工艺卡制成倍数（ProductionRatio）折算；未开卡无工艺卡不折算
            summary.InventoryOutUnopenedWeight = invUsage.GetUnopened(wo.WorkOrderNo);
            summary.InventoryOutUnopenedQuantity = invUsage.GetUnopenedQuantity(wo.WorkOrderNo);
            summary.InventoryOutSelfUsedWeight = invUsage.GetSelfUsed(wo.WorkOrderNo);
            summary.InventoryOutSelfUsedQuantity = invUsage.GetSelfUsedQuantity(wo.WorkOrderNo);

            // G8: 批号拆分投料（源批次恒为「非工单」，只按使用方工单号归集；支数按工艺卡制成倍数折算）
            var splitAgg = splitInputByWoNo.TryGetValue(wo.WorkOrderNo, out var splitVal)
                ? splitVal : (Weight: 0m, Quantity: 0);
            summary.SplitInputWeight = splitAgg.Weight;
            summary.SplitInputQuantity = splitAgg.Quantity;

            // ========== 截止到料日：G4~G6 仓库到料（SourceOrderNo 关联进库批次最大入库日期）∪ 本工单生产领用出库日期 的最大值 ==========
            var arrivalDate = arrivalDateByWoNo.TryGetValue(wo.WorkOrderNo, out var arrD) ? (DateTime?)arrD : null;
            var outboundDate = invUsage.GetMaxOutboundDate(wo.WorkOrderNo);
            summary.CutoffArrivalDate = new DateTime?[] { arrivalDate, outboundDate }.Max();

            // ========== Group 18: 成品入库（订单成品/临界成品正规入库） ==========
            ibByWoNo.TryGetValue(wo.WorkOrderNo, out var woIbList);
            ComputeWarehousing(summary, wo, woIbList,
                completeRatio, completeDeviation, completeOverRatio);

            summary.LastRefreshTime = now;
            summaries.Add(summary);
        }

        // ProcessCycle 兜底：本工单无计划时取配置「周期-默认天数」（ProcessCycleDefaults.DefaultProcessCycle，真库 23 天；原主号级聚合已取消，改按工单号独立计算）
        foreach (var summary in summaries)
        {
            if (summary.ProcessCycle == 0)
                summary.ProcessCycle = defaultProcessCycle;
        }

        // ========== G19/G20: 委外制成品-生产侧/检验侧（按委外制成品单聚合） ==========
        // ⚠️ 须先于投料聚合（估算投料总比要用有效委外制成比）与执行关注判定（要用 SubProdRecoveryStatus）。
        var subcontractOutstandingByWoNo = await FillSubcontractFinishedOrderFieldsAsync(summaries);

        // 计算工单级投料量
        ComputeWorkOrderInputAggregation(
            summaries, workOrders, supplySatisfiedRate, fixedSatisfied, nonFixedSatisfied, externalLower);

        // 计算工单级/订单级入库状态
        ComputeWarehousingAggregation(summaries, workOrders);

        // ========== G16/G2: 先加载暂停与需求调整数据（须在工单关注之前，供「工单暂停」档判定） ==========
        var pausedIdList = await _context.Set<OrderDemandAdjustment>()
            .AsNoTracking()
            .Where(u => workOrderIds.Contains(u.WorkOrderId) && u.IsPaused)
            .Select(u => u.WorkOrderId)
            .ToListAsync();
        var pausedIds = pausedIdList.ToHashSet();
        var adjustments = await _context.Set<OrderDemandAdjustment>()
            .AsNoTracking()
            .Where(a => workOrderIds.Contains(a.WorkOrderId))
            .ToDictionaryAsync(a => a.WorkOrderId);
        foreach (var summary in summaries)
        {
            if (adjustments.TryGetValue(summary.WorkOrderId, out var adj))
            {
                summary.IsUrging = adj.IsUrging;
                summary.IsBatchDelivery = adj.IsBatchDelivery;
                summary.IsPaused = adj.IsPaused;
                summary.IsForceCompleted = adj.IsForceCompleted;
                summary.AdjustmentRemark = adj.AdjustmentRemark;
            }
        }

        // ========== G16: 计算执行关注（0=暂停/1=完成/2=原料锁定/3=生产执行/4=成品检验，均工单级） ==========
        // 档3/4 交集判定：批次侧「无活动批次」= 已结束；
        //   委外侧「无委外单 / 回收状态=完成或超额」= 已结束；两侧都结束 → 4，否则 → 3（无交集侧按单侧判定）。
        // ⚠️ 2026-11-26：原料锁定（2）前提追加「已投料比 < 100%」——工单流转比 + 有效委外制成比 + 免检转入工单比 ≥ 100% 即脱离原料锁定。
        // ⚠️ 2026-12-21：「未产(None)批次」纯粹只有「成检」生产模式 → 属成品检验，不计入生产活动；其余未产批次仍计入（见 IsActiveProductionBatch）。
        var producingByWo = batchesByWo.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.Any(b => IsActiveProductionBatch(b, processAliasMap)),
            StringComparer.OrdinalIgnoreCase);
        var rawMaterialLockInputRatio = await GetConfigAsync("ProductionThreshold", "RawMaterialLockInputRatio", 100m);
        foreach (var summary in summaries)
        {
            var hasProducingBatch = producingByWo.GetValueOrDefault(summary.WorkOrderNo);
            var subProdEnded = summary.SubProdRecoveryStatus is null
                or SubcontractOrderStatus.Completed or SubcontractOrderStatus.OverReceived;
            var effectiveInputRatio = summary.FlowOutputRatio
                + (ComputeEffectiveSubProdMadeRatio(summary) ?? 0m)
                + (summary.OrderExemptTransferRatio ?? 0m);
            summary.ScheduleStage = summary.IsPaused ? 0
                : summary.IsForceCompleted ? 1
                : summary.WoWarehousingStatus >= 2 ? 1
                : (summary.FlowStatus is 0 or 1 && effectiveInputRatio < rawMaterialLockInputRatio) ? 2
                : (!hasProducingBatch && subProdEnded) ? 4
                : 3;
        }

        // ========== 计算生产流转性（原主号级「任一工单催单/分批交货即整主号标记」已取消，改按工单自身标记） ==========
        foreach (var summary in summaries)
        {
            if (summary.IsPaused)
                summary.ProductionFlowProperty = ProductionFlowKeys.Paused;
            else if (summary.ScheduleStage == 3 || (summary.ScheduleStage == 2 && (summary.IsUrging || summary.IsBatchDelivery)))
                summary.ProductionFlowProperty = ProductionFlowKeys.Normal;
            else if (summary.ScheduleStage == 2)
                summary.ProductionFlowProperty = ProductionFlowKeys.Waiting;
            else if (summary.ScheduleStage == 4)
                // 档4 成品检验：有成检中批次为正常流程（非疑问），全完成则无关注
                summary.ProductionFlowProperty = summary.FlowIncompleteBatchCount == 0 ? ProductionFlowKeys.Skip : ProductionFlowKeys.Normal;
            else if (summary.ScheduleStage == 1)
                // 档1 工单完成：仍有未完成批次才是疑问
                summary.ProductionFlowProperty = summary.FlowIncompleteBatchCount == 0 ? ProductionFlowKeys.Skip : ProductionFlowKeys.Doubt;
            else
                summary.ProductionFlowProperty = null;
        }

        // ========== G16: 计算剩余总工量 & 计划性（原主号级聚合已取消，改按工单号独立计算） ==========
        // 加载日产估算配置
        var dailyEstimates = await _dailyOutputService.GetAllAsync();
        // 加载工作日历（2026-12-09：预计完成日按工作日推进，休息日不计工期）
        var workCalendar = await WorkCalendarMap.LoadAsync(_context);

        // 批次有效产出 = Σ(现有效原料重量 × (1 - 有效生产模式数 × 2.5%))
        // ⚠️ 2026-11-26：拆两口径——
        //   已生产产出(produced) = Completed ∪ InFinalInspection（进入成检即生产完成）→ 用于「生产产能」扣减
        //   已放行产出(released) = 仅 Completed（入库放行）→ 用于「检验产能」扣减（未放行量含外购复检）
        decimal CalcBatchEffectiveOutput(ProductionBatch batch)
        {
            var inputWeight = batch.CurrentValidWeight ?? 0m;
            var effectiveGroups = batch.ProcessGroups?.Count(pg => HasAnySection(pg, processAliasMap)) ?? 0;
            var discount = 1.0m - effectiveGroups * groupDiscountRate;
            if (discount < 0) discount = 0;
            return Math.Round(inputWeight * discount, 3);
        }

        var outputCandidateBatches = batchesByWo.Values
            .SelectMany(b => b)
            .Where(b => !IsExternalOrStockBatch(b)
                     && (b.ManufacturingItem == OrderMatch.Order || b.ManufacturingItem == OrderMatch.Critical))
            .ToList();

        var producedOutputByWoNo = outputCandidateBatches
            .Where(b => b.Status == BatchStatus.Completed || b.Status == BatchStatus.InFinalInspection)
            .GroupBy(b => b.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => Math.Round(g.Sum(CalcBatchEffectiveOutput), 3), StringComparer.OrdinalIgnoreCase);

        var releasedOutputByWoNo = outputCandidateBatches
            .Where(b => b.Status == BatchStatus.Completed)
            .GroupBy(b => b.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => Math.Round(g.Sum(CalcBatchEffectiveOutput), 3), StringComparer.OrdinalIgnoreCase);

        foreach (var summary in summaries)
        {
            if (summary.ScheduleStage == 1)
            {
                summary.TotalRemainingWorkDays = null;
                summary.CapacityWorkDays = null;
                summary.UrgencyLevel = null;
                continue;
            }

            // 原料锁定固定时间（档2）：4 类口径（无计划/纯生产/纯外购/混合），产检产能另由 CapacityWorkDays 取瓶颈值
            var finishPlansForLock = finishByWoId.TryGetValue(summary.WorkOrderId, out var fpl) ? fpl : null;
            // 原料最晚到货日 = 圆棒穿孔/荒管采购计划各行 RequiredDate 最晚值（档2 纯生产/混合的原料等待天数）
            var latestRawArrivalForLock = ComputeLatestRawArrivalDate(
                piercingByWoId.TryGetValue(summary.WorkOrderId, out var rawPiercing) ? rawPiercing : null,
                semiByWoId.TryGetValue(summary.WorkOrderId, out var rawSemi) ? rawSemi : null);

            // 暂停（档0）按「前态档」（档2/3/4 之一）取值：暂停只冻结推进、不换取值算法
            var timeStage = summary.ScheduleStage == 0
                ? ComputePrePauseStage(summary, producingByWo.GetValueOrDefault(summary.WorkOrderNo), rawMaterialLockInputRatio)
                : summary.ScheduleStage;

            // 工艺剩余总工量（本工单值）：TotalRemainingWorkDays 显示口径保持「自然日等待 + 生产日」直加（页面列不变）
            // 2026-12-09 工作日历：拆出 ETA 起点（自然日等待锚点）与固定生产日数，预计完成日按工作日推进
            DateTime etaAnchor;
            int fixedProductionDays;
            switch (timeStage)
            {
                case 2:
                    var lockDays = ComputeInputLockDays(summary, finishPlansForLock, latestRawArrivalForLock, defaultProcessCycle, DateTime.Today);
                    summary.TotalRemainingWorkDays = lockDays.Total;
                    etaAnchor = DateTime.Today.AddDays(lockDays.WaitDays);
                    fixedProductionDays = lockDays.ProductionDays;
                    break;
                case 3:
                {
                    // 厂内工艺天数按工作日推进；委外要求回收日按自然日锚定 → 两者取较晚者
                    var flowMax = summary.FlowMaxRemainingWorkDays;
                    var subRemain = ComputeSubcontractRecoveryRemainDays(summary);
                    summary.TotalRemainingWorkDays = Math.Max(flowMax, subRemain);
                    var flowEta = workCalendar.AddWorkDays(DateTime.Today, flowMax);
                    var subEta = DateTime.Today.AddDays(subRemain);
                    etaAnchor = flowEta >= subEta ? flowEta : subEta;
                    fixedProductionDays = 0;
                    break;
                }
                case 4:
                    summary.TotalRemainingWorkDays = summary.FlowMaxRemainingWorkDays;   // 成品检验：按剩余检验+包装工段标准天数累加
                    etaAnchor = DateTime.Today;
                    fixedProductionDays = summary.FlowMaxRemainingWorkDays;
                    break;
                default:
                    summary.TotalRemainingWorkDays = null;
                    etaAnchor = DateTime.Today;
                    fixedProductionDays = 0;
                    break;
            }

            // 产检工量 = max(生产产能, 检验产能)（生产与检验为并行资源取瓶颈；纯外购生产产能为0→自然退化为检验产能）
            //   生产产能 = Ceiling(max(0, 总重 − 成品采购 − 已生产产出 − 委外未回量)/生产日产)  外购不生产→排除；已生产=Completed∪成检中
            //   检验产能 = Ceiling(max(0, 总重 − 已放行产出)/成检日产)            外购需复检→含入；已放行=仅Completed
            //   成检日产复用生产日产（按外径查同一张日产估算表）
            //   档0 暂停按其前态档（2/3/4）；档2/3/4 产检取大（档4 生产已完，生产产能自然为0）
            // （2026-11-10 起用料计划不再含「库存使用 / 库料改制」，故不再扣减库存出库重量）
            if (summary.TotalRemainingWorkDays.HasValue && summary.TotalWeight > 0)
            {
                var producedOutput = producedOutputByWoNo.TryGetValue(summary.WorkOrderNo, out var po) ? po : 0m;
                var releasedOutput = releasedOutputByWoNo.TryGetValue(summary.WorkOrderNo, out var ro) ? ro : 0m;
                // 委外未回量不占本厂生产产能（类同外购）；回厂后由「委外成检」批次经 producedOutput 扣减，故此处只扣未回部分
                var subcontractOutstanding = subcontractOutstandingByWoNo.TryGetValue(summary.WorkOrderNo, out var so) ? so : 0m;
                var produceWeight = summary.TotalWeight - summary.FinishPlanWeight - producedOutput - subcontractOutstanding;
                var inspectWeight = summary.TotalWeight - releasedOutput;
                if (produceWeight <= 0 && inspectWeight <= 0)
                {
                    summary.CapacityWorkDays = 0;
                }
                else
                {
                    // 日产档匹配：取 MinOuterDiameter ≤ 本规格外径的最高档；
                    // 规格无法解析或外径低于全部档时回落「最小外径档」（即把最小档桶向下延伸，避免产能被静默丢弃致 ETA 偏早）
                    var od = ParseOuterDiameter(summary.Specification);
                    var match = dailyEstimates
                        .Where(e => od.HasValue && e.MinOuterDiameter <= od.Value)
                        .OrderByDescending(e => e.MinOuterDiameter)
                        .FirstOrDefault()
                        ?? dailyEstimates.OrderBy(e => e.MinOuterDiameter).FirstOrDefault();
                    if (match != null && match.DailyOutputTons > 0)
                    {
                        var produceDays = produceWeight > 0
                            ? (int)Math.Ceiling(produceWeight / 1000m / match.DailyOutputTons)
                            : 0;
                        var inspectDays = inspectWeight > 0
                            ? (int)Math.Ceiling(inspectWeight / 1000m / match.DailyOutputTons)
                            : 0;
                        summary.CapacityWorkDays = (timeStage is 2 or 3 or 4)
                            ? Math.Max(produceDays, inspectDays)
                            : produceDays;
                    }
                }
            }

            // 预计完成日 = ETA 起点（自然日等待锚点）→ 按工作日推进「固定生产日 + 产检工量」
            //   ⚠️ 2026-12-09 工作日历：原「今日 + 总工量（自然日直加）」改为按工作日折算；TotalRemainingWorkDays 显示口径不变
            //   委外待回收（Sent/PartialReturned）已并入档3的「要求回收日−今日」，不再单独叠加委外拖期
            var eta = workCalendar.AddWorkDays(etaAnchor, fixedProductionDays + (summary.CapacityWorkDays ?? 0));
            summary.EstimatedProcessCompletionDate = eta;
            summary.DaysDiffFromDelivery = (eta.Date - summary.DeliveryDate.Date).Days;

            // 计划性（紧迫度）：按 ETA 与交期的自然日差判定（与旧口径等价：旧 = 今日 + 总工量 − 交期）
            var diff = summary.DaysDiffFromDelivery;
            summary.UrgencyLevel = diff > urgencyAPlus ? UrgencyLevelKeys.APlusUrgent
                : diff > urgencyA ? UrgencyLevelKeys.AUrgent
                : diff > urgencyB ? UrgencyLevelKeys.BOrder
                : diff > urgencyC ? UrgencyLevelKeys.CSlow
                : UrgencyLevelKeys.DSlow;

            // 暂停工单 → UrgencyLevel 覆盖为"E停"
            if (pausedIds.Contains(summary.WorkOrderId))
                summary.UrgencyLevel = UrgencyLevelKeys.EPaused;
        }

        // ========== G16: 原锁类型（仅 ScheduleStage=2 原料锁定时计算，工单级判定） ==========
        // 说明：原料锁定阶段（档2）的判定前提即 FlowStatus∈{0,1}（未投料/部分），故不再重复判断流转状态；
        //       仅按「工单投料状态 + 估算用料状态」区分三类锁定原因
        //       （2026-11-13 判据由「用料计划状态」改为「估算用料状态」）。
        // ⚠️ 2026-11-13：「生产返整补足」已随返整概念删除，投料满足时一律为「质量补料」。
        foreach (var summary in summaries)
        {
            summary.RawMaterialLockRemark = summary.ScheduleStage != 2
                ? null
                : BuildRawMaterialLockRemark(summary.InputStatus, summary.EstimatedInputStatus);
        }

        // 批量 Upsert
        var existingRecords = await _context.Set<WorkOrderExecutionSummary>().ToListAsync();

        var existingByWoId = existingRecords.ToDictionary(e => e.WorkOrderId);

        foreach (var summary in summaries)
        {
            if (existingByWoId.TryGetValue(summary.WorkOrderId, out var existing))
            {
                // 更新已有记录
                CopySummaryToExisting(summary, existing);
                _context.Entry(existing).State = EntityState.Modified;
            }
            else
            {
                // 新增
                _context.Set<WorkOrderExecutionSummary>().Add(summary);
            }
        }

        // 删除不再需要的记录（工单已取消或删除的）
        var toDelete = existingRecords.Where(e => !workOrderIds.Contains(e.WorkOrderId)).ToList();
        if (toDelete.Count > 0)
        {
            _context.Set<WorkOrderExecutionSummary>().RemoveRange(toDelete);
        }

        await _context.SaveChangesAsync();

        // 同步刷新订单列表读模型（ScheduleStage/UrgencyLevel/EstimatedCompletionDate 已更新）
        // 说明：全量刷新同样会改变工单档位/紧急性/预计完成时间，若不联动刷新，订单页读模型将停留在旧值
        using (var scope = _serviceScopeFactory.CreateScope())
        {
            var orderService = scope.ServiceProvider.GetRequiredService<IOrderService>();
            var orderIds = salesOrders.Select(so => so.Id).ToList();
            foreach (var orderId in orderIds)
            {
                await orderService.RefreshByOrderIdAsync(orderId);
            }
        }

        _logger.LogInformation("工单执行状况刷新完成: 共{Count}条", summaries.Count);

        return new WorkOrderExecutionRefreshResultDto
        {
            TotalWorkOrders = workOrders.Count,
            RefreshedCount = summaries.Count
        };
    }

    public async Task RefreshByWorkOrderNosAsync(List<string> workOrderNos)
    {
        if (workOrderNos == null || workOrderNos.Count == 0) return;

        _logger.LogInformation("开始增量刷新工单执行状况: {Count} 个工单", workOrderNos.Count);

        // ===== 加载配置参数 =====
        var warehouseConfig = await _configService.GetConfigMapAsync("WorkOrderWarehouseThreshold");
        var urgencyConfig = await _configService.GetConfigMapAsync("UrgencyThreshold");
        var processingDiscountConfig = await _configService.GetConfigMapAsync("ProcessingDiscount");
        var materialPlanStatusConfig = await _configService.GetConfigMapAsync("MaterialPlanStatus");
        // 交期排程天数与工艺周期兜底值同源于「周期-默认天数」单行配置（2026-11-04 自全局参数 WorkOrderDays 并入）
        var processCycleDefault = await _processCycleDefaultService.GetAsync();
        var completeRatio = warehouseConfig.GetValueOrDefault("CompleteRatio", 0.95m);
        var completeDeviation = warehouseConfig.GetValueOrDefault("CompleteDeviation", 100m);
        var completeOverRatio = warehouseConfig.GetValueOrDefault("CompleteOverRatio", 1.05m);
        var urgencyAPlus = urgencyConfig.GetValueOrDefault("APlus", 0m);
        var urgencyA = urgencyConfig.GetValueOrDefault("A", -5m);
        var urgencyB = urgencyConfig.GetValueOrDefault("B", -10m);
        var urgencyC = urgencyConfig.GetValueOrDefault("C", -17m);
        var groupDiscountRate = processingDiscountConfig.GetValueOrDefault("GroupDiscountRate", 0.025m);
        var supplySatisfiedRate = materialPlanStatusConfig.GetValueOrDefault("SupplySatisfiedRate", 100m);
        var fixedSatisfied = materialPlanStatusConfig.GetValueOrDefault("FixedSatisfied", 112m);
        var nonFixedSatisfied = materialPlanStatusConfig.GetValueOrDefault("NonFixedSatisfied", 112m);
        var defaultProcessCycle = processCycleDefault.DefaultProcessCycle;

        // 用料计划容差配置（用于 G4~G8 状态计算）
        var planToleranceConfig = await _configService.GetConfigMapAsync("MaterialPlanTolerance");
        var externalLower = planToleranceConfig.GetValueOrDefault("ExternalLower", 0.97m);
        var externalUpper = planToleranceConfig.GetValueOrDefault("ExternalUpper", 1.03m);
        var warehouseLower = planToleranceConfig.GetValueOrDefault("WarehouseLower", 0.90m);
        var warehouseUpper = planToleranceConfig.GetValueOrDefault("WarehouseUpper", 1.50m);

        // 在产节点待量节点集：配置驱动（启用生产模式，含「成检」）
        var pendingNodeDefs = ProductionPendingNodeHelper.BuildNodeDefs(await _processDefinitionService.GetEnabledProcessesAsync());
        // 流程名归一映射（ProcessGroup.ProcessName / CurrentGroupName 混存英文 Key 与显示名）
        var processAliasMap = await _processDefinitionService.GetProcessKeyAliasMapAsync();

        // 1. 查找目标工单及同订单的家族工单（用于工单级计算）
        var targetWoList = await _context.WorkOrders
            .AsNoTracking()
            .Where(wo => workOrderNos.Contains(wo.WorkOrderNo) && wo.Status != WorkOrderStatus.NotGenerated)
            .ToListAsync();

        if (targetWoList.Count == 0) return;

        var targetWoIds = targetWoList.Select(wo => wo.Id).ToHashSet();
        var targetWoNos = targetWoList.Select(wo => wo.WorkOrderNo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var salesOrderNos = targetWoList.Select(wo => wo.SalesOrderNo).Distinct().ToList();

        // 2. 加载同订单所有工单（用于正确的聚合计算）
        var workOrders = await _context.WorkOrders
            .AsNoTracking()
            .Where(wo => salesOrderNos.Contains(wo.SalesOrderNo) && wo.Status != WorkOrderStatus.NotGenerated)
            .ToListAsync();

        var allWoIds = workOrders.Select(wo => wo.Id).ToHashSet();
        var allWoNos = workOrders.Select(wo => wo.WorkOrderNo).ToHashSet(StringComparer.OrdinalIgnoreCase);

        _logger.LogInformation("增量刷新: 目标 {TargetCount} 个, 同订单家族 {FamilyCount} 个",
            targetWoList.Count, workOrders.Count);

        // 3. 批量加载关联数据（按家族工单范围）
        // 防御过滤：对外加工批次（ProductionType=ExternalProcessing）不进工单执行读模型
        var batches = await _context.ProductionBatches
            .AsNoTracking()
            .Include(b => b.ProcessGroups)
            .Where(b => allWoNos.Contains(b.WorkOrderNo)
                     && (b.ProductionType == null || b.ProductionType != ProductionTypeKeys.ExternalProcessing))
            .ToListAsync();
        var batchesByWo = batches
            .GroupBy(b => b.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 批次侧链内批次（投料来源=委外制成品回收批）→ 不参与工单流转比
        var chainInnerBatchIds = await LoadChainInnerBatchIdsAsync(allWoNos);

        var salesOrders = await _context.SalesOrders
            .AsNoTracking()
            .Where(so => salesOrderNos.Contains(so.OrderNumber))
            .ToListAsync();
        var customerShortNameByWo = new Dictionary<int, string>();
        var customerSalesmanByWo = new Dictionary<int, string>();
        foreach (var wo in workOrders)
        {
            var so = salesOrders.FirstOrDefault(s => s.OrderNumber.Equals(wo.SalesOrderNo, StringComparison.OrdinalIgnoreCase));
            customerShortNameByWo[wo.Id] = so?.CustomerShortName ?? "";
            customerSalesmanByWo[wo.Id] = so?.Salesman ?? "";
        }

        var purchaseOrders = await _context.PurchaseOrders
            .AsNoTracking()
            .Where(po => po.SourceWorkOrderNo != null && allWoNos.Contains(po.SourceWorkOrderNo)
                      && po.Status != PurchaseOrderStatus.Completed)
            .ToListAsync();
        var returnItems = await _context.SubcontractReturnItems
            .AsNoTracking()
            .Where(ri => ri.SourceWorkOrderNo != null && allWoNos.Contains(ri.SourceWorkOrderNo))
            .ToListAsync();
        var riByWoNo = returnItems
            .GroupBy(ri => ri.SourceWorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 加载全部采购订单（含已完成，用于 G5~G6 用料计划执行状况）
        var allPurchaseOrders = await _context.PurchaseOrders
            .AsNoTracking()
            .Where(po => po.SourceWorkOrderNo != null && allWoNos.Contains(po.SourceWorkOrderNo))
            .ToListAsync();
        var allPoByWoNo = allPurchaseOrders
            .GroupBy(po => po.SourceWorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var workOrderListSummaries = await _context.Set<WorkOrderListSummary>()
            .AsNoTracking()
            .Where(s => allWoIds.Contains(s.WorkOrderId))
            .ToListAsync();
        var execSummaryByWoId = workOrderListSummaries.ToDictionary(s => s.WorkOrderId);

        var finalInspections = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Include(fi => fi.ProductionBatch)
            .Where(InspectionRecordFilters.Final)
            .Where(fi => (fi.ProductionBatch.ManufacturingItem == OrderMatch.Order || fi.ProductionBatch.ManufacturingItem == OrderMatch.Critical) && fi.ProductionBatch.WorkOrderNo != null && allWoNos.Contains(fi.ProductionBatch.WorkOrderNo))
            .ToListAsync();
        var fiByWoNo = finalInspections
            .GroupBy(fi => fi.ProductionBatch.WorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 批量加载过程检验数据（用于 G15 次品总量「过程检侧」，仅订单成品物料批次，经批次关联工单）
        var processInspections = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Include(pi => pi.ProductionBatch)
            .Where(InspectionRecordFilters.Process)
            .Where(pi => (pi.ProductionBatch.ManufacturingItem == OrderMatch.Order || pi.ProductionBatch.ManufacturingItem == OrderMatch.Critical)
                      && pi.ProductionBatch.WorkOrderNo != null
                      && allWoNos.Contains(pi.ProductionBatch.WorkOrderNo))
            .ToListAsync();
        var piByWoNo = processInspections
            .GroupBy(pi => pi.ProductionBatch.WorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 2026-11-19 借料：生产统计一律按生产批次工单（A）归集；无生产批号（外购成品等）回落入库工单号。
        // 2026-11-20：「订单成品入库」只认订单成品区（FG）；外来成品待检区（EXTERNAL_FG）本质是原料来料，不计入。
        // 2026-12-06 免检转入：备料成品区（FG_STOCK）的批一律无归属工单，免检出库给目标工单后
        // 该成品属于目标工单（B），不得按源生产批工单（A）归集；其余来源保持生产批优先。
        var inventoryBatchRows = await (
            from ib in _context.InventoryBatches.AsNoTracking()
            join pb in _context.ProductionBatches.AsNoTracking()
                on ib.ProductionBatchNo equals pb.ProductionBatchNo into pbs
            from pb in pbs.DefaultIfEmpty()
            where ib.MaterialForm == MaterialForm.Finished
               && ib.QualityStatus == QualityStatus.Qualified
               && ib.Warehouse.Code == WarehouseCodes.FinishedGoods
               && (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                       ? ib.WorkOrderNo
                       : (pb.WorkOrderNo ?? ib.WorkOrderNo)) != null
               && allWoNos.Contains((ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                       ? ib.WorkOrderNo
                       : (pb.WorkOrderNo ?? ib.WorkOrderNo))!)
            select new
            {
                Batch = ib,
                WorkOrderNo = (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                    ? ib.WorkOrderNo
                    : (pb.WorkOrderNo ?? ib.WorkOrderNo))!
            })
            .ToListAsync();
        var ibByWoNo = inventoryBatchRows
            .GroupBy(x => x.WorkOrderNo)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Batch).ToList(), StringComparer.OrdinalIgnoreCase);

        // 批量加载 5 种用料计划（用于 G4~G8）
        var piercingPlans = await _context.RoundBarPiercingPlans
            .AsNoTracking().Where(p => allWoIds.Contains(p.WorkOrderId)).ToListAsync();
        var piercingByWoId = piercingPlans.GroupBy(p => p.WorkOrderId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var semiPlans = await _context.PurchaseSemiPlans
            .AsNoTracking().Where(p => allWoIds.Contains(p.WorkOrderId)).ToListAsync();
        var semiByWoId = semiPlans.GroupBy(p => p.WorkOrderId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var finishPlans = await _context.PurchaseFinishedPlans
            .AsNoTracking().Where(p => allWoIds.Contains(p.WorkOrderId)).ToListAsync();
        var finishByWoId = finishPlans.GroupBy(p => p.WorkOrderId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 批量加载仓库进库批次（G4~G6 截止到料日：SourceOrderNo 非空，经采购/委外来源单号映射回工单号）
        var arrivalDateByWoNo = await BuildArrivalDateByWorkOrderNoAsync(allPurchaseOrders, returnItems);

        // 批量加载 G4~G6 新增口径辅助聚合（仓库到料批出库量 / 出库三档）
        var g4g8Aux = await LoadG4G8AuxDataAsync(allWoNos);

        // 批量加载 G7 库料使用（入方视角）与 G8 批号拆分投料
        // 按采购关联判定：来源入库批工单号 = 领用工单号（采购/委外单来源工单号）→ 本工单自有料，不计库料使用；与用料计划无关
        var invUsage = await LoadInventoryUsageDataAsync(allWoNos);
        var splitInputByWoNo = await LoadSplitInputDataAsync(allWoNos);

        // 4. 逐工单计算
        var now = DateTime.Now;
        var summaries = new List<WorkOrderExecutionSummary>();
        foreach (var wo in workOrders)
        {
            var woBatches = batchesByWo.TryGetValue(wo.WorkOrderNo, out var b) ? b : new List<ProductionBatch>();
            fiByWoNo.TryGetValue(wo.WorkOrderNo, out var woFiList);

            // G15 次品总量：过程检/成检次品聚合（仅订单成品批次）
            piByWoNo.TryGetValue(wo.WorkOrderNo, out var woPiList);

            var summary = ComputeSummary(wo,
                customerShortNameByWo.TryGetValue(wo.Id, out var csn) ? csn : "",
                customerSalesmanByWo.TryGetValue(wo.Id, out var sm) ? sm : "",
                woBatches,
                supplySatisfiedRate, fixedSatisfied, nonFixedSatisfied,
                woPiList, woFiList,
                pendingNodeDefs, chainInnerBatchIds, processAliasMap);

            // G3: 从用料计划读模型取值
            if (execSummaryByWoId.TryGetValue(wo.Id, out var ls))
            {
                summary.MaterialPlanStatus = ls.MaterialPlanStatus;
                summary.MaterialPlanRate = ls.MaterialPlanRate;
                summary.ProcessCycle = ls.MaxStandardCycle;
                summary.MaterialPlanProportion = ls.MaterialPlanProportion;
                summary.TheoreticalCutoffDate = ls.TheoreticalCutoffDate;
            }

            // G4 估算口径：成品比按生产侧/外购侧拆分（与 ComputeWorkOrderRate 同一实现），供估算总比与被挪用折算使用
            summary.ProductionPlanRate = PlanRateCalculator.ComputeProductionPlanRate(
                wo,
                semiByWoId.TryGetValue(wo.Id, out var semiForRate) ? semiForRate : new List<PurchaseSemiPlan>(),
                piercingByWoId.TryGetValue(wo.Id, out var pierceForRate) ? pierceForRate : new List<RoundBarPiercingPlan>());
            summary.PurchasePlanRate = PlanRateCalculator.ComputePurchasePlanRate(
                wo, finishByWoId.TryGetValue(wo.Id, out var finishForRate) ? finishForRate : new List<PurchaseFinishedPlan>());

            // ========== G4~G8: 5 种用料计划执行状况 ==========

            var allPoList = allPoByWoNo.TryGetValue(wo.WorkOrderNo, out var apo) ? apo : new List<PurchaseOrder>();
            var allRiList = riByWoNo.TryGetValue(wo.WorkOrderNo, out var ari) ? ari : new List<SubcontractReturnItem>();
            // 2026-12-30：三档「计划量」仍来自用料计划；计划量之外的列一律按工单号直取采购/委外单据（脱离用料计划范围）
            var piercingRiList = allRiList.Where(ri => ri.MaterialCategory == MaterialForm.RoughTube).ToList();
            var semiPoList = allPoList.Where(po => po.MaterialCategory is MaterialForm.RoughTube or MaterialForm.SemiFinished).ToList();
            var finishPoList = allPoList.Where(po => po.MaterialCategory == MaterialForm.Finished).ToList();

            // G4: 圆棒穿孔（对外 ±3%）
            if (piercingByWoId.TryGetValue(wo.Id, out var piercingList))
            {
                summary.PiercingPlanWeight = piercingList.Sum(p => p.RequiredWeight);
            }
            // 强制完成的委外子项：委外量按实回收计（2026-11-10，与 G5/G6 采购量按实收计同口径）
            var piercingOrderWeight = piercingRiList
                .Sum(ri => ri.IsForceCompleted ? ri.ReturnedWeight : (ri.RequiredWeight ?? 0m));
            var piercingReturnWeight = piercingRiList.Sum(ri => ri.ReturnedWeight);
            summary.PiercingActualOrderQuantity = piercingRiList
                .Sum(ri => ri.IsForceCompleted ? ri.ReturnedQuantity : (ri.RequiredQuantity ?? 0));
            summary.PiercingSubOutWeight = piercingOrderWeight;
            summary.PiercingActualOrderWeight = piercingOrderWeight;
            summary.PiercingActualMaterialPlanRate = PurchasePlanRatioHelper.ComputeMergedMaterialPlanRate(
                BuildSubcontractRatioLines(piercingRiList), wo.LengthStatus, wo.TotalQuantity, wo.TotalWeight);
            summary.PiercingSubStatus = ComputePlanStatus(piercingOrderWeight, summary.PiercingPlanWeight, externalLower, externalUpper);
            summary.PiercingSubInWeight = piercingReturnWeight;
            // 已购-未到（2026-12-30 改残差）：按档 Max(0, 档实购量 − 档到货量)
            summary.PiercingSubPendingWeight = Math.Max(0m, piercingOrderWeight - piercingReturnWeight);
            summary.PiercingReturnStatus = piercingOrderWeight > 0
                ? ComputePlanStatus(piercingReturnWeight, piercingOrderWeight, externalLower, externalUpper, treatZeroActualAsPartial: true) : 0;

            // 出库量/出库三档：委外回收入库批（圆棒+委外）按入库批工单号归属
            var piercingOutWeight = g4g8Aux.GetOutWeight(wo.WorkOrderNo, 4);
            summary.PiercingOutWeight = piercingOutWeight;
            summary.PiercingPendingOutWeight = g4g8Aux.GetPendingOut(wo.WorkOrderNo, 4);
            summary.PiercingNonPickOutWeight = g4g8Aux.GetNonPickOut(wo.WorkOrderNo, 4);
            summary.PiercingOutStatus = piercingReturnWeight > 0
                ? ComputePlanStatus(piercingOutWeight, piercingReturnWeight, warehouseLower, warehouseUpper, treatZeroActualAsPartial: true) : 0;
            summary.PiercingOutSelfUnopenedWeight = g4g8Aux.GetSelfUnopened(wo.WorkOrderNo, 4);
            summary.PiercingOutOtherUnopenedWeight = g4g8Aux.GetOtherUnopened(wo.WorkOrderNo, 4);
            summary.PiercingOutSelfUsedWeight = g4g8Aux.GetSelfUsed(wo.WorkOrderNo, 4);
            summary.PiercingOutOtherUsedWeight = g4g8Aux.GetOtherUsed(wo.WorkOrderNo, 4);
            summary.PiercingSubMfgRawWeight = g4g8Aux.GetSubMfgRaw(wo.WorkOrderNo, 4);

            // G5: 荒管采购（对外 ±3%）
            if (semiByWoId.TryGetValue(wo.Id, out var semiList))
            {
                summary.SemiPlanWeight = semiList.Sum(p => p.RequiredWeight);
            }
            // 强制完成的采购单：采购量按实收计（视为「这单就这样」），否则「采购量 − 到货量」会残留永不到货的缺口
            var semiOrderWeight = semiPoList
                .Sum(po => po.IsForceCompleted ? po.ReceivedWeight : po.Weight);
            var semiInWeight = semiPoList.Sum(po => po.ReceivedWeight);
            summary.SemiActualOrderQuantity = semiPoList
                .Sum(po => po.IsForceCompleted ? po.ReceivedQuantity : po.Quantity);
            summary.SemiOrderWeight = semiOrderWeight;
            summary.SemiActualOrderWeight = semiOrderWeight;
            summary.SemiActualMaterialPlanRate = PurchasePlanRatioHelper.ComputeMergedMaterialPlanRate(
                BuildPurchaseRatioLines(semiPoList), wo.LengthStatus, wo.TotalQuantity, wo.TotalWeight);
            summary.SemiOrderStatus = ComputePlanStatus(semiOrderWeight, summary.SemiPlanWeight, externalLower, externalUpper);
            summary.SemiInWeight = semiInWeight;
            // 已购-未到（2026-12-30 改残差）：按档 Max(0, 档实购量 − 档到货量)
            summary.SemiPendingWeight = Math.Max(0m, semiOrderWeight - semiInWeight);
            summary.SemiInStatus = semiOrderWeight > 0
                ? ComputePlanStatus(semiInWeight, semiOrderWeight, externalLower, externalUpper, treatZeroActualAsPartial: true) : 0;

            // 出库量/出库三档：荒管采购入库批（圆棒/荒管+采购）按入库批工单号归属
            var semiOutWeight = g4g8Aux.GetOutWeight(wo.WorkOrderNo, 5);
            summary.SemiOutWeight = semiOutWeight;
            summary.SemiPendingOutWeight = g4g8Aux.GetPendingOut(wo.WorkOrderNo, 5);
            summary.SemiNonPickOutWeight = g4g8Aux.GetNonPickOut(wo.WorkOrderNo, 5);
            summary.SemiOutStatus = semiInWeight > 0
                ? ComputePlanStatus(semiOutWeight, semiInWeight, warehouseLower, warehouseUpper, treatZeroActualAsPartial: true) : 0;
            summary.SemiOutSelfUnopenedWeight = g4g8Aux.GetSelfUnopened(wo.WorkOrderNo, 5);
            summary.SemiOutOtherUnopenedWeight = g4g8Aux.GetOtherUnopened(wo.WorkOrderNo, 5);
            summary.SemiOutSelfUsedWeight = g4g8Aux.GetSelfUsed(wo.WorkOrderNo, 5);
            summary.SemiOutOtherUsedWeight = g4g8Aux.GetOtherUsed(wo.WorkOrderNo, 5);
            summary.SemiSubMfgRawWeight = g4g8Aux.GetSubMfgRaw(wo.WorkOrderNo, 5);

            // G6: 成品采购（对外 ±3%）
            if (finishByWoId.TryGetValue(wo.Id, out var finishList))
            {
                summary.FinishPlanWeight = finishList.Sum(p => p.RequiredWeight);
            }
            // 强制完成的采购单：采购量按实收计（同 G5 口径）
            var finishOrderWeight = finishPoList
                .Sum(po => po.IsForceCompleted ? po.ReceivedWeight : po.Weight);
            var finishInWeight = finishPoList.Sum(po => po.ReceivedWeight);
            summary.FinishActualOrderQuantity = finishPoList
                .Sum(po => po.IsForceCompleted ? po.ReceivedQuantity : po.Quantity);
            summary.FinishOrderWeight = finishOrderWeight;
            summary.FinishActualOrderWeight = finishOrderWeight;
            summary.FinishActualMaterialPlanRate = PurchasePlanRatioHelper.ComputeMergedMaterialPlanRate(
                BuildPurchaseRatioLines(finishPoList), wo.LengthStatus, wo.TotalQuantity, wo.TotalWeight);
            summary.FinishOrderStatus = ComputePlanStatus(finishOrderWeight, summary.FinishPlanWeight, externalLower, externalUpper);
            summary.FinishInWeight = finishInWeight;
            // 已购-未到（2026-12-30 改残差）：按档 Max(0, 档实购量 − 档到货量)
            summary.FinishPendingWeight = Math.Max(0m, finishOrderWeight - finishInWeight);
            summary.FinishInStatus = finishOrderWeight > 0
                ? ComputePlanStatus(finishInWeight, finishOrderWeight, externalLower, externalUpper, treatZeroActualAsPartial: true) : 0;

            // 出库量/出库三档：成品采购入库批（成品+采购）按入库批工单号归属
            var finishOutWeight = g4g8Aux.GetOutWeight(wo.WorkOrderNo, 6);
            summary.FinishOutWeight = finishOutWeight;
            summary.FinishPendingOutWeight = g4g8Aux.GetPendingOut(wo.WorkOrderNo, 6);
            summary.FinishNonPickOutWeight = g4g8Aux.GetNonPickOut(wo.WorkOrderNo, 6);
            summary.FinishOutStatus = finishInWeight > 0
                ? ComputePlanStatus(finishOutWeight, finishInWeight, warehouseLower, warehouseUpper, treatZeroActualAsPartial: true) : 0;
            summary.FinishOutSelfUnopenedWeight = g4g8Aux.GetSelfUnopened(wo.WorkOrderNo, 6);
            summary.FinishOutOtherUnopenedWeight = g4g8Aux.GetOtherUnopened(wo.WorkOrderNo, 6);
            summary.FinishOutSelfUsedWeight = g4g8Aux.GetSelfUsed(wo.WorkOrderNo, 6);
            summary.FinishOutOtherUsedWeight = g4g8Aux.GetOtherUsed(wo.WorkOrderNo, 6);
            summary.FinishSubMfgRawWeight = g4g8Aux.GetSubMfgRaw(wo.WorkOrderNo, 6);

            // G4「实购成品比」：三档实购单据合并连加（分子合并后再除工单总量，只 Round/Clamp 一次）
            var allRatioLines = BuildSubcontractRatioLines(piercingRiList)
                .Concat(BuildPurchaseRatioLines(semiPoList))
                .Concat(BuildPurchaseRatioLines(finishPoList))
                .ToList();
            summary.ActualMaterialPlanRate = PurchasePlanRatioHelper.ComputeMergedMaterialPlanRate(
                allRatioLines, wo.LengthStatus, wo.TotalQuantity, wo.TotalWeight);
            // G4 估算用料基数（2026-12-31：未购量 / 未购料成品比按计划口径；已购未投料成品比按三档实购基数）
            FillEstimateBaseColumns(summary, wo, allRatioLines);

            // G7: 库料使用（入方视角：本工单从仓库领用的料；按采购关联排除来源入库批属于本工单的部分）
            // 开卡支数按工艺卡制成倍数（ProductionRatio）折算；未开卡无工艺卡不折算
            summary.InventoryOutUnopenedWeight = invUsage.GetUnopened(wo.WorkOrderNo);
            summary.InventoryOutUnopenedQuantity = invUsage.GetUnopenedQuantity(wo.WorkOrderNo);
            summary.InventoryOutSelfUsedWeight = invUsage.GetSelfUsed(wo.WorkOrderNo);
            summary.InventoryOutSelfUsedQuantity = invUsage.GetSelfUsedQuantity(wo.WorkOrderNo);

            // G8: 批号拆分投料（源批次恒为「非工单」，只按使用方工单号归集；支数按工艺卡制成倍数折算）
            var splitAgg = splitInputByWoNo.TryGetValue(wo.WorkOrderNo, out var splitVal)
                ? splitVal : (Weight: 0m, Quantity: 0);
            summary.SplitInputWeight = splitAgg.Weight;
            summary.SplitInputQuantity = splitAgg.Quantity;

            // ========== 截止到料日：G4~G6 仓库到料（SourceOrderNo 关联进库批次最大入库日期）∪ 本工单生产领用出库日期 的最大值 ==========
            var arrivalDate = arrivalDateByWoNo.TryGetValue(wo.WorkOrderNo, out var arrD) ? (DateTime?)arrD : null;
            var outboundDate = invUsage.GetMaxOutboundDate(wo.WorkOrderNo);
            summary.CutoffArrivalDate = new DateTime?[] { arrivalDate, outboundDate }.Max();

            // Group 18: 成品入库（订单成品/临界成品正规入库）
            ibByWoNo.TryGetValue(wo.WorkOrderNo, out var woIbList);
            ComputeWarehousing(summary, wo, woIbList,
                completeRatio, completeDeviation, completeOverRatio);

            summary.LastRefreshTime = now;
            summaries.Add(summary);
        }

        // G19/G20: 委外制成品-生产侧/检验侧（按委外制成品单聚合）
        // ⚠️ 须先于投料聚合（估算投料总比要用有效委外制成比）与执行关注判定（要用 SubProdRecoveryStatus）。
        var subcontractOutstandingByWoNo = await FillSubcontractFinishedOrderFieldsAsync(summaries);

        // 5. 工单级计算（使用全家族数据保证口径正确）
        ComputeWorkOrderInputAggregation(
            summaries, workOrders, supplySatisfiedRate, fixedSatisfied, nonFixedSatisfied, externalLower);
        ComputeWarehousingAggregation(summaries, workOrders);

        // G16/G2: 先加载暂停与需求调整数据（须在工单关注之前，供「工单暂停」档判定）
        var pausedIdList = await _context.Set<OrderDemandAdjustment>()
            .AsNoTracking()
            .Where(u => allWoIds.Contains(u.WorkOrderId) && u.IsPaused)
            .Select(u => u.WorkOrderId)
            .ToListAsync();
        var pausedIds = pausedIdList.ToHashSet();
        var adjustments = await _context.Set<OrderDemandAdjustment>()
            .AsNoTracking()
            .Where(a => allWoIds.Contains(a.WorkOrderId))
            .ToDictionaryAsync(a => a.WorkOrderId);
        foreach (var summary in summaries)
        {
            if (adjustments.TryGetValue(summary.WorkOrderId, out var adj))
            {
                summary.IsUrging = adj.IsUrging;
                summary.IsBatchDelivery = adj.IsBatchDelivery;
                summary.IsPaused = adj.IsPaused;
                summary.IsForceCompleted = adj.IsForceCompleted;
                summary.AdjustmentRemark = adj.AdjustmentRemark;
            }
        }

        // G16: 关注（0=暂停/1=完成/2=原料锁定/3=生产执行/4=成品检验；原主号级聚合已取消，改按工单号独立判定）
        // 暂停：该工单 IsPaused（工单需求调整，原「同主号联动」已取消）
        // 完成：该工单入库=完结/超额（真正闭环），或该工单 IsForceCompleted（强制完成，与暂停互斥）
        // 档3/4 交集判定：批次侧「无活动批次」= 已结束；
        //   委外侧「无委外单 / 回收状态=完成或超额」= 已结束；两侧都结束 → 4，否则 → 3（无交集侧按单侧判定）。
        // ⚠️ 2026-11-26：原料锁定（2）前提追加「已投料比 < 100%」——工单流转比 + 有效委外制成比 + 免检转入工单比 ≥ 100% 即脱离原料锁定。
        // ⚠️ 2026-12-21：「未产(None)批次」纯粹只有「成检」生产模式 → 属成品检验，不计入生产活动；其余未产批次仍计入（见 IsActiveProductionBatch）。
        var producingByWo = batchesByWo.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.Any(b => IsActiveProductionBatch(b, processAliasMap)),
            StringComparer.OrdinalIgnoreCase);
        var rawMaterialLockInputRatio = await GetConfigAsync("ProductionThreshold", "RawMaterialLockInputRatio", 100m);
        foreach (var summary in summaries)
        {
            var hasProducingBatch = producingByWo.GetValueOrDefault(summary.WorkOrderNo);
            var subProdEnded = summary.SubProdRecoveryStatus is null
                or SubcontractOrderStatus.Completed or SubcontractOrderStatus.OverReceived;
            var effectiveInputRatio = summary.FlowOutputRatio
                + (ComputeEffectiveSubProdMadeRatio(summary) ?? 0m)
                + (summary.OrderExemptTransferRatio ?? 0m);
            summary.ScheduleStage = summary.IsPaused ? 0
                : summary.IsForceCompleted ? 1
                : summary.WoWarehousingStatus >= 2 ? 1
                : (summary.FlowStatus is 0 or 1 && effectiveInputRatio < rawMaterialLockInputRatio) ? 2
                : (!hasProducingBatch && subProdEnded) ? 4
                : 3;
        }

        // 生产流转性（原主号级「任一工单催单/分批交货即整主号标记」已取消，改按工单自身标记）
        foreach (var summary in summaries)
        {
            summary.ProductionFlowProperty = summary.IsPaused ? ProductionFlowKeys.Paused
                : (summary.ScheduleStage == 3 || (summary.ScheduleStage == 2 && (summary.IsUrging || summary.IsBatchDelivery))) ? ProductionFlowKeys.Normal
                : summary.ScheduleStage == 2 ? ProductionFlowKeys.Waiting
                // 档4 成品检验：有成检中批次为正常流程（非疑问），全完成则无关注
                : summary.ScheduleStage == 4 ? (summary.FlowIncompleteBatchCount == 0 ? ProductionFlowKeys.Skip : ProductionFlowKeys.Normal)
                // 档1 工单完成：仍有未完成批次才是疑问
                : summary.ScheduleStage == 1 ? (summary.FlowIncompleteBatchCount == 0 ? ProductionFlowKeys.Skip : ProductionFlowKeys.Doubt)
                : null;
        }

        // G16: 计算剩余工量 & 计划性（原主号级聚合已取消，改按工单号独立计算）
        var dailyEstimates = await _dailyOutputService.GetAllAsync();
        // 加载工作日历（2026-12-09：预计完成日按工作日推进，休息日不计工期）
        var workCalendar = await WorkCalendarMap.LoadAsync(_context);
        // ⚠️ 2026-11-26：拆两口径（与全量路径一致）
        //   已生产产出(produced) = Completed ∪ InFinalInspection → 生产产能扣减
        //   已放行产出(released) = 仅 Completed → 检验产能扣减（未放行量含外购复检）
        decimal CalcBatchEffectiveOutput(ProductionBatch batch)
        {
            var inputWeight = batch.CurrentValidWeight ?? 0m;
            var effectiveGroups = batch.ProcessGroups?.Count(pg => HasAnySection(pg, processAliasMap)) ?? 0;
            var discount = 1.0m - effectiveGroups * groupDiscountRate;
            if (discount < 0) discount = 0;
            return Math.Round(inputWeight * discount, 3);
        }

        var outputCandidateBatches = batchesByWo.Values
            .SelectMany(b => b)
            .Where(b => !IsExternalOrStockBatch(b) && (b.ManufacturingItem == OrderMatch.Order || b.ManufacturingItem == OrderMatch.Critical))
            .ToList();

        var producedOutputByWoNo = outputCandidateBatches
            .Where(b => b.Status == BatchStatus.Completed || b.Status == BatchStatus.InFinalInspection)
            .GroupBy(b => b.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => Math.Round(g.Sum(CalcBatchEffectiveOutput), 3), StringComparer.OrdinalIgnoreCase);

        var releasedOutputByWoNo = outputCandidateBatches
            .Where(b => b.Status == BatchStatus.Completed)
            .GroupBy(b => b.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => Math.Round(g.Sum(CalcBatchEffectiveOutput), 3), StringComparer.OrdinalIgnoreCase);

        foreach (var summary in summaries)
        {
            if (summary.ScheduleStage == 1) continue;

            // 原料锁定固定时间（档2）：4 类口径（无计划/纯生产/纯外购/混合），产检产能另由 CapacityWorkDays 取瓶颈值
            var finishPlansForLock = finishByWoId.TryGetValue(summary.WorkOrderId, out var fpl) ? fpl : null;
            // 原料最晚到货日 = 圆棒穿孔/荒管采购计划各行 RequiredDate 最晚值（档2 纯生产/混合的原料等待天数）
            var latestRawArrivalForLock = ComputeLatestRawArrivalDate(
                piercingByWoId.TryGetValue(summary.WorkOrderId, out var rawPiercing) ? rawPiercing : null,
                semiByWoId.TryGetValue(summary.WorkOrderId, out var rawSemi) ? rawSemi : null);

            // 暂停（档0）按「前态档」（档2/3/4 之一）取值：暂停只冻结推进、不换取值算法
            var timeStage = summary.ScheduleStage == 0
                ? ComputePrePauseStage(summary, producingByWo.GetValueOrDefault(summary.WorkOrderNo), rawMaterialLockInputRatio)
                : summary.ScheduleStage;

            // 工艺剩余总工量（显示口径不变）+ ETA 起点/固定生产日数拆分（2026-12-09 工作日历，与全量路径同口径）
            DateTime etaAnchor;
            int fixedProductionDays;
            switch (timeStage)
            {
                case 2:
                    var lockDays = ComputeInputLockDays(summary, finishPlansForLock, latestRawArrivalForLock, defaultProcessCycle, DateTime.Today);
                    summary.TotalRemainingWorkDays = lockDays.Total;
                    etaAnchor = DateTime.Today.AddDays(lockDays.WaitDays);
                    fixedProductionDays = lockDays.ProductionDays;
                    break;
                case 3:
                {
                    // 厂内工艺天数按工作日推进；委外要求回收日按自然日锚定 → 两者取较晚者
                    var flowMax = summary.FlowMaxRemainingWorkDays;
                    var subRemain = ComputeSubcontractRecoveryRemainDays(summary);
                    summary.TotalRemainingWorkDays = Math.Max(flowMax, subRemain);
                    var flowEta = workCalendar.AddWorkDays(DateTime.Today, flowMax);
                    var subEta = DateTime.Today.AddDays(subRemain);
                    etaAnchor = flowEta >= subEta ? flowEta : subEta;
                    fixedProductionDays = 0;
                    break;
                }
                case 4:
                    summary.TotalRemainingWorkDays = summary.FlowMaxRemainingWorkDays;   // 成品检验：按剩余检验+包装工段标准天数累加
                    etaAnchor = DateTime.Today;
                    fixedProductionDays = summary.FlowMaxRemainingWorkDays;
                    break;
                default:
                    summary.TotalRemainingWorkDays = null;
                    etaAnchor = DateTime.Today;
                    fixedProductionDays = 0;
                    break;
            }

            // 产检工量 = max(生产产能, 检验产能)（与全量路径同口径）
            //   档0 暂停按其前态档（2/3/4）；档2/3/4 产检取大（档4 生产已完，生产产能自然为0）
            if (summary.TotalRemainingWorkDays.HasValue && summary.TotalWeight > 0)
            {
                var producedOutput = producedOutputByWoNo.TryGetValue(summary.WorkOrderNo, out var po) ? po : 0m;
                var releasedOutput = releasedOutputByWoNo.TryGetValue(summary.WorkOrderNo, out var ro) ? ro : 0m;
                // 委外未回量不占本厂生产产能（类同外购）；回厂后由「委外成检」批次经 producedOutput 扣减，故此处只扣未回部分
                var subcontractOutstanding = subcontractOutstandingByWoNo.TryGetValue(summary.WorkOrderNo, out var so) ? so : 0m;
                var produceWeight = summary.TotalWeight - summary.FinishPlanWeight - producedOutput - subcontractOutstanding;
                var inspectWeight = summary.TotalWeight - releasedOutput;
                if (produceWeight <= 0 && inspectWeight <= 0)
                {
                    summary.CapacityWorkDays = 0;
                }
                else
                {
                    // 日产档匹配：取 MinOuterDiameter ≤ 本规格外径的最高档；
                    // 规格无法解析或外径低于全部档时回落「最小外径档」（即把最小档桶向下延伸，避免产能被静默丢弃致 ETA 偏早）
                    var od = ParseOuterDiameter(summary.Specification);
                    var match = dailyEstimates
                        .Where(e => od.HasValue && e.MinOuterDiameter <= od.Value)
                        .OrderByDescending(e => e.MinOuterDiameter)
                        .FirstOrDefault()
                        ?? dailyEstimates.OrderBy(e => e.MinOuterDiameter).FirstOrDefault();
                    if (match != null && match.DailyOutputTons > 0)
                    {
                        var produceDays = produceWeight > 0
                            ? (int)Math.Ceiling(produceWeight / 1000m / match.DailyOutputTons)
                            : 0;
                        var inspectDays = inspectWeight > 0
                            ? (int)Math.Ceiling(inspectWeight / 1000m / match.DailyOutputTons)
                            : 0;
                        summary.CapacityWorkDays = (timeStage is 2 or 3 or 4)
                            ? Math.Max(produceDays, inspectDays)
                            : produceDays;
                    }
                }
            }

            // 预计完成日 = ETA 起点（自然日等待锚点）→ 按工作日推进「固定生产日 + 产检工量」
            //   ⚠️ 2026-12-09 工作日历：原「今日 + 总工量（自然日直加）」改为按工作日折算；TotalRemainingWorkDays 显示口径不变
            var eta = workCalendar.AddWorkDays(etaAnchor, fixedProductionDays + (summary.CapacityWorkDays ?? 0));
            summary.EstimatedProcessCompletionDate = eta;
            summary.DaysDiffFromDelivery = (eta.Date - summary.DeliveryDate.Date).Days;

            // 计划性（紧迫度）按 ETA 与交期的自然日差判定（与全量路径同口径）
            var diff = summary.DaysDiffFromDelivery;
            summary.UrgencyLevel = diff > urgencyAPlus ? UrgencyLevelKeys.APlusUrgent
                : diff > urgencyA ? UrgencyLevelKeys.AUrgent
                : diff > urgencyB ? UrgencyLevelKeys.BOrder
                : diff > urgencyC ? UrgencyLevelKeys.CSlow
                : UrgencyLevelKeys.DSlow;
            if (pausedIds.Contains(summary.WorkOrderId)) summary.UrgencyLevel = UrgencyLevelKeys.EPaused;
        }

        // G16: 原锁类型（仅 ScheduleStage=2 原料锁定时计算，工单级判定）
        // 说明：原料锁定阶段（档2）的判定前提即 FlowStatus∈{0,1}（未投料/部分），故不再重复判断流转状态；
        //       仅按「工单投料状态 + 估算用料状态」区分三类锁定原因
        //       （2026-11-13 判据由「用料计划状态」改为「估算用料状态」，与全量路径共用同一判定方法）。
        // ⚠️ 2026-11-13：「生产返整补足」已随返整概念删除，投料满足时一律为「质量补料」。
        foreach (var summary in summaries.Where(s => s.ScheduleStage == 2))
        {
            summary.RawMaterialLockRemark = BuildRawMaterialLockRemark(summary.InputStatus, summary.EstimatedInputStatus);
        }

        // 6. 仅 upsert 目标工单
        var existingRecords = await _context.Set<WorkOrderExecutionSummary>()
            .Where(e => targetWoIds.Contains(e.WorkOrderId))
            .ToListAsync();
        var existingByWoId = existingRecords.ToDictionary(e => e.WorkOrderId);

        foreach (var summary in summaries.Where(s => targetWoIds.Contains(s.WorkOrderId)))
        {
            if (existingByWoId.TryGetValue(summary.WorkOrderId, out var existing))
            {
                CopySummaryToExisting(summary, existing);
                _context.Entry(existing).State = EntityState.Modified;
            }
            else
            {
                _context.Set<WorkOrderExecutionSummary>().Add(summary);
            }
        }

        await _context.SaveChangesAsync();

        // 7. 同步刷新订单列表读模型（ScheduleStage/UrgencyLevel/EstimatedCompletionDate 已更新）
        using (var scope = _serviceScopeFactory.CreateScope())
        {
            var orderService = scope.ServiceProvider.GetRequiredService<IOrderService>();
            var orderIds = await _context.SalesOrders
                .AsNoTracking()
                .Where(so => salesOrderNos.Contains(so.OrderNumber))
                .Select(so => so.Id)
                .ToListAsync();
            foreach (var orderId in orderIds)
            {
                await orderService.RefreshByOrderIdAsync(orderId);
            }
        }

        _logger.LogInformation("增量刷新完成: 目标 {TargetCount} 个工单", targetWoList.Count);
    }

    private static WorkOrderExecutionSummary ComputeSummary(
        WoEntity wo,
        string customerShortName,
        string salesman,
        List<ProductionBatch> batches,
        decimal supplySatisfiedRate = 0m,
        decimal fixedSatisfied = 112m,
        decimal nonFixedSatisfied = 112m,
        List<QualityInspectionRecord>? processInspections = null,
        List<QualityInspectionRecord>? finalInspections = null,
        IReadOnlyList<ProductionPendingNodeHelper.PendingNodeDef>? pendingNodeDefs = null,
        HashSet<int>? chainInnerBatchIds = null,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        // Group 1: 直接从工单复制（Salesman 从 SalesOrder 快照字段读取，已由调用方传入）
        var summary = new WorkOrderExecutionSummary
        {
            WorkOrderId = wo.Id,
            WorkOrderNo = wo.WorkOrderNo,
            Salesman = salesman,
            CustomerShortName = customerShortName,
            SignDate = wo.SignDate,
            DeliveryDate = wo.DeliveryDate,
            DelayPenalty = wo.DelayPenalty,
            SettlementMethod = wo.SettlementMethod.ToString(),
            SalesOrderNo = wo.SalesOrderNo,
            MaterialName = wo.PipeManufacturingType.ToString(),
            DeliveryState = wo.DeliveryState.ToString(),
            PlantGrade = wo.PlantGrade,
            Specification = wo.Specification,
            LengthStatus = wo.LengthStatus.ToString(),
            MinLength = wo.MinLength,
            MaxLength = wo.MaxLength,
            TotalItemCount = wo.TotalItemCount,
            TotalQuantity = wo.TotalQuantity,
            TotalMeters = wo.TotalMeters,
            TotalWeight = wo.TotalWeight,
        };

        // G3 字段（MaterialPlanStatus/MaterialPlanRate/
        //   MaterialPlanProportion/TheoreticalCutoffDate）
        // 已从 WorkOrderListSummary 预计算读取，由调用方在外层设置

        // Group 11: 目标批次（制造物品=订单成品）
        // 注意：DB 存储的是英文枚举值（如 "OrderFinished"），非中文
        var targetBatches = batches
            .Where(b => b.ManufacturingItem == OrderMatch.Order || b.ManufacturingItem == OrderMatch.Critical)
            .ToList();

        // 投料起止日取批次的创建时间（非仓库入库日期）
        var inputDates = targetBatches
            .Select(b => b.CreatedTime.DateTime)
            .ToList();

        summary.InputStartDate = inputDates.Count > 0 ? inputDates.Min() : null;
        summary.InputEndDate = inputDates.Count > 0 ? inputDates.Max() : null;
        summary.TotalBatchCount = targetBatches.Count;
        summary.InputQuantity = targetBatches.Sum(b => b.InputQuantity ?? 0);
        summary.InputWeight = targetBatches.Sum(b => b.InputWeight ?? 0);

        // 理论成品支/重 = Σ 批次侧物化列（批次列表「批次流转量」的「投料成品支/重」，全仓唯一口径）
        // 2026-11-13：取消工单侧独立重算（原 InputQuantity×ProductionRatio×合格率 / InputWeight×(1−模式数×2.5%)），
        //   定尺合格率一并取消；重量随批次侧口径为整数 kg
        summary.TheoreticalOutputQty = targetBatches.Sum(b => (decimal)(b.TheoreticalOutputQty ?? 0));
        // 投料预损成支 = Σ 批次物化列（仅定尺族批次有值，非定尺批次为 null → 计 0）
        summary.PreLossOutputQty = targetBatches.Sum(b => (decimal)(b.PreLossOutputQty ?? 0));
        summary.TheoreticalOutputWeight = targetBatches.Sum(b => (decimal)(b.TheoreticalOutputWeight ?? 0));

        // 投料成品比 + 状态（4 档：0=未投料 1=部分 2=满足 3=超量）
        var inputExceedRate = summary.LengthStatus.IsFixedFamily() ? fixedSatisfied : nonFixedSatisfied;
        var (ratio, status) = ComputeInputRatioAndStatus(summary, wo, supplySatisfiedRate, inputExceedRate);
        summary.InputOutputRatio = ratio;
        summary.InputStatus = status;

        // Group 13: 有效批次（批次范围与 G11 目标批次一致：全部，含成检/完成）
        var validBatches = targetBatches.ToList();

        summary.ValidBatchCount = validBatches.Count;
        summary.ValidInputQuantity = validBatches.Sum(b => b.CurrentValidQty ?? 0);
        summary.ValidInputWeight = validBatches.Sum(b => b.CurrentValidWeight ?? 0);

        // G15 次品总量：过程检/成检次品聚合（仅订单成品批次，0 时不显示）
        // 2026-11-11：检验记录口径收敛为「次品支」单值 → 4 列 = 过程检次品总支 / 成检次品总支 / 理算成品总次支 / 理算成品总次重
        // 2026-11-13：后两列改为直接汇总批次「实时次成支/重」，不再按检验比折算
        var processInspectionDefectQty = processInspections?.Sum(pi => pi.DefectTotalQuantity ?? 0) ?? 0;
        var finalInspectionDefectQty = finalInspections?.Sum(fi => fi.DefectTotalQuantity ?? 0) ?? 0;
        summary.ProcessInspectionDefectQty = processInspectionDefectQty > 0 ? processInspectionDefectQty : null;
        summary.FinalInspectionDefectQty = finalInspectionDefectQty > 0 ? finalInspectionDefectQty : null;

        // 理算成品总次支/重 = Σ 批次侧物化列（批次列表「批次流转量」的「实时次成支/重」，全仓唯一口径）
        // 2026-11-13：取消工单侧检验比折算（原 Σ(次品支 ÷ 检验支 × 批理论成品支) + 成检 1:1）；
        //   批次侧倍数法已含过程检与成检，故不再二次折算
        var realtimeDefectQty = targetBatches.Sum(b => (decimal)(b.RealtimeTheoreticalDefectQty ?? 0));
        var realtimeDefectWeight = targetBatches.Sum(b => (decimal)(b.RealtimeTheoreticalDefectWeight ?? 0));
        summary.ConvertedFinishedDefectQty = realtimeDefectQty > 0 ? realtimeDefectQty : null;
        summary.ConvertedFinishedDefectWeight = realtimeDefectWeight > 0 ? realtimeDefectWeight : null;

        // Group 13: 流转成品支数/重量 = Σ 批次侧「实时成品支/重」（批次列表「批次流转量」，全仓唯一口径）
        // 2026-11-13：口径由「理论 − 理算次品」改为直接汇总批次实时值（实际流转、不扣次品）
        summary.ValidOutputQty = targetBatches.Sum(b => (decimal)(b.RealtimeTheoreticalOutputQty ?? 0));
        // 实时预损成支 = Σ 批次物化列（只累计尚无报工数据的冷轧类/冷拔/成检道次；非定尺批次为 null → 计 0）
        summary.RealtimePreLossOutputQty = targetBatches.Sum(b => (decimal)(b.RealtimePreLossOutputQty ?? 0));
        summary.ValidOutputWeight = targetBatches.Sum(b => (decimal)(b.RealtimeTheoreticalOutputWeight ?? 0));

        // Group 12: 流转成品比 = 流转成品 ÷ 工单需求；负值归零
        // 2026-11-13：流转成品取批次「实时成品支/重」，本身不扣次品（次品单列展示）
        // 2026-11-13：定尺族支数口径再扣「实时预损成支」（尚未报工道次的预计损耗），
        //   与「原始投料」组工单投料比（投料成品支 − 投料预损成支）同构；重量口径不变
        // 批次侧工单流转比：投料来源为「委外制成品」（前链）的批次整批统一不计（含其预损与次品折算），
        // 避免与「委外制成比」重复计量 → 从流转分子与预损中剔除这些批次（展示用 ValidOutput 仍为全量实际）。
        var flowBatches = chainInnerBatchIds is { Count: > 0 }
            ? targetBatches.Where(b => !chainInnerBatchIds.Contains(b.Id)).ToList()
            : targetBatches;
        var flowOutputQty = flowBatches.Sum(b => (decimal)(b.RealtimeTheoreticalOutputQty ?? 0));
        var flowOutputWeight = flowBatches.Sum(b => (decimal)(b.RealtimeTheoreticalOutputWeight ?? 0));
        var flowPreLossQty = flowBatches.Sum(b => (decimal)(b.RealtimePreLossOutputQty ?? 0));
        var combinedFlowQty = Math.Max(0, flowOutputQty);
        var combinedFlowWeight = Math.Max(0, flowOutputWeight);
        var flowExceedRate = summary.LengthStatus.IsFixedFamily() ? fixedSatisfied : nonFixedSatisfied;
        var (flowRatio, flowStatus) = ComputeFlowRatioAndStatus(
            summary.LengthStatus, combinedFlowQty, flowPreLossQty,
            combinedFlowWeight, wo.TotalQuantity, wo.TotalWeight, supplySatisfiedRate, flowExceedRate);
        summary.FlowOutputRatio = flowRatio;
        summary.FlowStatus = flowStatus;

        // 委外制成比（SubProdMadeRatio）单值化：完成态「实际回收合格量替换计划量」在
        // FillSubcontractFinishedOrderFieldsAsync 中按代表单写入；批次侧「委外制成品为前端」的批次
        // 工单流转比整批跳过（=0），故本处工单流转比不含委外回厂再产部分，避免与委外制成比重复计量。

        // G12: 总批次数 & 未完成批数（制造物品=订单成品的所有批次）
        // 2026-11-13：返整批次集合恒空（生产类型「返整」已于 2026-11-10 移除），故无需再 Concat
        var allTargetBatches = targetBatches.ToList();
        summary.FlowTotalBatchCount = allTargetBatches.Count;
        summary.FlowIncompleteBatchCount = allTargetBatches.Count(b => b.Status != BatchStatus.Completed);
        summary.FlowMaxRemainingWorkDays = allTargetBatches.Count > 0
            ? allTargetBatches.Max(b => b.RemainingWorkDays)
            : 0;

        // ========== Group 17: 在产节点待量（配置驱动） ==========
        // 节点集 = 启用生产模式（ProcessDefinitions，含「成检」），由调用方加载传入
        var nodeDefs = pendingNodeDefs ?? new List<ProductionPendingNodeHelper.PendingNodeDef>();

        // 使用所有非完成批次（成检在产批次计入待量）
        var group14Batches = ProductionPendingNodeHelper.ActiveBatches(batches);

        // 流程名归一：ProcessGroup.ProcessName / CurrentGroupName 混存英文 Key 与显示名（如 ColdRoll60 / LG60），
        // 统一经配置别名映射归一为稳定 ProcessKey 后再比较
        string NormProcess(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            var v = value.Trim();
            if (processAliasMap != null && processAliasMap.TryGetValue(v, out var key) && !string.IsNullOrEmpty(key))
                return key;
            return ProcessKeys.ToKey(v) ?? v;
        }

        // 待量计算（批次粒度，顺带产出各节点在产/在途名单）
        var pendingNodes = ProductionPendingNodeHelper.Compute(group14Batches, nodeDefs, processAliasMap);
        var pendingValues = ProductionPendingNodeHelper.Totals(pendingNodes, nodeDefs);

        // 将待量赋值到 summary 的 PendingSections 16 个成员
        ProductionPendingNodeHelper.ApplyTo(summary, pendingNodes);

        // ========== 生产关注生产模式 ==========
        // 「无在产批次」= 没投料（无批次）或 生产批号既不在产也未产（批次全成检/完成）→ group14Batches 为空
        if (group14Batches.Count == 0)
        {
            // 略：无在产批次，与生产情况不相干 → 关注生产模式显示 "-"
            summary.ProductionAttentionProcess = null;
        }
        else
        {
            // 生产关注生产模式 = 启用生产模式中待量>0 且 SequenceNumber 最小的生产模式
            var refPgMap = group14Batches
                .Where(b => b.ProcessGroups != null && b.ProcessGroups.Count > 0)
                .SelectMany(b => b.ProcessGroups)
                .Where(pg => !string.IsNullOrEmpty(pg.ProcessName))
                .GroupBy(pg => NormProcess(pg.ProcessName), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Min(pg => pg.SequenceNumber), StringComparer.OrdinalIgnoreCase);

            summary.ProductionAttentionProcess = nodeDefs
                .Where(n => pendingValues[n.Key] > 0 && refPgMap.ContainsKey(NormProcess(n.Key)))
                .OrderBy(n => refPgMap[NormProcess(n.Key)])
                .Select(n => n.Key)
                .FirstOrDefault();
        }

        // ========== 现生产模式 / 后生产模式 ==========
        // 以「剩余工量(RemainingWorkDays)最大」的活跃批次为准（该批次可能未产、也可能在产；同值按 Id 升序）：
        // 未产（CurrentGroupName 空）→ 现=null、后=序号最小的首个生产模式；
        // 在产 → 现=CurrentGroupName、后 = 现序号 + 1 对应的生产模式。缺号/无批次均为 null（前端显示「-」）。
        var processRefBatch = group14Batches
            .OrderByDescending(b => b.RemainingWorkDays)
            .ThenBy(b => b.Id)
            .FirstOrDefault();

        if (processRefBatch == null)
        {
            summary.CurrentProcess = null;
            summary.NextProcess = null;
        }
        else if (string.IsNullOrEmpty(processRefBatch.CurrentGroupName))
        {
            summary.CurrentProcess = null;
            summary.NextProcess = processRefBatch.ProcessGroups?
                .OrderBy(pg => pg.SequenceNumber)
                .Select(pg => pg.ProcessName)
                .FirstOrDefault(name => !string.IsNullOrEmpty(name));
        }
        else
        {
            summary.CurrentProcess = processRefBatch.CurrentGroupName;
            var currentPg = processRefBatch.ProcessGroups?
                .FirstOrDefault(pg => string.Equals(NormProcess(pg.ProcessName), NormProcess(processRefBatch.CurrentGroupName), StringComparison.OrdinalIgnoreCase));
            summary.NextProcess = currentPg == null
                ? null
                : processRefBatch.ProcessGroups?
                    .Where(pg => pg.SequenceNumber == currentPg.SequenceNumber + 1)
                    .Select(pg => pg.ProcessName)
                    .FirstOrDefault(name => !string.IsNullOrEmpty(name));
        }

        // MaxBatchRemainingWorkDays: 此工单号下所有批次中 RemainingWorkDays 最大值
        summary.MaxBatchRemainingWorkDays = batches.Count > 0
            ? batches.Max(b => b.RemainingWorkDays)
            : (int?)null;

        return summary;
    }

    /// <summary>
    /// 工单投料比 + 工单投料状态。
    /// <para>
    /// 定尺族（Fixed / MultiFixed）：<c>（投料成品支 − 投料预损成支）÷ 工单支数 × 100</c>，负值归 0；
    /// 非定尺 / 长度范围：<c>投料成品重 ÷ 工单总重 × 100</c>（该类工单按重量下单、`TotalQuantity = 0`，
    /// 且无「预损成重」字段，故重量侧不减预损）。
    /// </para>
    /// <para>
    /// ⚠️ 2026-11-13 修正：上一版本曾把本比率改为**一律按支数**，导致非定尺 / 范围工单分母恒为 0
    /// → 投料比恒 0（页面显示「-」）、投料状态恒「未投料」，而流转成品比按重量正常判「超量」，
    /// 出现「流转超量 + 投料未投料」的矛盾组合。现恢复二选一，与「流转成品比」量纲对齐。
    /// </para>
    /// </summary>
    private static (decimal ratio, int status) ComputeInputRatioAndStatus(
        WorkOrderExecutionSummary summary, WoEntity wo, decimal satisfiedRate, decimal exceedRate)
    {
        decimal ratio;

        if (summary.LengthStatus.IsFixedFamily())
        {
            var effectiveQty = Math.Max(0m, summary.TheoreticalOutputQty - summary.PreLossOutputQty);
            ratio = wo.TotalQuantity > 0
                ? Math.Round(effectiveQty / wo.TotalQuantity * 100, 2)
                : 0m;
        }
        else
        {
            var effectiveWeight = Math.Max(0m, summary.TheoreticalOutputWeight);
            ratio = wo.TotalWeight > 0
                ? Math.Round(effectiveWeight / wo.TotalWeight * 100, 2)
                : 0m;
        }

        return (ratio, EvaluateInputStatus(ratio, satisfiedRate, exceedRate));
    }

    /// <summary>
    /// 流转成品比 + 状态（定尺按支数 / 非定尺按重量二选一）。
    /// <para>
    /// 定尺族支数口径（2026-11-13）：<c>（实时成品支 − 实时预损成支）÷ 工单支数 × 100</c>，负值归 0；
    /// 实时预损成支 = 尚未报工道次（冷轧类 / 冷拔 / 附加成检）的预计损耗，与「工单投料比」同构。
    /// 非定尺 / 长度范围：<c>实时成品重 ÷ 工单总重 × 100</c>（该类无「预损成重」字段，重量侧不减预损）。
    /// </para>
    /// </summary>
    private static (decimal ratio, int status) ComputeFlowRatioAndStatus(
        string lengthStatus, decimal outputQty, decimal preLossQty, decimal outputWeight,
        int totalQty, decimal totalWeight, decimal satisfiedRate, decimal exceedRate)
    {
        var isFixed = lengthStatus.IsFixedFamily();
        decimal ratio;

        if (isFixed)
        {
            var effectiveQty = Math.Max(0m, outputQty - preLossQty);
            ratio = totalQty > 0
                ? Math.Round(effectiveQty / totalQty * 100, 2)
                : 0;
        }
        else
        {
            ratio = totalWeight > 0
                ? Math.Round(outputWeight / totalWeight * 100, 2)
                : 0;
        }

        return (ratio, EvaluateInputStatus(ratio, satisfiedRate, exceedRate));
    }

    /// <summary>投料/流转状态 4 档：0=未投料 1=部分 2=满足 3=超量（阈值全部来自配置表 `MaterialPlanStatus`）</summary>
    private static int EvaluateInputStatus(decimal ratio, decimal satisfiedRate, decimal exceedRate)
    {
        if (ratio <= 0) return 0;            // 未投料
        if (ratio > exceedRate) return 3;    // 超量
        if (ratio >= satisfiedRate) return 2; // 满足
        return 1;                            // 部分
    }

    /// <summary>
    /// 原锁类型三档判定（2026-11-13 起判据由「用料计划状态」改为「估算用料状态」）：
    /// ① <b>质量补料</b>：工单投料状态 ∈ {满足, 超量}（≥2）—— 料已投够、产出未达满足线；
    /// ② <b>执行用料</b>：投料未满足 且 估算用料状态 ∈ {满足, 超量}（≥2）；
    /// ③ <b>完善用料</b>：其余（估算用料状态 ∈ {未计划, 部分}）。
    /// <para>
    /// 前提：调用方已限定 <c>ScheduleStage == 2</c>，即工单流转状态 <c>FlowStatus ∈ {0,1}</c>（未投料 / 部分）。
    /// </para>
    /// <para>
    /// ⚠️ 全量（<c>RefreshAllAsync</c>）与增量（<c>RefreshByWorkOrderNosAsync</c>）两路径**共用本方法**，防口径漂移。
    /// </para>
    /// </summary>
    private static string BuildRawMaterialLockRemark(int inputStatus, int estimatedInputStatus)
        => inputStatus >= 2
            ? RawMaterialLockRemarkKeys.QualityReplenish
            : estimatedInputStatus >= 2
                ? RawMaterialLockRemarkKeys.ExecutePlan
                : RawMaterialLockRemarkKeys.ImprovePlan;

    /// <summary>
    /// 是否为外购/库存投料批次：其重量已由成品采购计划扣减（产能工量主公式），
    /// 批次投料完成后不再经 completedOutput 重复扣减，否则外购重量被扣除两次造成负值低估。
    /// ⚠️ 判定条件中含 ProductionTypeKeys.Inventory（库存投料批次）——用料计划的「库存使用」已删除，
    /// 该分支的扣减依据仅剩成品采购；是否继续排除库存投料批次待确认（当前行为保持不变）。
    /// </summary>
    private static bool IsExternalOrStockBatch(ProductionBatch b)
        => b.ProductionType == ProductionTypeKeys.OutsourcedPurchased || b.ProductionType == ProductionTypeKeys.Inventory;

    /// <summary>流程名归一：经配置别名映射归一为稳定 ProcessKey（未知值按 ProcessKeys.ToKey 兜底）</summary>
    private static string NormalizeProcessName(string? value, IReadOnlyDictionary<string, string>? processAliasMap)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var v = value.Trim();
        if (processAliasMap != null && processAliasMap.TryGetValue(v, out var key) && !string.IsNullOrEmpty(key))
            return key;
        return ProcessKeys.ToKey(v) ?? v;
    }

    /// <summary>
    /// 是否计入「生产活动批次」（决定工单执行阶段落 3 生产执行 / 4 成品检验）。
    /// 2026-12-21：未产(None) 批次若纯粹只有「成检」生产模式 → 属成品检验部门工作，不计入生产活动；
    /// 其余未产（含无生产模式）与在产/暂停仍计入。流程名经别名映射归一后与英文 Key 比较。
    /// </summary>
    private static bool IsActiveProductionBatch(ProductionBatch b, IReadOnlyDictionary<string, string>? processAliasMap)
    {
        if (b.Status == BatchStatus.InProgress || b.Status == BatchStatus.Suspended) return true;
        if (b.Status != BatchStatus.None) return false;
        var pgs = b.ProcessGroups;
        if (pgs == null || pgs.Count == 0) return true;
        var allFinalInspection = pgs.All(pg =>
            string.Equals(NormalizeProcessName(pg.ProcessName, processAliasMap), ProcessKeys.AdditionalFinalInspection, StringComparison.OrdinalIgnoreCase));
        return !allFinalInspection;
    }

    private static bool HasAnySection(ProcessGroup pg, IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        // "在制检"和"附加成检"不计入有效生产模式，不参与理论重量扣除
        var processKey = NormalizeProcessName(pg.ProcessName, processAliasMap);
        if (string.Equals(processKey, ProcessKeys.InProcessRepair, StringComparison.OrdinalIgnoreCase)
            || string.Equals(processKey, ProcessKeys.AdditionalFinalInspection, StringComparison.OrdinalIgnoreCase))
            return false;

        return pg.ColdRolling.HasValue
            || pg.OilPipeCut.HasValue
            || pg.Degrease.HasValue
            || pg.EmulsionWash.HasValue
            || pg.UltrasonicWash.HasValue
            || pg.ClothPolish.HasValue
            || pg.BrightAnnealing.HasValue
            || pg.Solution.HasValue
            || pg.Straighten.HasValue
            || pg.CutToLength.HasValue
            || pg.ThicknessMeasure.HasValue
            || pg.Pickle.HasValue
            || pg.OuterPolish.HasValue
            || pg.InnerPolish.HasValue
            || pg.InnerGrinding.HasValue
            || pg.OuterSpotGrinding.HasValue
            || pg.SandBlasting.HasValue
            || pg.ShotBlasting.HasValue
            || pg.Inspection.HasValue
            || pg.WeldingHead.HasValue
            || pg.Welding.HasValue
            || pg.Lubrication.HasValue
            || pg.Packing.HasValue
            || pg.Warehouse.HasValue
            || pg.Extra1.HasValue
            || pg.Extra2.HasValue
            // 6 个库内自定义工段（2026-09-27 提升为一等工段）
            || pg.ColdDraw.HasValue
            || pg.EndCutting.HasValue
            || pg.InspectionSpare1.HasValue
            || pg.InspectionSpare2.HasValue
            || pg.Chamfering.HasValue
            || pg.OtherDeformation.HasValue
            // 检验项（7 项；第 8 项「表检」= Inspection，见上）
            || pg.PMIInspection.HasValue
            || pg.Endoscopy.HasValue
            || pg.HydrostaticPressure.HasValue
            || pg.UnderwaterPneumatic.HasValue
            || pg.EddyCurrent.HasValue
            || pg.Ultrasonic.HasValue
            || pg.PortColoring.HasValue;
    }

    private static void ComputeWorkOrderInputAggregation(
        List<WorkOrderExecutionSummary> summaries, List<WoEntity> workOrders,
        decimal supplySatisfiedRate, decimal fixedSatisfied, decimal nonFixedSatisfied, decimal planExecLowerBound)
    {
        var woDict = workOrders.ToDictionary(wo => wo.Id);

        // 按工单号逐行计算（原主号级分组聚合已取消，每工单自成一组）
        var workOrderGroups = summaries
            .Where(s => woDict.ContainsKey(s.WorkOrderId))
            .Select(s => new { Summary = s, WorkOrder = woDict[s.WorkOrderId] })
            .GroupBy(x => x.Summary.WorkOrderId)
            .ToList();

        foreach (var group in workOrderGroups)
        {
            var groupSummaries = group.Select(g => g.Summary).ToList();

            // Group 3 的工单级用料计划（计划用料成品比/状态）已从 WorkOrderListSummary 预读，不再重算

            // Group 3: 工单级计划执行状态（4 档：0=无计划 1=未执行 2=执行中 3=计划落实）
            // 本工单的 G4~G8 计划量/现可量（到货量口径）按比例判定
            var totalPlan = groupSummaries.Sum(s => s.PiercingPlanWeight + s.SemiPlanWeight + s.FinishPlanWeight
               );
            var totalAvail = groupSummaries.Sum(s => s.PiercingSubInWeight + s.SemiInWeight + s.FinishInWeight
               );
            var totalMissing = Math.Max(0m, totalPlan - totalAvail);

            int planExec;
            if (totalPlan <= 0) planExec = 0;                                      // 无计划
            else if (totalAvail <= 0) planExec = 1;                                // 未执行
            else if (totalMissing / totalPlan <= 1 - planExecLowerBound) planExec = 3;  // 计划落实（缺口≤3%）
            else planExec = 2;                                                           // 执行中
            foreach (var s in groupSummaries) s.MaterialPlanExecutionStatus = planExec;

            // G4 估算用料状态：按「估算投料总比」判定，与「用料计划状态」共用 PlanRateCalculator.EvaluateStatus
            // （阈值全部来自配置表 MaterialPlanStatus 分类；成品比已是成品侧口径，不再做损耗折算）
            // 2026-12-30：总比 = F 工单流转比 + S 免检转入 + R 未投料·计划内（未购料成品比 + 已购未投料成品比，服务端落库）+ U 库料未开卡 + E 有效委外制成比
            foreach (var s in groupSummaries)
            {
                var remainingPlanRate = MaterialPlanEstimateHelper.ComputeEstimatedPendingRate(
                    s.UnpurchasedMaterialPlanRate, s.PurchasedPendingMaterialPlanRate);
                var unopenedPendingRate = MaterialPlanEstimateHelper.ComputeUnopenedPendingRate(
                    s.TotalWeight, s.InventoryOutUnopenedWeight);
                // 委外制成比（生产侧优先，否则检验侧）：与 DTO / EF 表达式同源（编译委托）
                var effectiveSubProdMadeRatio = MaterialPlanExecutionExpressions.EffectiveSubProdMadeRatioFunc(s);

                var estimatedRatio = MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(
                    s.FlowOutputRatio, s.OrderExemptTransferRatio ?? 0m,
                    remainingPlanRate, unopenedPendingRate, effectiveSubProdMadeRatio);

                s.EstimatedInputStatus = (int)PlanRateCalculator.EvaluateStatus(
                    estimatedRatio, s.LengthStatus.IsFixedFamily(),
                    fixedSatisfied, nonFixedSatisfied, supplySatisfiedRate);
            }
        }
    }

    /// <summary>
    /// 批量构建「工单号 → 最大到料日期」：G4~G6 的仓库进库（InventoryBatch）按来源单号（采购单/委外单）映射回工单号，
    /// 取该工单所有来源进库批次 InboundDate 的最大值。仅统计 SourceOrderNo 非空的进库批次（委外/荒管/成品均有来源单号）。
    /// </summary>
    private async Task<Dictionary<string, DateTime>> BuildArrivalDateByWorkOrderNoAsync(
        List<PurchaseOrder> allPurchaseOrders, List<SubcontractReturnItem> returnItems)
    {
        // 来源单号 → 工单号（采购单按 OrderNo，委外按 ReturnItem 冗余的 OrderNo）
        var sourceOrderToWoNo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var po in allPurchaseOrders)
        {
            if (string.IsNullOrEmpty(po.OrderNo) || string.IsNullOrEmpty(po.SourceWorkOrderNo)) continue;
            sourceOrderToWoNo[po.OrderNo] = po.SourceWorkOrderNo;
        }
        foreach (var ri in returnItems)
        {
            if (string.IsNullOrEmpty(ri.OrderNo) || string.IsNullOrEmpty(ri.SourceWorkOrderNo)) continue;
            sourceOrderToWoNo[ri.OrderNo] = ri.SourceWorkOrderNo;
        }

        var result = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        if (sourceOrderToWoNo.Count == 0) return result;

        var sourceOrderNos = sourceOrderToWoNo.Keys.ToList();
        var arrivalDates = await _context.InventoryBatches
            .AsNoTracking()
            .Where(ib => ib.SourceOrderNo != null && sourceOrderNos.Contains(ib.SourceOrderNo))
            .Select(ib => new { ib.SourceOrderNo, ib.InboundDate })
            .ToListAsync();

        foreach (var a in arrivalDates)
        {
            if (string.IsNullOrEmpty(a.SourceOrderNo) || !sourceOrderToWoNo.TryGetValue(a.SourceOrderNo, out var woNo)) continue;
            if (result.TryGetValue(woNo, out var cur))
            {
                if (a.InboundDate > cur) result[woNo] = a.InboundDate;
            }
            else
            {
                result[woNo] = a.InboundDate;
            }
        }
        return result;
    }

    /// <summary>G4~G6 新增口径（出库量/出库三档）的辅助聚合结果，两条刷新路径共用</summary>
    private sealed class G4G8AuxData
    {
        /// <summary>工单号 → 分层(4=穿孔 5=荒管 6=成品采购) → 出库量(kg)</summary>
        public Dictionary<string, Dictionary<int, decimal>> OutWeightByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>工单号 → 分层 → 出库本工单未开卡(kg)：未开卡，且出库单工单号 = 入库批工单号</summary>
        public Dictionary<string, Dictionary<int, decimal>> SelfUnopenedByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>工单号 → 分层 → 出库挪用其它未开卡(kg)：未开卡，且出库单工单号 ≠ 入库批工单号（含空/「非工单」）</summary>
        public Dictionary<string, Dictionary<int, decimal>> OtherUnopenedByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>工单号 → 分层 → 出库本工单使用(kg)</summary>
        public Dictionary<string, Dictionary<int, decimal>> SelfUsedByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>工单号 → 分层 → 出库挪用其它(kg)</summary>
        public Dictionary<string, Dictionary<int, decimal>> OtherUsedByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>工单号 → 分层 → 到料批在库剩余重量合计(kg)（生产领用-到料未出库，2026-11-25 改读 RemainingWeight）</summary>
        public Dictionary<string, Dictionary<int, decimal>> PendingOutByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>工单号 → 分层 → 非生产领用出库合计(kg)（除 ProductionPick 外的所有出库类型）</summary>
        public Dictionary<string, Dictionary<int, decimal>> NonPickOutByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>工单号 → 分层 → 委外制成品已发原料合计(kg)（OutboundType=SubcontractManufacturingOut，用于已投料侧，按链去重后计入）</summary>
        public Dictionary<string, Dictionary<int, decimal>> SubMfgRawByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);

        public decimal GetPendingOut(string woNo, int stream) =>
            PendingOutByWoNo.TryGetValue(woNo, out var m) && m.TryGetValue(stream, out var w) ? w : 0m;

        public decimal GetNonPickOut(string woNo, int stream) =>
            NonPickOutByWoNo.TryGetValue(woNo, out var m) && m.TryGetValue(stream, out var w) ? w : 0m;

        public decimal GetSubMfgRaw(string woNo, int stream) =>
            SubMfgRawByWoNo.TryGetValue(woNo, out var m) && m.TryGetValue(stream, out var w) ? w : 0m;

        public void AddPendingOut(string woNo, int stream, decimal weight) =>
            Add(PendingOutByWoNo, woNo, stream, weight);

        public void AddNonPickOut(string woNo, int stream, decimal weight) =>
            Add(NonPickOutByWoNo, woNo, stream, weight);

        public void AddSubMfgRaw(string woNo, int stream, decimal weight) =>
            Add(SubMfgRawByWoNo, woNo, stream, weight);

        public decimal GetOutWeight(string woNo, int stream) =>
            OutWeightByWoNo.TryGetValue(woNo, out var m) && m.TryGetValue(stream, out var w) ? w : 0m;

        public decimal GetSelfUnopened(string woNo, int stream) =>
            SelfUnopenedByWoNo.TryGetValue(woNo, out var m) && m.TryGetValue(stream, out var w) ? w : 0m;

        public decimal GetOtherUnopened(string woNo, int stream) =>
            OtherUnopenedByWoNo.TryGetValue(woNo, out var m) && m.TryGetValue(stream, out var w) ? w : 0m;

        public decimal GetSelfUsed(string woNo, int stream) =>
            SelfUsedByWoNo.TryGetValue(woNo, out var m) && m.TryGetValue(stream, out var w) ? w : 0m;

        public decimal GetOtherUsed(string woNo, int stream) =>
            OtherUsedByWoNo.TryGetValue(woNo, out var m) && m.TryGetValue(stream, out var w) ? w : 0m;

        public void AddOutWeight(string woNo, int stream, decimal weight) =>
            Add(OutWeightByWoNo, woNo, stream, weight);

        public void AddSelfUnopened(string woNo, int stream, decimal weight) =>
            Add(SelfUnopenedByWoNo, woNo, stream, weight);

        public void AddOtherUnopened(string woNo, int stream, decimal weight) =>
            Add(OtherUnopenedByWoNo, woNo, stream, weight);

        public void AddSelfUsed(string woNo, int stream, decimal weight) =>
            Add(SelfUsedByWoNo, woNo, stream, weight);

        public void AddOtherUsed(string woNo, int stream, decimal weight) =>
            Add(OtherUsedByWoNo, woNo, stream, weight);

        private static void Add(Dictionary<string, Dictionary<int, decimal>> target, string woNo, int stream, decimal weight)
        {
            if (!target.TryGetValue(woNo, out var m))
                target[woNo] = m = new Dictionary<int, decimal>();
            m[stream] = m.GetValueOrDefault(stream) + weight;
        }
    }

    /// <summary>
    /// 构建 G4~G6 新增口径的辅助聚合：仓库到料批（圆棒委外回收 / 采购入库）→ 生产领用出库量 + 出库四档。
    /// 归属口径（2026-11-25）：一律按 <c>入库批工单号</c> 归属，与该批由哪条出库记录、被哪个工单领走无关。
    /// 这样「同一批被部分料改到其它工单」时，出库量仍整体留在来料工单行，不会从原工单的「到料未出库」里凭空消失，
    /// 也不会在领用工单行重复计量（领用方只体现 G7「库料使用」）。
    /// 出库量与其所属档位归属同一工单，保证每工单「①本工单未开卡 + ②挪用其它未开卡 + ③本工单使用 + ④挪用其它 ≡ 出库量」。
    /// 档位判定基准仍是入库批工单号（「本工单」= 该批当前归属工单）：未开卡看出库单工单号是否等于该批工单，已开卡看领用工艺卡工单是否等于该批工单。
    /// </summary>
    private async Task<G4G8AuxData> LoadG4G8AuxDataAsync(IEnumerable<string> workOrderNos)
    {
        var data = new G4G8AuxData();
        var woNos = workOrderNos.ToList();
        var purchaseSource = InboundSourceKeys.Purchase;
        var subcontractSource = InboundSourceKeys.Subcontract;

        // ===== G4~G6 仓库到料批 =====
        // 取数集合 = 「入库批工单号 ∈ 本批工单」：出库一律按批的归属工单统计，与出库记录上的工单号无关，
        // 因此无需再按出库记录反查批（领用方的量由 G7「库料使用」承担）。
        var arrivalBatchRows = new List<ArrivalBatchRow>();
        if (woNos.Count > 0)
        {
            foreach (var chunk in woNos.Chunk(500))
            {
                // 2026-11-16 阶段 6：旧物料类型条件改三维（原 4 类均为合格，临界成品并入成品形态）
                arrivalBatchRows.AddRange(await _context.InventoryBatches
                    .AsNoTracking()
                    .Where(ib => ib.WorkOrderNo != null
                              && chunk.Contains(ib.WorkOrderNo)
                              && ib.QualityStatus == QualityStatus.Qualified
                              && ((ib.MaterialForm == MaterialForm.RoughTube
                                   && (ib.InboundSource == subcontractSource || ib.InboundSource == purchaseSource))
                               || (ib.InboundSource == purchaseSource
                                   && (ib.MaterialForm == MaterialForm.SemiFinished
                                       || ib.MaterialForm == MaterialForm.Finished))))
                    .Select(ib => new ArrivalBatchRow
                    {
                        Id = ib.Id,
                        InventoryBatchNo = ib.InventoryBatchNo,
                        MaterialForm = ib.MaterialForm,
                        InboundSource = ib.InboundSource,
                        WorkOrderNo = ib.WorkOrderNo,
                        RemainingWeight = ib.RemainingWeight,
                    })
                    .ToListAsync());
            }

        }

        // ===== 委外制成品已发原料（按链去重后计入已投料侧）=====
        // 放宽：不受到料批白名单限制——发出原料可能来自备料成品区 / 外来成品区等非白名单批。
        // 语义 = 仓库来料有归属工单、以 SubcontractManufacturingOut 出库生产但不开卡；
        // 归属按出库单工单号，按批形态分档（与到料批 stream 同规则）。
        // ⚠️ 源批在订单成品区（FG）= 已入库临界成品再深加工，不计投料（2026-12-06 用户拍板）。
        if (woNos.Count > 0)
        {
            foreach (var chunk in woNos.Chunk(500))
            {
                var subMfgRawRows = await (
                    from o in _context.OutboundRecords.AsNoTracking()
                    join ib in _context.InventoryBatches.AsNoTracking() on o.InventoryBatchId equals ib.Id
                    where o.OutboundType == OutboundType.SubcontractManufacturingOut
                          && o.WorkOrderNo != null
                          && chunk.Contains(o.WorkOrderNo)
                          && !_context.InventoryBatches.Any(src =>
                                 src.Id == o.InventoryBatchId
                                 && src.Warehouse.Code == WarehouseCodes.FinishedGoods)
                          // 链内去重：源批本身是「委外制成品回收批」→ 已在委外制成比计过，不再重复计原料
                          && ib.InboundSource != InboundSourceKeys.SubcontractManufacturing
                    select new
                    {
                        WorkOrderNo = o.WorkOrderNo!,
                        o.OutboundWeight,
                        ib.MaterialForm,
                        ib.InboundSource,
                    })
                    .ToListAsync();

                foreach (var r in subMfgRawRows)
                {
                    var stream = r.InboundSource == subcontractSource
                        ? 4
                        : (r.MaterialForm == MaterialForm.RoughTube || r.MaterialForm == MaterialForm.SemiFinished) ? 5 : 6;
                    data.AddSubMfgRaw(r.WorkOrderNo, stream, r.OutboundWeight);
                }
            }
        }

        if (arrivalBatchRows.Count > 0)
        {
            var arrivalBatchIds = arrivalBatchRows.Select(b => b.Id).Distinct().ToList();

            // 出库单：到料批的全部出库（按 InventoryBatchId 归属，统一关联键）；
            // 生产领用(ProductionPick) → 四档分类；其它类型 → 非生产领用出库
            var outboundByBatchId = new Dictionary<int, List<ArrivalOutboundRow>>();
            foreach (var chunk in arrivalBatchIds.Chunk(1000))
            {
                var rows = await _context.OutboundRecords
                    .AsNoTracking()
                    .Where(or => chunk.Contains(or.InventoryBatchId))
                    .Select(or => new ArrivalOutboundRow
                    {
                        Id = or.Id,
                        InventoryBatchId = or.InventoryBatchId,
                        OutboundWeight = or.OutboundWeight,
                        OutboundType = or.OutboundType,
                        WorkOrderNo = or.WorkOrderNo,
                    })
                    .ToListAsync();
                foreach (var r in rows)
                {
                    if (!outboundByBatchId.TryGetValue(r.InventoryBatchId, out var list))
                        outboundByBatchId[r.InventoryBatchId] = list = new List<ArrivalOutboundRow>();
                    list.Add(r);
                }
            }

            // 新数据开卡：出库单 → 领用它的工艺卡工单号（OutboundRecordId 关联）
            var linkedPickWorkOrder = new Dictionary<long, string?>();
            // 旧数据开卡：入库批 → 历史仓库投料行（OutboundRecordId 为空）的工单 + 投料重量
            var legacyByBatchId = new Dictionary<int, List<ArrivalLegacyRow>>();
            foreach (var chunk in arrivalBatchIds.Chunk(1000))
            {
                var linkedRows = await (
                    from pbi in _context.ProductionBatchInventories.AsNoTracking()
                    join pb in _context.ProductionBatches.AsNoTracking() on pbi.ProductionBatchId equals pb.Id
                    where pbi.SourceType == BatchInputType.Warehouse
                          && pb.InputType != BatchInputType.SplitFromNumber
                          && pbi.OutboundRecordId != null
                          && pbi.InventoryBatchId != null
                          && chunk.Contains(pbi.InventoryBatchId.Value)
                    select new { pbi.OutboundRecordId, pb.WorkOrderNo })
                    .ToListAsync();
                foreach (var r in linkedRows)
                {
                    if (r.OutboundRecordId is not long pickId) continue;
                    linkedPickWorkOrder[pickId] = r.WorkOrderNo;
                }

                var legacyRows = await (
                    from pbi in _context.ProductionBatchInventories.AsNoTracking()
                    join pb in _context.ProductionBatches.AsNoTracking() on pbi.ProductionBatchId equals pb.Id
                    where pbi.SourceType == BatchInputType.Warehouse
                          && pb.InputType != BatchInputType.SplitFromNumber
                          && pbi.OutboundRecordId == null
                          && pbi.InventoryBatchId != null
                          && chunk.Contains(pbi.InventoryBatchId.Value)
                    select new ArrivalLegacyRow { InventoryBatchId = pbi.InventoryBatchId!.Value, WorkOrderNo = pb.WorkOrderNo, InputWeight = pbi.InputWeight })
                    .ToListAsync();
                foreach (var r in legacyRows)
                {
                    if (!legacyByBatchId.TryGetValue(r.InventoryBatchId, out var list))
                        legacyByBatchId[r.InventoryBatchId] = list = new List<ArrivalLegacyRow>();
                    list.Add(r);
                }
            }

            foreach (var b in arrivalBatchRows)
            {
                if (string.IsNullOrEmpty(b.WorkOrderNo)) continue;
                var stream = b.InboundSource == subcontractSource
                    ? 4
                    : (b.MaterialForm == MaterialForm.RoughTube || b.MaterialForm == MaterialForm.SemiFinished) ? 5 : 6;

                // 生产领用-到料未出库 = 到料批当前在库剩余重量（2026-11-25）。
                // 与出库记录无关：即使本批从未出库（无任何 OutboundRecord）也要计入。
                data.AddPendingOut(b.WorkOrderNo!, stream, b.RemainingWeight);

                var outs = outboundByBatchId.GetValueOrDefault(b.Id);
                if (outs == null) continue;

                var legacy = legacyByBatchId.GetValueOrDefault(b.Id);
                var hasLegacy = legacy is { Count: > 0 };
                var legacyTotalInput = hasLegacy ? legacy!.Sum(x => x.InputWeight) : 0m;

                // 旧数据兜底：本批未开卡部分按历史投料行的工单占比重新分摊到③/④。
                // 先按归属工单（= 入库批工单号）累计未开卡量，分摊结果仍归该工单，保证「四档之和 ≡ 出库量」。
                var unopenedByWoNo = new Dictionary<string, (decimal Self, decimal Other)>(StringComparer.OrdinalIgnoreCase);

                foreach (var o in outs)
                {
                    // 归属工单：一律取入库批工单号（2026-11-25）。
                    // 效果：出库量始终留在来料工单行（部分料转其它工单时也不会漏出原工单的到料未出库账）；
                    // 批的归属工单被整体转走时，其历史出库一并随批迁移到新工单。
                    var effWoNo = b.WorkOrderNo!;

                    // 非生产领用出库：除生产领料外的所有出库（销售/退货/委外/其它），
                    // 只并入本列，不参与四档分类、不计入「出库量」（出库量口径仍是生产领用）。
                    if (o.OutboundType != OutboundType.ProductionPick)
                    {
                        data.AddNonPickOut(effWoNo, stream, o.OutboundWeight);
                        continue;
                    }

                    data.AddOutWeight(effWoNo, stream, o.OutboundWeight);

                    if (!linkedPickWorkOrder.TryGetValue(o.Id, out var linkedWo))
                    {
                        // 未开卡：按出库单工单号与入库批工单号比较（①本工单未开卡 / ②挪用其它未开卡，含空与「非工单」）
                        var isSelf = !string.IsNullOrEmpty(o.WorkOrderNo)
                                     && string.Equals(o.WorkOrderNo, b.WorkOrderNo, StringComparison.OrdinalIgnoreCase);
                        if (!hasLegacy)
                        {
                            if (isSelf)
                                data.AddSelfUnopened(effWoNo, stream, o.OutboundWeight);
                            else
                                data.AddOtherUnopened(effWoNo, stream, o.OutboundWeight);
                            continue;
                        }

                        var cur = unopenedByWoNo.GetValueOrDefault(effWoNo);
                        unopenedByWoNo[effWoNo] = isSelf
                            ? (cur.Self + o.OutboundWeight, cur.Other)
                            : (cur.Self, cur.Other + o.OutboundWeight);
                        continue;
                    }

                    // 已开卡：工艺卡工单号 = 入库批工单号 → ③本工单使用；否则 → ④挪用其它
                    if (!string.IsNullOrEmpty(linkedWo) && string.Equals(linkedWo, b.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
                        data.AddSelfUsed(effWoNo, stream, o.OutboundWeight);
                    else
                        data.AddOtherUsed(effWoNo, stream, o.OutboundWeight);
                }

                // 旧数据兜底：存在 OutboundRecordId 为空的仓库投料行 → 该批整体视为已开卡（①②=0），
                // 未开卡部分按历史投料行的工单占比分摊到③/④，比例无依据（投料重合计=0）时归④
                if (!hasLegacy) continue;
                foreach (var (unopenedWoNo, unopened) in unopenedByWoNo)
                {
                    var remaining = unopened.Self + unopened.Other;
                    if (remaining <= 0m) continue;
                    if (legacyTotalInput > 0m)
                    {
                        foreach (var g in legacy!.GroupBy(x => x.WorkOrderNo ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                        {
                            var share = g.Sum(x => x.InputWeight) / legacyTotalInput * remaining;
                            if (!string.IsNullOrEmpty(g.Key) && string.Equals(g.Key, b.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
                                data.AddSelfUsed(unopenedWoNo, stream, share);
                            else
                                data.AddOtherUsed(unopenedWoNo, stream, share);
                        }
                    }
                    else
                    {
                        data.AddOtherUsed(unopenedWoNo, stream, remaining);
                    }
                }
            }
        }

        return data;
    }

    /// <summary>
    /// 构建 G7「库料使用」聚合（入方视角：本工单从仓库领用的料）。
    /// 按采购关联判定：只统计「来源入库批不属于本工单」的部分，即入库批工单号（采购/委外单来源工单号）
    /// ≠ 领用方工单号（含入库批无工单号）；入库批属于本工单的自有采购料不计库料使用，与工单是否有用料计划无关。
    /// - 未开卡：出库单记本工单（OutboundRecord.WorkOrderNo = 本工单号），尚未被任何工艺卡引用
    /// - 本工单使用：已开工艺卡（ProductionBatchInventory），且工艺卡工单号 = 本工单号
    /// 同一笔出库若已被任何工艺卡引用，一律不再计入任一工单的「未开卡」。
    /// </summary>
    private async Task<InventoryUsageData> LoadInventoryUsageDataAsync(IEnumerable<string> workOrderNos)
    {
        var data = new InventoryUsageData();
        var woNos = workOrderNos.Where(w => !string.IsNullOrEmpty(w))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (woNos.Count == 0) return data;

        // ===== 本工单使用：已开卡且工艺卡工单号 ∈ 本批工单，且来源入库批工单号 ≠ 工艺卡工单号 =====
        var openedRows = new List<OpenedWarehouseInputRow>();
        foreach (var chunk in woNos.Chunk(500))
        {
            var rows = await (
                from pbi in _context.ProductionBatchInventories.AsNoTracking()
                join pb in _context.ProductionBatches.AsNoTracking() on pbi.ProductionBatchId equals pb.Id
                where pbi.SourceType == BatchInputType.Warehouse
                      && pbi.InventoryBatchId != null
                      && pb.InputType != BatchInputType.SplitFromNumber
                      && chunk.Contains(pb.WorkOrderNo)
                select new OpenedWarehouseInputRow
                {
                    WorkOrderNo = pb.WorkOrderNo,
                    InventoryBatchId = pbi.InventoryBatchId!.Value,
                    InputWeight = pbi.InputWeight,
                    InputQuantity = pbi.InputQuantity,
                    ProductionRatio = pb.ProductionRatio,
                })
                .ToListAsync();
            openedRows.AddRange(rows);
        }

        if (openedRows.Count > 0)
        {
            var batchIds = openedRows.Select(r => r.InventoryBatchId).Distinct().ToList();
            var sourceInfoByBatchId = new Dictionary<int, (string? WorkOrderNo, string? WarehouseCode)>();
            foreach (var chunk in batchIds.Chunk(1000))
            {
                var rows = await _context.InventoryBatches.AsNoTracking()
                    .Where(ib => chunk.Contains(ib.Id))
                    .Select(ib => new { ib.Id, ib.WorkOrderNo, WarehouseCode = ib.Warehouse.Code })
                    .ToListAsync();
                foreach (var r in rows) sourceInfoByBatchId[r.Id] = (r.WorkOrderNo, r.WarehouseCode);
            }

            foreach (var r in openedRows)
            {
                if (!sourceInfoByBatchId.TryGetValue(r.InventoryBatchId, out var src)) continue;
                // 源批在订单成品区（FG）= 已入库临界成品再深加工，不计投料（2026-12-06 用户拍板）
                if (src.WarehouseCode == WarehouseCodes.FinishedGoods) continue;
                // 按采购关联：来源入库批属于本工单（入库批工单号 = 采购/委外单来源工单号 = 领用工单号）→ 本工单自有料，不属于「库料使用」
                if (!string.IsNullOrEmpty(src.WorkOrderNo)
                    && string.Equals(src.WorkOrderNo, r.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
                    continue;
                // 支数按工艺卡制成倍数折算（ProductionRatio ≤ 0 按 1），定尺族计划外投料率用
                var ratio = r.ProductionRatio > 0 ? r.ProductionRatio : 1;
                data.AddSelfUsed(r.WorkOrderNo, r.InputWeight, r.InputQuantity * ratio);
            }
        }

        // ===== 未开卡：出库单记本工单，且未被任何工艺卡引用 =====
        var openedOutboundIds = (await _context.ProductionBatchInventories.AsNoTracking()
            .Where(pbi => pbi.SourceType == BatchInputType.Warehouse && pbi.OutboundRecordId != null)
            .Select(pbi => pbi.OutboundRecordId!.Value)
            .ToListAsync()).ToHashSet();

        var pickRows = new List<InventoryUsagePickRow>();
        foreach (var chunk in woNos.Chunk(500))
        {
            var rows = await _context.OutboundRecords.AsNoTracking()
                .Where(o => o.OutboundType == OutboundType.ProductionPick
                         && o.WorkOrderNo != null
                         && chunk.Contains(o.WorkOrderNo))
                .Select(o => new InventoryUsagePickRow
                {
                    Id = o.Id,
                    InventoryBatchId = o.InventoryBatchId,
                    WorkOrderNo = o.WorkOrderNo,
                    OutboundWeight = o.OutboundWeight,
                    OutboundQuantity = o.OutboundQuantity,
                    OutboundDate = o.OutboundDate,
                })
                .ToListAsync();
            pickRows.AddRange(rows);
        }

        if (pickRows.Count > 0)
        {
            var pickBatchIds = pickRows.Select(r => r.InventoryBatchId).Distinct().ToList();
            var pickSourceInfoByBatchId = new Dictionary<int, (string? WorkOrderNo, string? WarehouseCode)>();
            foreach (var chunk in pickBatchIds.Chunk(1000))
            {
                var rows = await _context.InventoryBatches.AsNoTracking()
                    .Where(ib => chunk.Contains(ib.Id))
                    .Select(ib => new { ib.Id, ib.WorkOrderNo, WarehouseCode = ib.Warehouse.Code })
                    .ToListAsync();
                foreach (var r in rows) pickSourceInfoByBatchId[r.Id] = (r.WorkOrderNo, r.WarehouseCode);
            }

            foreach (var r in pickRows)
            {
                if (r.WorkOrderNo is null) continue;
                data.SetMaxOutboundDate(r.WorkOrderNo, r.OutboundDate);
                if (openedOutboundIds.Contains(r.Id)) continue;
                if (!pickSourceInfoByBatchId.TryGetValue(r.InventoryBatchId, out var src)) continue;
                // 源批在订单成品区（FG）= 已入库临界成品再深加工，不计投料（2026-12-06 用户拍板）
                if (src.WarehouseCode == WarehouseCodes.FinishedGoods) continue;
                // 按采购关联：来源入库批属于本工单（入库批工单号 = 采购/委外单来源工单号 = 出库单工单号）→ 本工单自有料，不属于「库料使用」
                if (!string.IsNullOrEmpty(src.WorkOrderNo)
                    && string.Equals(src.WorkOrderNo, r.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
                    continue;
                data.AddUnopened(r.WorkOrderNo, r.OutboundWeight, r.OutboundQuantity);
            }
        }

        return data;
    }

    /// <summary>
    /// 构建 G9「批号拆分投料」聚合：工时卡（ProductionBatch）工单号 → SourceType=SplitFromNumber 的投料重量合计（支数按工艺卡制成倍数折算）。
    /// 源批次恒为「非工单」，故只按使用方工单号归集，无未开卡/挪用维度。
    /// 回退：Excel 直传工艺卡等「无任何投料来源明细」的批次按批次头领料支数/重量计入（判据=该批次明细零行，有明细的批次头=明细汇总，不能再回退否则双计）。
    /// </summary>
    private async Task<Dictionary<string, (decimal Weight, int Quantity)>> LoadSplitInputDataAsync(IEnumerable<string> workOrderNos)
    {
        var result = new Dictionary<string, (decimal Weight, int Quantity)>(StringComparer.OrdinalIgnoreCase);
        var woNos = workOrderNos.Where(w => !string.IsNullOrEmpty(w))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (woNos.Count == 0) return result;

        var rows = new List<(string WoNo, decimal Weight, int Quantity)>();
        foreach (var chunk in woNos.Chunk(500))
        {
            var chunkRows = await (
                from pbi in _context.ProductionBatchInventories.AsNoTracking()
                join pb in _context.ProductionBatches.AsNoTracking() on pbi.ProductionBatchId equals pb.Id
                where pbi.SourceType == BatchInputType.SplitFromNumber
                      && chunk.Contains(pb.WorkOrderNo)
                select new { pb.WorkOrderNo, pbi.InputWeight, pbi.InputQuantity, pb.ProductionRatio })
                .ToListAsync();
            rows.AddRange(chunkRows.Select(r =>
            {
                // 支数按工艺卡制成倍数折算（ProductionRatio ≤ 0 按 1），定尺族计划外投料率用
                var ratio = r.ProductionRatio > 0 ? r.ProductionRatio : 1;
                return (r.WorkOrderNo, r.InputWeight, r.InputQuantity * ratio);
            }));
        }

        // 回退：无任何投料来源明细的批次（如 Excel 直传工艺卡）→ 按批次头「领料支数×制成倍数 / 领料重量」计入
        foreach (var chunk in woNos.Chunk(500))
        {
            var headerRows = await (
                from pb in _context.ProductionBatches.AsNoTracking()
                where chunk.Contains(pb.WorkOrderNo)
                      && pb.InputType == BatchInputType.SplitFromNumber
                      && ((pb.InputQuantity ?? 0) > 0 || (pb.InputWeight ?? 0) > 0)
                      && !_context.ProductionBatchInventories.Any(pbi => pbi.ProductionBatchId == pb.Id)
                select new { pb.WorkOrderNo, pb.InputWeight, pb.InputQuantity, pb.ProductionRatio })
                .ToListAsync();
            rows.AddRange(headerRows.Select(r =>
            {
                var ratio = r.ProductionRatio > 0 ? r.ProductionRatio : 1;
                return (r.WorkOrderNo, r.InputWeight ?? 0m, (r.InputQuantity ?? 0) * ratio);
            }));
        }

        foreach (var r in rows)
        {
            if (string.IsNullOrEmpty(r.WoNo)) continue;
            var cur = result.GetValueOrDefault(r.WoNo);
            result[r.WoNo] = (cur.Weight + r.Weight, cur.Quantity + r.Quantity);
        }
        return result;
    }

    /// <summary>G7 库料使用聚合结果（入方视角）</summary>
    private sealed class InventoryUsageData
    {
        /// <summary>工单号 → 库料使用·未开卡(kg)</summary>
        private Dictionary<string, decimal> UnopenedByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>工单号 → 库料使用·本工单使用(kg)</summary>
        private Dictionary<string, decimal> SelfUsedByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>工单号 → 库料使用·未开卡(支)</summary>
        private Dictionary<string, int> UnopenedQtyByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>工单号 → 库料使用·本工单使用(支)</summary>
        private Dictionary<string, int> SelfUsedQtyByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>工单号 → 本工单生产领用出库的最大出库日期</summary>
        private Dictionary<string, DateTime> MaxOutboundDateByWoNo { get; } = new(StringComparer.OrdinalIgnoreCase);

        public decimal GetUnopened(string woNo) => UnopenedByWoNo.TryGetValue(woNo, out var w) ? w : 0m;

        public decimal GetSelfUsed(string woNo) => SelfUsedByWoNo.TryGetValue(woNo, out var w) ? w : 0m;

        public int GetUnopenedQuantity(string woNo) => UnopenedQtyByWoNo.TryGetValue(woNo, out var q) ? q : 0;

        public int GetSelfUsedQuantity(string woNo) => SelfUsedQtyByWoNo.TryGetValue(woNo, out var q) ? q : 0;

        public DateTime? GetMaxOutboundDate(string woNo) =>
            MaxOutboundDateByWoNo.TryGetValue(woNo, out var d) ? d : null;

        public void AddUnopened(string woNo, decimal weight, int quantity)
        {
            UnopenedByWoNo[woNo] = UnopenedByWoNo.GetValueOrDefault(woNo) + weight;
            UnopenedQtyByWoNo[woNo] = UnopenedQtyByWoNo.GetValueOrDefault(woNo) + quantity;
        }

        public void AddSelfUsed(string woNo, decimal weight, int quantity)
        {
            SelfUsedByWoNo[woNo] = SelfUsedByWoNo.GetValueOrDefault(woNo) + weight;
            SelfUsedQtyByWoNo[woNo] = SelfUsedQtyByWoNo.GetValueOrDefault(woNo) + quantity;
        }

        public void SetMaxOutboundDate(string woNo, DateTime date)
        {
            if (!MaxOutboundDateByWoNo.TryGetValue(woNo, out var cur) || date > cur)
                MaxOutboundDateByWoNo[woNo] = date;
        }
    }

    /// <summary>G7 已开卡仓库投料行投影</summary>
    private sealed class OpenedWarehouseInputRow
    {
        public string WorkOrderNo { get; set; } = null!;
        public int InventoryBatchId { get; set; }
        public decimal InputWeight { get; set; }
        public int InputQuantity { get; set; }
        /// <summary>工艺卡制成倍数（ProductionBatch.ProductionRatio），折算计划外投料率的支数用</summary>
        public int ProductionRatio { get; set; }
    }

    /// <summary>G7 出库单投影行</summary>
    private sealed class InventoryUsagePickRow
    {
        public long Id { get; set; }
        public int InventoryBatchId { get; set; }
        public string? WorkOrderNo { get; set; }
        public decimal OutboundWeight { get; set; }
        public int OutboundQuantity { get; set; }
        public DateTime OutboundDate { get; set; }
    }

    /// <summary>G4~G6 仓库到料批投影行</summary>
    private sealed class ArrivalBatchRow
    {
        public int Id { get; set; }
        public string InventoryBatchNo { get; set; } = null!;
        public MaterialForm? MaterialForm { get; set; }
        public string InboundSource { get; set; } = null!;
        public string? WorkOrderNo { get; set; }
        /// <summary>当前在库剩余重量（生产领用-到料未出库直接取此值）</summary>
        public decimal RemainingWeight { get; set; }
    }

    /// <summary>G4~G6 到料批对应的出库单投影行（生产领用 / 非生产领用两类共用）</summary>
    private sealed class ArrivalOutboundRow
    {
        public long Id { get; set; }
        public int InventoryBatchId { get; set; }
        public decimal OutboundWeight { get; set; }
        /// <summary>出库类型：仅 ProductionPick 参与四档分类，其余计入「非生产领用出库」</summary>
        public OutboundType OutboundType { get; set; }
        /// <summary>出库单工单号（用于未开卡行区分「本工单未开卡 / 挪用其它未开卡」）</summary>
        public string? WorkOrderNo { get; set; }
    }

    /// <summary>G4~G6 到料批对应的历史仓库投料行投影（OutboundRecordId 为空，仅用于旧数据兜底分摊）</summary>
    private sealed class ArrivalLegacyRow
    {
        public int InventoryBatchId { get; set; }
        public string? WorkOrderNo { get; set; }
        public decimal InputWeight { get; set; }
    }

    /// <summary>
    /// 计算订单级入库状态
    /// 订单级：按工单入库状态（WoWarehousingStatus）上卷（全部无入库→0；全部达成（完结/超额）→2；否则→1）
    /// </summary>
    private static void ComputeWarehousingAggregation(
        List<WorkOrderExecutionSummary> summaries, List<WoEntity> workOrders)
    {
        var woDict = workOrders.ToDictionary(wo => wo.Id);

        // 按 SalesOrderNo 分组 → 订单级：从工单入库状态上卷（全0→0；全达成(2/3)→2；否则→1）
        var orderGroups = summaries
            .Where(s => woDict.ContainsKey(s.WorkOrderId))
            .Select(s => new { Summary = s, WorkOrder = woDict[s.WorkOrderId] })
            .GroupBy(x => x.WorkOrder.SalesOrderNo)
            .ToList();

        foreach (var group in orderGroups)
        {
            var groupSummaries = group.Select(g => g.Summary).ToList();
            var woStatuses = groupSummaries.Select(s => s.WoWarehousingStatus).Distinct().ToList();

            int orderStatus;
            if (woStatuses.All(st => st == 0))
                orderStatus = 0; // 全部无入库
            else if (woStatuses.All(st => st == 2 || st == 3))
                orderStatus = 2; // 全部达成（完结/超额）
            else
                orderStatus = 1; // 入库部分

            foreach (var s in groupSummaries)
                s.OrderWarehousingStatus = orderStatus;
        }
    }

    /// <summary>
    /// 计算 Group「成品入库」列（工单级，全量/增量刷新共用）。口径（2026-11-26 / 2026-12-06 用户拍板）：
    /// <list type="bullet">
    /// <item>订单成品 / 临界成品：订单成品区（FG）合格成品批，按 <see cref="OrderMatchHelper.Resolve"/>（批次制造状态 vs 本工单交态）拆分；</item>
    /// <item>两组再按入库来源二分：<see cref="InboundSourceKeys.ExemptTransferIn">免检转入</see> → 免检转入入库，其余 → 检验入库；</item>
    /// <item>工单入库状态 / 有效入库比：完工基数 = 订单成品检验入库 + 订单成品免检转入入库，临界成品不计（定尺按支数、非定尺按重量）。</item>
    /// </list>
    /// </summary>
    private static void ComputeWarehousing(
        WorkOrderExecutionSummary summary,
        WoEntity wo,
        List<InventoryBatch>? fgBatches,
        decimal completeRatio,
        decimal completeDeviation,
        decimal completeOverRatio)
    {
        int orderQty = 0, orderEtQty = 0, criticalQty = 0, criticalEtQty = 0;
        decimal orderWeight = 0m, orderEtWeight = 0m, criticalWeight = 0m, criticalEtWeight = 0m;
        DateTime? orderStart = null, orderEnd = null, orderEtStart = null, orderEtEnd = null,
                   criticalStart = null, criticalEnd = null, criticalEtStart = null, criticalEtEnd = null;

        if (fgBatches is { Count: > 0 })
        {
            foreach (var ib in fgBatches)
            {
                var match = OrderMatchHelper.Resolve(
                    ib.MaterialForm,
                    wo.WorkOrderNo,
                    ParseDeliveryState(ib.ManufacturingStatus),
                    ib.ManufacturingStatusAppendix,
                    wo.DeliveryState,
                    wo.DeliveryStateAppendix);
                if (match is null) continue;

                var isExemptTransfer = string.Equals(
                    ib.InboundSource, InboundSourceKeys.ExemptTransferIn, StringComparison.OrdinalIgnoreCase);

                if (match == OrderMatch.Order)
                {
                    if (isExemptTransfer)
                    {
                        orderEtQty += ib.InitialQuantity;
                        orderEtWeight += ib.InitialWeight;
                        if (orderEtStart is null || ib.InboundDate < orderEtStart) orderEtStart = ib.InboundDate;
                        if (orderEtEnd is null || ib.InboundDate > orderEtEnd) orderEtEnd = ib.InboundDate;
                    }
                    else
                    {
                        orderQty += ib.InitialQuantity;
                        orderWeight += ib.InitialWeight;
                        if (orderStart is null || ib.InboundDate < orderStart) orderStart = ib.InboundDate;
                        if (orderEnd is null || ib.InboundDate > orderEnd) orderEnd = ib.InboundDate;
                    }
                }
                else if (match == OrderMatch.Critical)
                {
                    if (isExemptTransfer)
                    {
                        criticalEtQty += ib.InitialQuantity;
                        criticalEtWeight += ib.InitialWeight;
                        if (criticalEtStart is null || ib.InboundDate < criticalEtStart) criticalEtStart = ib.InboundDate;
                        if (criticalEtEnd is null || ib.InboundDate > criticalEtEnd) criticalEtEnd = ib.InboundDate;
                    }
                    else
                    {
                        criticalQty += ib.InitialQuantity;
                        criticalWeight += ib.InitialWeight;
                        if (criticalStart is null || ib.InboundDate < criticalStart) criticalStart = ib.InboundDate;
                        if (criticalEnd is null || ib.InboundDate > criticalEnd) criticalEnd = ib.InboundDate;
                    }
                }
            }
        }

        summary.OrderInboundQty = orderQty;
        summary.OrderInboundWeight = orderWeight;
        summary.OrderInboundStartDate = orderStart;
        summary.OrderInboundEndDate = orderEnd;
        summary.OrderExemptTransferQty = orderEtQty;
        summary.OrderExemptTransferWeight = orderEtWeight;
        summary.OrderExemptTransferStartDate = orderEtStart;
        summary.OrderExemptTransferEndDate = orderEtEnd;
        summary.CriticalInboundQty = criticalQty;
        summary.CriticalInboundWeight = criticalWeight;
        summary.CriticalInboundStartDate = criticalStart;
        summary.CriticalInboundEndDate = criticalEnd;
        summary.CriticalExemptTransferQty = criticalEtQty;
        summary.CriticalExemptTransferWeight = criticalEtWeight;
        summary.CriticalExemptTransferStartDate = criticalEtStart;
        summary.CriticalExemptTransferEndDate = criticalEtEnd;

        // 有效入库汇总（订单成品检验入库 + 订单成品免检转入入库，临界不计）；
        // WarehousingEndDate 供订单完成日使用
        var effectiveQty = orderQty + orderEtQty;
        var effectiveWeight = orderWeight + orderEtWeight;
        summary.WarehousingStartDate = new[] { orderStart, orderEtStart }.Min();
        summary.WarehousingTotalQty = effectiveQty;
        summary.WarehousingTotalWeight = effectiveWeight;
        summary.WarehousingEndDate = new[] { orderEnd, orderEtEnd }.Max();

        // 工单入库状态（4 档：0=无入库 1=入库部分 2=入库完结 3=入库超额；定尺按支数、非定尺按重量）
        var isFixed = summary.LengthStatus.IsFixedFamily();
        bool isOver;
        bool isComplete;
        if (isFixed)
        {
            isOver = effectiveQty > wo.TotalQuantity;
            isComplete = effectiveQty == wo.TotalQuantity;
        }
        else
        {
            isOver = effectiveWeight > wo.TotalWeight * completeOverRatio;
            isComplete = effectiveWeight >= wo.TotalWeight * completeRatio
                      && effectiveWeight >= wo.TotalWeight - completeDeviation;
        }

        summary.WoWarehousingStatus = (effectiveQty == 0 && effectiveWeight == 0)
            ? 0 : isOver ? 3 : isComplete ? 2 : 1;

        // 比例（百分数，2 位；分母 0 → null）
        summary.EffectiveInboundRatio = CalcInboundRatio(effectiveQty, effectiveWeight, wo, isFixed);
        summary.OrderInboundRatio = CalcInboundRatio(orderQty, orderWeight, wo, isFixed);
        summary.OrderExemptTransferRatio = CalcInboundRatio(orderEtQty, orderEtWeight, wo, isFixed);
        summary.CriticalInboundRatio = CalcInboundRatio(criticalQty, criticalWeight, wo, isFixed);
        summary.CriticalExemptTransferRatio = CalcInboundRatio(criticalEtQty, criticalEtWeight, wo, isFixed);
    }

    /// <summary>计算入库工单比(%)：定尺按支数、非定尺按重量；分母 0 → null。</summary>
    private static decimal? CalcInboundRatio(int qty, decimal weight, WoEntity wo, bool isFixed)
    {
        if (isFixed)
            return wo.TotalQuantity > 0 ? Math.Round((decimal)qty / wo.TotalQuantity * 100m, 2) : null;
        return wo.TotalWeight > 0 ? Math.Round(weight / wo.TotalWeight * 100m, 2) : null;
    }

    /// <summary>
    /// 委外制成比(%) 单值（生产侧优先，无生产侧取检验侧；均无 → null）。
    /// 完成态「实际回收量替换计划量」已在 <see cref="FillSubcontractFinishedOrderFieldsAsync"/> 落库时写入字段，
    /// 此处只取值，不再按回收状态重算。用于「已投料比」判定与暂停前态推导。
    /// </summary>
    private static decimal? ComputeEffectiveSubProdMadeRatio(WorkOrderExecutionSummary summary)
        => summary.SubProdMadeRatio ?? summary.SubInspMadeRatio;

    /// <summary>
    /// 暂停工单（档0）的「前态档」（档2/3/4 之一）。
    /// 暂停只冻结推进、不换取值算法 → 按与 ScheduleStage 同源的判据推导「若未暂停本应处于哪一档」，
    /// 再据此取对应的工艺剩余工量与产能口径。
    /// </summary>
    private static int ComputePrePauseStage(WorkOrderExecutionSummary summary, bool hasProducingBatch, decimal rawMaterialLockInputRatio)
    {
        var subProdEnded = summary.SubProdRecoveryStatus is null
            or SubcontractOrderStatus.Completed or SubcontractOrderStatus.OverReceived;
        var effectiveInputRatio = summary.FlowOutputRatio
            + (ComputeEffectiveSubProdMadeRatio(summary) ?? 0m)
            + (summary.OrderExemptTransferRatio ?? 0m);
        return (summary.FlowStatus is 0 or 1 && effectiveInputRatio < rawMaterialLockInputRatio) ? 2
            : (!hasProducingBatch && subProdEnded) ? 4
            : 3;
    }

    /// <summary>
    /// 原料锁定时间（档2），4 类口径（2026-12-08 修正原料等待；2026-12-09 拆「等待锚点 + 生产日数」）：
    /// (1) 完全无计划 → (等待 0, 生产 D)；
    /// (2) 纯生产（有穿孔/荒管计划、无成品采购）→ (原料等待, 工艺周期 ProcessCycle〔0 兜底 D〕)；
    /// (3) 纯外购（仅成品采购）→ (计划回厂日 − 今日〔无回厂日兜底 0〕, 生产 0)；
    /// (4) 混合（生产+外购并存）→ 取较长分支：
    ///     若 原料等待 + 工艺周期 ≥ 成品等待 → (原料等待, 工艺周期)，否则 (成品等待, 生产 0)。
    /// 原料等待 = 穿孔/荒管采购计划 RequiredDate 最晚值 − 今日（无计划日兜底 0），锚定自然日；
    /// 计划回厂日 = 成品采购各行「要求到货日 ?? 计划日」的最晚值，锚定自然日；
    /// 工艺周期（ProcessCycle）为生产日，须按工作日历推进。
    /// ⚠️ 等待部分按自然日 + 生产部分按工作日，两段合算才能得到正确的预计完成日，
    ///     故输出拆为 <see cref="WorkDaysBreakdown"/>，`Total` 仍等价于原混合天数（供 TotalRemainingWorkDays 显示）。
    /// ⚠️ 产检产能由 CapacityWorkDays 按档2/3/4 取瓶颈，本方法只出「固定流转」部分，勿再加缓冲天数。
    /// </summary>
    private static WorkDaysBreakdown ComputeInputLockDays(
        WorkOrderExecutionSummary summary,
        IReadOnlyList<PurchaseFinishedPlan>? finishPlans,
        DateTime? latestRawArrival,
        int defaultProcessCycle,
        DateTime today)
    {
        var hasProductionPlan = summary.PiercingPlanWeight > 0 || summary.SemiPlanWeight > 0;
        var hasFinishPlan = summary.FinishPlanWeight > 0;

        // (1) 完全无计划
        if (!hasProductionPlan && !hasFinishPlan)
            return new WorkDaysBreakdown(0, defaultProcessCycle);

        var processCycle = summary.ProcessCycle > 0 ? summary.ProcessCycle : defaultProcessCycle;

        // 原料等待天数 = 原料最晚到货日 − 今日（过期归 0，无日归 0）
        var rawWaitDays = latestRawArrival.HasValue
            ? Math.Max(0, (latestRawArrival.Value.Date - today.Date).Days)
            : 0;

        // 计划回厂日 = 成品采购各行 (要求到货日 ?? 计划日) 最晚值
        DateTime? latestFinishArrival = null;
        if (finishPlans is { Count: > 0 })
        {
            foreach (var p in finishPlans)
            {
                var d = (p.RequiredDate ?? p.PlanDate).Date;
                if (latestFinishArrival is null || d > latestFinishArrival.Value)
                    latestFinishArrival = d;
            }
        }

        // 成品等待天数（无回厂日兜底 0）
        var finishWaitDays = latestFinishArrival.HasValue
            ? Math.Max(0, (latestFinishArrival.Value - today.Date).Days)
            : 0;

        // (2) 纯生产 = 原料等待 + 工艺周期
        if (hasProductionPlan && !hasFinishPlan)
            return new WorkDaysBreakdown(rawWaitDays, processCycle);

        // (3) 纯外购 = 成品等待（无回厂日兜底 0）
        if (hasFinishPlan && !hasProductionPlan)
            return new WorkDaysBreakdown(finishWaitDays, 0);

        // (4) 混合 = 取较长分支（数值比较仅用于选分支，不跨单位相加）
        if (rawWaitDays + processCycle >= finishWaitDays)
            return new WorkDaysBreakdown(rawWaitDays, processCycle);
        return new WorkDaysBreakdown(finishWaitDays, 0);
    }

    /// <summary>
    /// 原料最晚到货日 = 圆棒穿孔计划与荒管采购计划各行 RequiredDate 的最晚值（无计划 → null）。
    /// 用于档2 原料锁定的「原料等待天数」，⚠️ 只取生产侧两条线，勿混入成品采购（成品回厂日另算）。
    /// </summary>
    private static DateTime? ComputeLatestRawArrivalDate(
        IReadOnlyList<RoundBarPiercingPlan>? piercingPlans,
        IReadOnlyList<PurchaseSemiPlan>? semiPlans)
    {
        DateTime? latest = null;

        void Consider(DateTime d)
        {
            var day = d.Date;
            if (latest is null || day > latest.Value)
                latest = day;
        }

        if (piercingPlans is { Count: > 0 })
            foreach (var p in piercingPlans) Consider(p.RequiredDate);
        if (semiPlans is { Count: > 0 })
            foreach (var p in semiPlans) Consider(p.RequiredDate);

        return latest;
    }

    /// <summary>
    /// 委外制成品未回收剩余天数（2026-11-26）：类同「外购」，成品回厂后还需复检。
    /// 厂外加工期间视作生产时间，并入档3「固定流转」并联取大。
    /// 取未完成委外单（Sent/PartialReturned）的「要求回收日 − 今日」，过期归 0；已结束或无所属委外单 → 0。
    /// ⚠️ 未按「生产侧/检验侧」拆分：任一未完成都计入（回厂复检阶段另由检验产能承担）。
    /// </summary>
    private static int ComputeSubcontractRecoveryRemainDays(WorkOrderExecutionSummary summary)
    {
        var days = 0;

        void Consider(SubcontractOrderStatus? status, DateTime? requireDate)
        {
            if (status is SubcontractOrderStatus.Sent or SubcontractOrderStatus.PartialReturned
                && requireDate.HasValue)
            {
                var remain = (requireDate.Value.Date - DateTime.Today).Days;
                if (remain < 0) remain = 0;
                if (remain > days) days = remain;
            }
        }

        Consider(summary.SubProdRecoveryStatus, summary.SubProdRequireRecoveryDate);
        Consider(summary.SubInspRecoveryStatus, summary.SubInspRequireRecoveryDate);
        return days;
    }

    /// <summary>将库存批「制造状态」字符串解析为交货状态枚举；空/非法 → null。</summary>
    private static DeliveryState? ParseDeliveryState(string? value)
        => Enum.TryParse<DeliveryState>(value, out var ds) ? ds : null;

    /// <summary>
    /// 采购订单 → 实购成品比行（2026-12-30）：支数/重量按强制完成取实收，其余取下单值。
    /// </summary>
    private static List<(decimal? Pieces, decimal? Weight, int? InputMultiple, decimal? YieldRate)> BuildPurchaseRatioLines(
        IEnumerable<PurchaseOrder> poList)
        => poList.Select(po => (
            (decimal?)(po.IsForceCompleted ? po.ReceivedQuantity : po.Quantity),
            (decimal?)(po.IsForceCompleted ? po.ReceivedWeight : po.Weight),
            po.InputMultiple,
            po.YieldRate)).ToList();

    /// <summary>
    /// 圆棒穿孔委外子项 → 实购成品比行（2026-12-30）：支数/重量按强制完成取实收，其余取需求值。
    /// </summary>
    private static List<(decimal? Pieces, decimal? Weight, int? InputMultiple, decimal? YieldRate)> BuildSubcontractRatioLines(
        IEnumerable<SubcontractReturnItem> riList)
        => riList.Select(ri => (
            (decimal?)(ri.IsForceCompleted ? ri.ReturnedQuantity : ri.RequiredQuantity),
            ri.IsForceCompleted ? ri.ReturnedWeight : ri.RequiredWeight,
            ri.InputMultiple,
            ri.YieldRate)).ToList();

    /// <summary>
    /// G4 估算用料基数（2026-12-31 计划口径定案）：
    /// <para>①「未购量 / 未购料成品比」一律取<b>计划口径</b>（不依赖实购基数）：
    /// 未购量 = Σ三档 Max0(计划重量 − 已购重量)；未购料成品比 = Max0(计划用料成品比 − 实购成品比)。
    /// 计划不足额（计划 &lt; 需求）且已买满时，未购量 0、未购料成品比 0（不补虚到 100%，缺口如实留给计划侧体现）。</para>
    /// <para>② 无用料计划（三档计划量之和 ≤ 0）→ 未购量 0、未购料成品比 0（未计划，估算投料总比不虚高）。</para>
    /// <para>③「已购未投料成品比」取采购单实况，按三档实购单据合并的未取整基数
    /// （<see cref="PurchasePlanRatioHelper.ComputeMergedRatioBase"/>）照常计算（无实购基数 E ≤ 0 → 0）。</para>
    /// <para>⚠️ 须在全部 G4~G6 计划/实购/出库/挪用量赋值之后调用（<c>MaterialPlanRate</c> 已由 WLS 预计算回填）。</para>
    /// </summary>
    private static void FillEstimateBaseColumns(
        WorkOrderExecutionSummary s, WoEntity wo,
        IReadOnlyCollection<(decimal? Pieces, decimal? Weight, int? InputMultiple, decimal? YieldRate)> ratioLines)
    {
        var isFixed = wo.LengthStatus.IsFixedFamily();
        var demandQty = (decimal)wo.TotalQuantity;
        var demandWeight = wo.TotalWeight;
        var actualWeight = s.PiercingActualOrderWeight + s.SemiActualOrderWeight + s.FinishActualOrderWeight;
        var ratioBase = PurchasePlanRatioHelper.ComputeMergedRatioBase(ratioLines, wo.LengthStatus);
        var effectiveDelivered = ratioBase?.EffectiveDelivered ?? 0m;
        var planTotalWeight = s.PiercingPlanWeight + s.SemiPlanWeight + s.FinishPlanWeight;

        if (planTotalWeight > 0m)
        {
            s.UnpurchasedWeight = Math.Max(0m, s.PiercingPlanWeight - s.PiercingSubOutWeight)
                + Math.Max(0m, s.SemiPlanWeight - s.SemiOrderWeight)
                + Math.Max(0m, s.FinishPlanWeight - s.FinishOrderWeight);
            s.UnpurchasedMaterialPlanRate = Math.Max(0m, s.MaterialPlanRate - (s.ActualMaterialPlanRate ?? 0m));
        }
        else
        {
            s.UnpurchasedWeight = 0m;
            s.UnpurchasedMaterialPlanRate = 0m;
        }

        if (effectiveDelivered > 0m)
        {
            // 采购链已消耗（12 项）：三档 OutSelfUsed + OutOtherUnopened + OutOtherUsed + NonPickOut
            // ⚠️ 批次拆分投料（SplitInputWeight）无采购来源，不计入
            var consumedWeight = s.PiercingOutSelfUsedWeight + s.SemiOutSelfUsedWeight + s.FinishOutSelfUsedWeight
                + s.PiercingOutOtherUnopenedWeight + s.SemiOutOtherUnopenedWeight + s.FinishOutOtherUnopenedWeight
                + s.PiercingOutOtherUsedWeight + s.SemiOutOtherUsedWeight + s.FinishOutOtherUsedWeight
                + s.PiercingNonPickOutWeight + s.SemiNonPickOutWeight + s.FinishNonPickOutWeight;
            s.PurchasedPendingMaterialPlanRate = MaterialPlanEstimateHelper.ComputePurchasedPendingMaterialPlanRate(
                isFixed, demandQty, demandWeight, effectiveDelivered, actualWeight, consumedWeight);
        }
        else
        {
            s.PurchasedPendingMaterialPlanRate = 0m;
        }
    }

    /// <summary>
    /// 计算计划执行状态（5档）
    /// </summary>
    /// <param name="actual">实际执行量</param>
    /// <param name="plan">计划量</param>
    /// <param name="lower">容差下限</param>
    /// <param name="upper">容差上限</param>
    /// <param name="treatZeroActualAsPartial">
    /// 两个维度区分开关：
    /// - false（动作类：采购/出库/投料）—— actual≤0 视为「未执行」（有计划但没开始动作）
    /// - true（结果类：到货/回收）—— actual≤0 视为「部分」（上游已下单/外发，结果未反馈=执行中）
    /// </param>
    /// <returns>0=无计划 1=未执行 2=部分 3=已完成 4=异常</returns>
    private static int ComputePlanStatus(decimal actual, decimal plan, decimal lower, decimal upper, bool treatZeroActualAsPartial = false)
    {
        if (plan <= 0) return 0; // 无计划
        if (actual <= 0) return treatZeroActualAsPartial ? 2 : 1; // 结果类：已启动待反馈→部分；动作类：未开始→未执行

        var ratio = actual / plan;
        if (ratio < lower) return 2;  // 部分
        if (ratio <= upper) return 3; // 已完成
        return 4; // 异常
    }

    private static void CopySummaryToExisting(WorkOrderExecutionSummary source, WorkOrderExecutionSummary target)
    {
        // Group 1
        target.WorkOrderNo = source.WorkOrderNo;
        target.Salesman = source.Salesman;
        target.CustomerShortName = source.CustomerShortName;
        target.SignDate = source.SignDate;
        target.DeliveryDate = source.DeliveryDate;
        target.DelayPenalty = source.DelayPenalty;
        target.SettlementMethod = source.SettlementMethod;
        target.SalesOrderNo = source.SalesOrderNo;
        target.MaterialName = source.MaterialName;
        target.DeliveryState = source.DeliveryState;
        target.PlantGrade = source.PlantGrade;
        target.Specification = source.Specification;
        target.LengthStatus = source.LengthStatus;
        target.MinLength = source.MinLength;
        target.MaxLength = source.MaxLength;
        target.TotalItemCount = source.TotalItemCount;
        target.TotalQuantity = source.TotalQuantity;
        target.TotalMeters = source.TotalMeters;
        target.TotalWeight = source.TotalWeight;

        // Group 3
        target.MaterialPlanStatus = source.MaterialPlanStatus;
        target.MaterialPlanRate = source.MaterialPlanRate;
        target.ActualMaterialPlanRate = source.ActualMaterialPlanRate;
        target.ProductionPlanRate = source.ProductionPlanRate;
        target.PurchasePlanRate = source.PurchasePlanRate;
        target.MaterialPlanExecutionStatus = source.MaterialPlanExecutionStatus;
        target.ProcessCycle = source.ProcessCycle;
        target.MaterialPlanProportion = source.MaterialPlanProportion;
        target.TheoreticalCutoffDate = source.TheoreticalCutoffDate;
        target.CutoffArrivalDate = source.CutoffArrivalDate;

        // G4~G8: 5 种用料计划执行状况
        target.PiercingPlanWeight = source.PiercingPlanWeight;
        target.PiercingSubOutWeight = source.PiercingSubOutWeight;
        target.PiercingSubStatus = source.PiercingSubStatus;
        target.PiercingActualOrderWeight = source.PiercingActualOrderWeight;
        target.PiercingActualMaterialPlanRate = source.PiercingActualMaterialPlanRate;
        target.PiercingActualOrderQuantity = source.PiercingActualOrderQuantity;
        target.PiercingSubInWeight = source.PiercingSubInWeight;
        target.PiercingSubPendingWeight = source.PiercingSubPendingWeight;
        target.PiercingReturnStatus = source.PiercingReturnStatus;
        target.PiercingOutWeight = source.PiercingOutWeight;
        target.PiercingPendingOutWeight = source.PiercingPendingOutWeight;
        target.PiercingNonPickOutWeight = source.PiercingNonPickOutWeight;
        target.PiercingOutStatus = source.PiercingOutStatus;
        target.PiercingOutSelfUnopenedWeight = source.PiercingOutSelfUnopenedWeight;
        target.PiercingOutOtherUnopenedWeight = source.PiercingOutOtherUnopenedWeight;
        target.PiercingOutSelfUsedWeight = source.PiercingOutSelfUsedWeight;
        target.PiercingOutOtherUsedWeight = source.PiercingOutOtherUsedWeight;
        target.PiercingSubMfgRawWeight = source.PiercingSubMfgRawWeight;
        target.SemiPlanWeight = source.SemiPlanWeight;
        target.SemiOrderWeight = source.SemiOrderWeight;
        target.SemiOrderStatus = source.SemiOrderStatus;
        target.SemiActualOrderWeight = source.SemiActualOrderWeight;
        target.SemiActualMaterialPlanRate = source.SemiActualMaterialPlanRate;
        target.SemiActualOrderQuantity = source.SemiActualOrderQuantity;
        target.SemiInWeight = source.SemiInWeight;
        target.SemiPendingWeight = source.SemiPendingWeight;
        target.SemiInStatus = source.SemiInStatus;
        target.SemiOutWeight = source.SemiOutWeight;
        target.SemiPendingOutWeight = source.SemiPendingOutWeight;
        target.SemiNonPickOutWeight = source.SemiNonPickOutWeight;
        target.SemiOutStatus = source.SemiOutStatus;
        target.SemiOutSelfUnopenedWeight = source.SemiOutSelfUnopenedWeight;
        target.SemiOutOtherUnopenedWeight = source.SemiOutOtherUnopenedWeight;
        target.SemiOutSelfUsedWeight = source.SemiOutSelfUsedWeight;
        target.SemiOutOtherUsedWeight = source.SemiOutOtherUsedWeight;
        target.SemiSubMfgRawWeight = source.SemiSubMfgRawWeight;
        target.FinishPlanWeight = source.FinishPlanWeight;
        target.FinishOrderWeight = source.FinishOrderWeight;
        target.FinishOrderStatus = source.FinishOrderStatus;
        target.FinishActualOrderWeight = source.FinishActualOrderWeight;
        target.FinishActualMaterialPlanRate = source.FinishActualMaterialPlanRate;
        target.FinishActualOrderQuantity = source.FinishActualOrderQuantity;
        target.FinishInWeight = source.FinishInWeight;
        target.FinishPendingWeight = source.FinishPendingWeight;
        target.FinishInStatus = source.FinishInStatus;
        target.FinishOutWeight = source.FinishOutWeight;
        target.FinishPendingOutWeight = source.FinishPendingOutWeight;
        target.FinishNonPickOutWeight = source.FinishNonPickOutWeight;
        target.FinishOutStatus = source.FinishOutStatus;
        target.FinishOutSelfUnopenedWeight = source.FinishOutSelfUnopenedWeight;
        target.FinishOutOtherUnopenedWeight = source.FinishOutOtherUnopenedWeight;
        target.FinishOutSelfUsedWeight = source.FinishOutSelfUsedWeight;
        target.FinishOutOtherUsedWeight = source.FinishOutOtherUsedWeight;
        target.FinishSubMfgRawWeight = source.FinishSubMfgRawWeight;
        // G7 库料使用 + G8 批号拆分投料（含量/支数两口径〔开卡/拆分已按工艺卡制成倍数折算〕 + 估算用料状态）
        target.InventoryOutUnopenedWeight = source.InventoryOutUnopenedWeight;
        target.InventoryOutUnopenedQuantity = source.InventoryOutUnopenedQuantity;
        target.InventoryOutSelfUsedWeight = source.InventoryOutSelfUsedWeight;
        target.InventoryOutSelfUsedQuantity = source.InventoryOutSelfUsedQuantity;
        target.SplitInputWeight = source.SplitInputWeight;
        target.SplitInputQuantity = source.SplitInputQuantity;
        target.UnpurchasedWeight = source.UnpurchasedWeight;
        target.UnpurchasedMaterialPlanRate = source.UnpurchasedMaterialPlanRate;
        target.PurchasedPendingMaterialPlanRate = source.PurchasedPendingMaterialPlanRate;
        target.EstimatedInputStatus = source.EstimatedInputStatus;

        // Group 11
        target.InputStartDate = source.InputStartDate;
        target.InputEndDate = source.InputEndDate;
        target.TotalBatchCount = source.TotalBatchCount;
        target.InputQuantity = source.InputQuantity;
        target.InputWeight = source.InputWeight;
        target.TheoreticalOutputQty = source.TheoreticalOutputQty;
        target.PreLossOutputQty = source.PreLossOutputQty;
        target.TheoreticalOutputWeight = source.TheoreticalOutputWeight;
        target.InputOutputRatio = source.InputOutputRatio;
        target.InputStatus = source.InputStatus;

        // Group 13
        target.ValidBatchCount = source.ValidBatchCount;
        target.ValidInputQuantity = source.ValidInputQuantity;
        target.ValidInputWeight = source.ValidInputWeight;
        target.ValidOutputQty = source.ValidOutputQty;
        target.RealtimePreLossOutputQty = source.RealtimePreLossOutputQty;
        target.ValidOutputWeight = source.ValidOutputWeight;

        // Group 15 次品总量
        target.ProcessInspectionDefectQty = source.ProcessInspectionDefectQty;
        target.FinalInspectionDefectQty = source.FinalInspectionDefectQty;
        target.ConvertedFinishedDefectQty = source.ConvertedFinishedDefectQty;
        target.ConvertedFinishedDefectWeight = source.ConvertedFinishedDefectWeight;

        // Group 12
        target.FlowOutputRatio = source.FlowOutputRatio;
        target.FlowStatus = source.FlowStatus;
        target.FlowTotalBatchCount = source.FlowTotalBatchCount;
        target.FlowIncompleteBatchCount = source.FlowIncompleteBatchCount;
        target.FlowMaxRemainingWorkDays = source.FlowMaxRemainingWorkDays;

        // Group 15
        target.WarehousingStartDate = source.WarehousingStartDate;
        target.WarehousingEndDate = source.WarehousingEndDate;
        target.WarehousingTotalQty = source.WarehousingTotalQty;
        target.WarehousingTotalWeight = source.WarehousingTotalWeight;
        target.WoWarehousingStatus = source.WoWarehousingStatus;
        target.OrderWarehousingStatus = source.OrderWarehousingStatus;
        target.EffectiveInboundRatio = source.EffectiveInboundRatio;
        target.CriticalInboundRatio = source.CriticalInboundRatio;
        target.CriticalInboundStartDate = source.CriticalInboundStartDate;
        target.CriticalInboundEndDate = source.CriticalInboundEndDate;
        target.CriticalInboundQty = source.CriticalInboundQty;
        target.CriticalInboundWeight = source.CriticalInboundWeight;
        target.CriticalExemptTransferRatio = source.CriticalExemptTransferRatio;
        target.CriticalExemptTransferStartDate = source.CriticalExemptTransferStartDate;
        target.CriticalExemptTransferEndDate = source.CriticalExemptTransferEndDate;
        target.CriticalExemptTransferQty = source.CriticalExemptTransferQty;
        target.CriticalExemptTransferWeight = source.CriticalExemptTransferWeight;
        target.OrderInboundRatio = source.OrderInboundRatio;
        target.OrderInboundStartDate = source.OrderInboundStartDate;
        target.OrderInboundEndDate = source.OrderInboundEndDate;
        target.OrderInboundQty = source.OrderInboundQty;
        target.OrderInboundWeight = source.OrderInboundWeight;
        target.OrderExemptTransferRatio = source.OrderExemptTransferRatio;
        target.OrderExemptTransferStartDate = source.OrderExemptTransferStartDate;
        target.OrderExemptTransferEndDate = source.OrderExemptTransferEndDate;
        target.OrderExemptTransferQty = source.OrderExemptTransferQty;
        target.OrderExemptTransferWeight = source.OrderExemptTransferWeight;

        // G16
        target.ScheduleStage = source.ScheduleStage;
        target.TotalRemainingWorkDays = source.TotalRemainingWorkDays;
        target.CapacityWorkDays = source.CapacityWorkDays;
        target.UrgencyLevel = source.UrgencyLevel;
        target.EstimatedProcessCompletionDate = source.EstimatedProcessCompletionDate;
        target.DaysDiffFromDelivery = source.DaysDiffFromDelivery;
        target.RawMaterialLockRemark = source.RawMaterialLockRemark;

        // Group 18（16 个生产模式待量）
        target.PendingSections = source.PendingSections == null ? null : new PendingSectionValues
        {
            RoughTubeProcessing = source.PendingSections.RoughTubeProcessing,
            InProcessRepair = source.PendingSections.InProcessRepair,
            ColdRoll110 = source.PendingSections.ColdRoll110,
            ColdRoll90 = source.PendingSections.ColdRoll90,
            ColdRoll60 = source.PendingSections.ColdRoll60,
            ColdRoll50 = source.PendingSections.ColdRoll50,
            ColdRoll30 = source.PendingSections.ColdRoll30,
            ColdRoll20 = source.PendingSections.ColdRoll20,
            LD50 = source.PendingSections.LD50,
            ThreeRollColdRoll = source.PendingSections.ThreeRollColdRoll,
            LD15 = source.PendingSections.LD15,
            ColdDraw = source.PendingSections.ColdDraw,
            PipeBending = source.PendingSections.PipeBending,
            PipeCorrugating = source.PendingSections.PipeCorrugating,
            PipeFinning = source.PendingSections.PipeFinning,
            AdditionalFinalInspection = source.PendingSections.AdditionalFinalInspection,
        };
        target.CurrentProcess = source.CurrentProcess;
        target.NextProcess = source.NextProcess;
        target.ProductionAttentionProcess = source.ProductionAttentionProcess;
        target.MaxBatchRemainingWorkDays = source.MaxBatchRemainingWorkDays;

        // Group 2
        target.IsUrging = source.IsUrging;
        target.IsBatchDelivery = source.IsBatchDelivery;
        target.IsPaused = source.IsPaused;
        target.IsForceCompleted = source.IsForceCompleted;
        target.AdjustmentRemark = source.AdjustmentRemark;
        target.ProductionFlowProperty = source.ProductionFlowProperty;

        // Group 19 委外制成品-生产侧
        target.SubProdMadeRatio = source.SubProdMadeRatio;
        target.SubProdStartDate = source.SubProdStartDate;
        target.SubProdRequireRecoveryDate = source.SubProdRequireRecoveryDate;
        target.SubProdRawQty = source.SubProdRawQty;
        target.SubProdRawWeight = source.SubProdRawWeight;
        target.SubProdTargetQty = source.SubProdTargetQty;
        target.SubProdTargetWeight = source.SubProdTargetWeight;
        target.SubProdRecoveryStatus = source.SubProdRecoveryStatus;
        target.SubProdRecoveryDeadline = source.SubProdRecoveryDeadline;
        target.SubProdRecoveredQty = source.SubProdRecoveredQty;
        target.SubProdRecoveredWeight = source.SubProdRecoveredWeight;

        // Group 20 委外制成品-检验侧
        target.SubInspMadeRatio = source.SubInspMadeRatio;
        target.SubInspStartDate = source.SubInspStartDate;
        target.SubInspRequireRecoveryDate = source.SubInspRequireRecoveryDate;
        target.SubInspRawQty = source.SubInspRawQty;
        target.SubInspRawWeight = source.SubInspRawWeight;
        target.SubInspTargetQty = source.SubInspTargetQty;
        target.SubInspTargetWeight = source.SubInspTargetWeight;
        target.SubInspRecoveryStatus = source.SubInspRecoveryStatus;
        target.SubInspRecoveryDeadline = source.SubInspRecoveryDeadline;
        target.SubInspRecoveredQty = source.SubInspRecoveredQty;
        target.SubInspRecoveredWeight = source.SubInspRecoveredWeight;

        // 刷新时间
        target.LastRefreshTime = source.LastRefreshTime;
    }

    /// <summary>
    /// 填充 G19/G20「委外制成品-生产侧/检验侧」：
    /// 按工单号关联委外制成品单，按「委外制成类」（目标规格 vs 本单发出规格，数值序列比较）分侧聚合。
    /// 多单聚合：支/重求和、委外起始日取最早、要求回收日/回收截止日取最晚、回收状态取最差档。
    /// 无同侧委外单 → 该组保持 null；无法判定制成类的单不计入任一组。
    /// </summary>
    /// <returns>
    /// 工单号 → 委外制成品未回量(kg) = Σ 各委外单 max(0, 目标成重 − 已回收目标品重)。
    /// 供「生产产能」扣减：外发未回厂部分不占本厂生产产能（类同外购）；
    /// 回厂后由「委外成检」批次经已生产产出扣减，两者互不重叠，不重复扣减。
    /// </returns>
    private async Task<Dictionary<string, decimal>> FillSubcontractFinishedOrderFieldsAsync(List<WorkOrderExecutionSummary> summaries)
    {
        var outstandingByWoNo = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (summaries.Count == 0) return outstandingByWoNo;

        var summaryByWoNo = new Dictionary<string, WorkOrderExecutionSummary>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in summaries)
        {
            summaryByWoNo[s.WorkOrderNo] = s;
        }

        var workOrderNos = summaryByWoNo.Keys.ToList();
        var orders = await _context.SubcontractFinishedOrders.AsNoTracking()
            .Where(o => o.WorkOrderNo != null && workOrderNos.Contains(o.WorkOrderNo))
            .ToListAsync();
        if (orders.Count == 0) return outstandingByWoNo;

        var orderNos = orders.Select(o => o.OrderNo).ToList();

        // 实发量：委外制成品出库记录汇总（与委外制成品列表「实发」同源）
        var outRows = await _context.OutboundRecords.AsNoTracking()
            .Where(r => r.OutboundType == OutboundType.SubcontractManufacturingOut
                        && r.SourceOrderNo != null
                        && orderNos.Contains(r.SourceOrderNo))
            .GroupBy(r => r.SourceOrderNo)
            .Select(g => new
            {
                OrderNo = g.Key!,
                Quantity = g.Sum(r => (int?)r.OutboundQuantity) ?? 0,
                Weight = g.Sum(r => (decimal?)r.OutboundWeight) ?? 0m
            })
            .ToListAsync();
        var outMap = outRows.ToDictionary(
            x => x.OrderNo,
            x => (x.Quantity, x.Weight),
            StringComparer.OrdinalIgnoreCase);

        // 回收入库批：目标品 = 外来成品待检区（EXTERNAL_FG）；截止日取全部回收批最晚入库日
        var inRows = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.SourceOrderNo != null && orderNos.Contains(b.SourceOrderNo))
            .Join(_context.Warehouses.AsNoTracking(),
                b => b.WarehouseId, w => w.Id,
                (b, w) => new
                {
                    BatchId = b.Id,
                    OrderNo = b.SourceOrderNo!,
                    b.InboundSource,
                    b.InitialQuantity,
                    b.InitialWeight,
                    b.InboundDate,
                    w.Code
                })
            .ToListAsync();
        var inMap = inRows
            .GroupBy(x => x.OrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => (
                    TargetQty: g.Where(x => IsExternalFinishedWarehouse(x.Code)).Sum(x => x.InitialQuantity),
                    TargetWeight: g.Where(x => IsExternalFinishedWarehouse(x.Code)).Sum(x => x.InitialWeight),
                    Deadline: g.Max(x => (DateTime?)x.InboundDate)),
                StringComparer.OrdinalIgnoreCase);

        var ordersByWoNo = orders
            .GroupBy(o => o.WorkOrderNo!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 生产产能扣减用「委外未回量」：全部委外单（不分生产侧/检验侧，含规格判不出类的）
        // max(0, 目标成重 − 已回收目标品重)，按工单求和。强制完成的单视同已结束，不再占用。
        foreach (var (woNo, woOrders) in ordersByWoNo)
        {
            var outstanding = 0m;
            foreach (var order in woOrders)
            {
                if (order.IsForceCompleted) continue;
                var recovered = inMap.TryGetValue(order.OrderNo, out var inStat) ? inStat.TargetWeight : 0m;
                var remain = order.TargetWeight - recovered;
                if (remain > 0) outstanding += remain;
            }
            if (outstanding > 0) outstandingByWoNo[woNo] = outstanding;
        }

        // 链内单：委外单的发出原料来自「委外制成品回收批」（入方批 InboundSource = SubcontractManufacturing）
        // → 该单属链内后续单；否则为链源头单。「委外制成比」取代表单时检验侧优先取链源头单。
        var chainInnerOrderNos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        {
            var sentRows = await _context.OutboundRecords.AsNoTracking()
                .Where(r => r.OutboundType == OutboundType.SubcontractManufacturingOut
                            && r.SourceOrderNo != null
                            && orderNos.Contains(r.SourceOrderNo))
                .Select(r => new { r.SourceOrderNo, r.InventoryBatchId })
                .ToListAsync();
            if (sentRows.Count > 0)
            {
                var sourceBatchIds = sentRows.Select(r => r.InventoryBatchId).Distinct().ToList();
                var recoveryBatchIds = await _context.InventoryBatches.AsNoTracking()
                    .Where(b => sourceBatchIds.Contains(b.Id)
                                && b.InboundSource == InboundSourceKeys.SubcontractManufacturing)
                    .Select(b => b.Id)
                    .ToListAsync();
                var recoverySet = recoveryBatchIds.ToHashSet();
                foreach (var row in sentRows)
                {
                    if (row.SourceOrderNo != null && recoverySet.Contains(row.InventoryBatchId))
                        chainInnerOrderNos.Add(row.SourceOrderNo);
                }
            }
        }

        foreach (var (woNo, summary) in summaryByWoNo)
        {
            if (!ordersByWoNo.TryGetValue(woNo, out var woOrders)) continue;

            var prodOrders = new List<SubcontractFinishedOrder>();
            var inspOrders = new List<SubcontractFinishedOrder>();
            foreach (var order in woOrders)
            {
                var equivalent = SpecificationComparer.AreEquivalent(order.TargetSpecification, order.OutSpecification);
                if (equivalent == true) inspOrders.Add(order);       // 目标规格 = 发出规格 → 检验侧
                else if (equivalent == false) prodOrders.Add(order); // 目标规格 <> 发出规格 → 生产侧
                // 无法判定（null）→ 不计入任一组
            }

            ApplySubcontractFinishedGroup(summary, prodOrders, outMap, inMap, isProductionSide: true, chainInnerOrderNos);
            ApplySubcontractFinishedGroup(summary, inspOrders, outMap, inMap, isProductionSide: false, chainInnerOrderNos);
        }

        return outstandingByWoNo;
    }

    /// <summary>将某一侧的委外制成品单聚合写入读模型对应组（无单则跳过）。</summary>
    private static void ApplySubcontractFinishedGroup(
        WorkOrderExecutionSummary summary,
        List<SubcontractFinishedOrder> orders,
        Dictionary<string, (int Quantity, decimal Weight)> outMap,
        Dictionary<string, (int TargetQty, decimal TargetWeight, DateTime? Deadline)> inMap,
        bool isProductionSide,
        HashSet<string> chainInnerOrderNos)
    {
        if (orders.Count == 0) return;

        var rawQty = 0;
        var rawWeight = 0m;
        var targetQty = 0;
        var targetWeight = 0m;
        var recoveredQty = 0;
        var recoveredWeight = 0m;
        DateTime? startDate = null;
        DateTime? requireRecoveryDate = null;
        DateTime? recoveryDeadline = null;
        SubcontractOrderStatus? worstStatus = null;

        foreach (var order in orders)
        {
            if (outMap.TryGetValue(order.OrderNo, out var outStat))
            {
                rawQty += outStat.Quantity;
                rawWeight += outStat.Weight;
            }

            targetQty += order.TargetQuantity;
            targetWeight += order.TargetWeight;

            if (inMap.TryGetValue(order.OrderNo, out var inStat))
            {
                recoveredQty += inStat.TargetQty;
                recoveredWeight += inStat.TargetWeight;
                if (inStat.Deadline.HasValue && (!recoveryDeadline.HasValue || inStat.Deadline > recoveryDeadline))
                    recoveryDeadline = inStat.Deadline;
            }

            if (!startDate.HasValue || order.OrderDate < startDate) startDate = order.OrderDate;
            if (order.RequireRecoveryDate.HasValue
                && (!requireRecoveryDate.HasValue || order.RequireRecoveryDate > requireRecoveryDate))
                requireRecoveryDate = order.RequireRecoveryDate;

            // 强制完成的委外单视同「完成」（供执行关注判定为已结束，2026-11-26）
            worstStatus = WorseRecoveryStatus(worstStatus,
                order.IsForceCompleted ? SubcontractOrderStatus.Completed : order.Status);
        }

        // 制成比（单值、取代表单）：未完成取计划目标量，回收完成（含强制完成）取实际回收合格量；
        // 定尺族按支数、否则按重量，÷ 工单需求。多单链式委外只按代表单计一次，避免求和超 100%。
        var representative = SelectRepresentativeOrder(orders, isProductionSide, chainInnerOrderNos);
        var basisQty = representative.TargetQuantity;
        var basisWeight = representative.TargetWeight;
        if (IsRecoveryCompleted(representative) && inMap.TryGetValue(representative.OrderNo, out var repIn))
        {
            basisQty = repIn.TargetQty;
            basisWeight = repIn.TargetWeight;
        }

        decimal? madeRatio = null;
        if (summary.LengthStatus.IsFixedFamily())
        {
            if (summary.TotalQuantity > 0)
                madeRatio = basisQty * 100m / summary.TotalQuantity;
        }
        else if (summary.TotalWeight > 0m)
        {
            madeRatio = basisWeight * 100m / summary.TotalWeight;
        }

        if (isProductionSide)
        {
            summary.SubProdMadeRatio = madeRatio;
            summary.SubProdStartDate = startDate;
            summary.SubProdRequireRecoveryDate = requireRecoveryDate;
            summary.SubProdRawQty = rawQty;
            summary.SubProdRawWeight = rawWeight;
            summary.SubProdTargetQty = targetQty;
            summary.SubProdTargetWeight = targetWeight;
            summary.SubProdRecoveryStatus = worstStatus;
            summary.SubProdRecoveryDeadline = recoveryDeadline;
            summary.SubProdRecoveredQty = recoveredQty;
            summary.SubProdRecoveredWeight = recoveredWeight;
        }
        else
        {
            summary.SubInspMadeRatio = madeRatio;
            summary.SubInspStartDate = startDate;
            summary.SubInspRequireRecoveryDate = requireRecoveryDate;
            summary.SubInspRawQty = rawQty;
            summary.SubInspRawWeight = rawWeight;
            summary.SubInspTargetQty = targetQty;
            summary.SubInspTargetWeight = targetWeight;
            summary.SubInspRecoveryStatus = worstStatus;
            summary.SubInspRecoveryDeadline = recoveryDeadline;
            summary.SubInspRecoveredQty = recoveredQty;
            summary.SubInspRecoveredWeight = recoveredWeight;
        }
    }

    /// <summary>
    /// 选取「委外制成比」的代表单：生产侧取起始日最早；检验侧优先链源头单（非链内单）中最早，
    /// 若全部为链内单则退回最早单。避免链式多单求和导致制成比超 100%。
    /// </summary>
    private static SubcontractFinishedOrder SelectRepresentativeOrder(
        List<SubcontractFinishedOrder> orders,
        bool isProductionSide,
        HashSet<string> chainInnerOrderNos)
    {
        IEnumerable<SubcontractFinishedOrder> candidates = orders;
        if (!isProductionSide)
        {
            var sources = orders.Where(o => !chainInnerOrderNos.Contains(o.OrderNo)).ToList();
            if (sources.Count > 0) candidates = sources;
        }

        return candidates
            .OrderBy(o => o.OrderDate)
            .ThenBy(o => o.OrderNo, StringComparer.OrdinalIgnoreCase)
            .First();
    }

    /// <summary>委外单是否已回收完成（含强制完成），完成态制成比取实际回收合格量。</summary>
    private static bool IsRecoveryCompleted(SubcontractFinishedOrder order)
        => order.IsForceCompleted
           || order.Status == SubcontractOrderStatus.Completed
           || order.Status == SubcontractOrderStatus.OverReceived;

    /// <summary>
    /// 批次侧「链内批次」Id 集：投料来源（ProductionBatchInventory）中任一源库存批的
    /// InboundSource = SubcontractManufacturing（委外制成品回收批）→ 该批次的产出不计入工单流转比。
    /// </summary>
    private async Task<HashSet<int>> LoadChainInnerBatchIdsAsync(IReadOnlyCollection<string> workOrderNos)
    {
        var result = new HashSet<int>();
        if (workOrderNos.Count == 0) return result;

        foreach (var chunk in workOrderNos.Chunk(500))
        {
            var rows = await (
                from pbi in _context.ProductionBatchInventories.AsNoTracking()
                join pb in _context.ProductionBatches.AsNoTracking() on pbi.ProductionBatchId equals pb.Id
                join ib in _context.InventoryBatches.AsNoTracking() on pbi.InventoryBatchId equals (int?)ib.Id
                where pb.WorkOrderNo != null
                      && chunk.Contains(pb.WorkOrderNo!)
                      && ib.InboundSource == InboundSourceKeys.SubcontractManufacturing
                select pbi.ProductionBatchId)
                .Distinct()
                .ToListAsync();
            result.UnionWith(rows);
        }

        return result;
    }

    /// <summary>回收批是否落入「外来成品待检区」（= 已回收目标品）。</summary>
    private static bool IsExternalFinishedWarehouse(string? warehouseCode)
        => string.Equals(warehouseCode, WarehouseCodes.ExternalFinished, StringComparison.OrdinalIgnoreCase);

    /// <summary>回收状态进度序（Sent 最差 → OverReceived 最「满」）。</summary>
    private static int RecoveryStatusRank(SubcontractOrderStatus status) => status switch
    {
        SubcontractOrderStatus.Sent => 0,
        SubcontractOrderStatus.PartialReturned => 1,
        SubcontractOrderStatus.Completed => 2,
        SubcontractOrderStatus.OverReceived => 3,
        _ => 0
    };

    /// <summary>多张委外单合成时取进度最差的一档。</summary>
    private static SubcontractOrderStatus? WorseRecoveryStatus(SubcontractOrderStatus? current, SubcontractOrderStatus next)
        => !current.HasValue || RecoveryStatusRank(next) < RecoveryStatusRank(current.Value) ? next : current;

    public async Task<List<WorkOrderExecutionDashboardItem>> GetDashboardSummaryAsync()
    {
        var result = new List<WorkOrderExecutionDashboardItem>();

        // ========== Stage 1: 原料锁定 ==========
        // 待投料 = (TotalWeight - 成购缺口) × RawMaterialRatio - InputWeight
        // 成购缺口 = Max(0, FinishPlanWeight - FinishInWeight)（外购成品由供应商生产、本厂不投料，计划缺口口径，与原锁页一致）
        var rawMaterialRatio = await GetConfigAsync("ProcessingDiscount", "RawMaterialRatio", 1.1m);
        var stage1Data = await _context.Set<WorkOrderExecutionSummary>()
            .AsNoTracking()
            .Where(x => x.ScheduleStage == 2 && x.UrgencyLevel != null)
            .Select(x => new
            {
                x.SalesOrderNo,
                x.UrgencyLevel,
                PendingWeight = (x.TotalWeight - (x.FinishPlanWeight > x.FinishInWeight ? x.FinishPlanWeight - x.FinishInWeight : 0m)) * rawMaterialRatio - x.InputWeight
            })
            .ToListAsync();

        result.Add(AggregateByOrder(1, stage1Data.Select(x => new StageOrderRow(
            x.SalesOrderNo,
            UrgencyLevelKeys.IsUrgent(x.UrgencyLevel),
            Math.Max(0, x.PendingWeight)))));

        // ========== Stage 2: 生产在产 ==========
        // 批次级重量 CurrentValidWeight 按订单聚合
        // 紧急度取工单执行读模型（2026-11-04 移除对计划薄表 WorkOrderPlan 的反查：核心读模型不依赖计划上下文）
        // 防御过滤：对外加工批次不参与「生产在产」负荷统计
        var stage2Data = await (from b in _context.ProductionBatches.AsNoTracking()
                                where (b.Status == BatchStatus.None || b.Status == BatchStatus.InProgress)
                                   && (b.ProductionType == null || b.ProductionType != ProductionTypeKeys.ExternalProcessing)
                                join s in _context.Set<WorkOrderExecutionSummary>().AsNoTracking()
                                    on b.WorkOrderNo equals s.WorkOrderNo into sj
                                from s in sj.DefaultIfEmpty()
                                select new
                                {
                                    b.SalesOrderNo,
                                    Weight = b.CurrentValidWeight ?? 0m,
                                    UrgencyLevel = s != null ? s.UrgencyLevel : null
                                }).ToListAsync();

        result.Add(AggregateByOrder(2, stage2Data
            .Where(x => x.UrgencyLevel != null)
            .Select(x => new StageOrderRow(x.SalesOrderNo, UrgencyLevelKeys.IsUrgent(x.UrgencyLevel), x.Weight))));

        // ========== Stage 3: 成品检验 ==========
        // 对齐成检看板活动档（待检验/检验中）：复用 GetKanbanAsync 判定（候选=InFinalInspection 批次，
        // 行=批次+成检类型，已入库脱离、筛除「完成检验待入库」），按批次去重聚合。
        // 重量口径=ProductionWeight（生产重量），与成检看板完全同源。
        var kanbanItems = await _finalInspectionService.GetKanbanAsync();
        result.Add(AggregateByOrder(3, kanbanItems
            .Where(x => x.KanbanStage == KanbanStageKeys.WaitingInspection
                || x.KanbanStage == KanbanStageKeys.Inspecting)
            .GroupBy(x => x.ProductionBatchId)
            .Select(g => new { OrderNo = g.First().SalesOrderNo ?? "", UrgencyLevel = g.First().UrgencyLevel, Weight = g.First().ProductionWeight ?? 0m })
            .Where(x => x.UrgencyLevel != null)
            .Select(x => new StageOrderRow(x.OrderNo, UrgencyLevelKeys.IsUrgent(x.UrgencyLevel), x.Weight))));

        return result;
    }

    /// <summary>看板聚合中间行：订单号 + 是否急单 + 重量。</summary>
    private readonly record struct StageOrderRow(string OrderNo, bool IsUrgent, decimal Weight);

    /// <summary>
    /// 单阶段聚合：订单数/吨位 + 急单订单数/急单吨位。
    /// ⚠️ 单数按**订单号**去重（同一订单下多张工单/多个批次只算 1 单），比较用 OrdinalIgnoreCase
    /// （SQL Server 库不区分大小写，C# 内存默认区分，不指定会同一订单被算成多单）。
    /// </summary>
    private static WorkOrderExecutionDashboardItem AggregateByOrder(int stage, IEnumerable<StageOrderRow> rows)
    {
        var list = rows.ToList();
        var urgentRows = list.Where(x => x.IsUrgent).ToList();

        return new WorkOrderExecutionDashboardItem
        {
            ScheduleStage = stage,
            OrderCount = list.Select(x => x.OrderNo).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            TotalWeight = list.Sum(x => x.Weight),
            UrgentOrderCount = urgentRows.Select(x => x.OrderNo).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            UrgentWeight = urgentRows.Sum(x => x.Weight)
        };
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.WorkOrderExecutionFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var query = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();

            var all = await query
                .Select(s => new
                {
                    // 字符串
                    s.WorkOrderId,
                    s.WorkOrderNo,
                    s.Salesman,
                    s.CustomerShortName,
                    s.SalesOrderNo,
                    s.PlantGrade,
                    s.Specification,
                    s.UrgencyLevel,
                    s.RawMaterialLockRemark,
                    s.ProductionFlowProperty,
                    s.ProductionAttentionProcess,
                    s.AdjustmentRemark,
                    s.LengthStatus,
                    // 日期
                    s.SignDate,
                    s.DeliveryDate,
                    s.TheoreticalCutoffDate,
                    s.CutoffArrivalDate,
                    s.InputStartDate,
                    s.InputEndDate,
                    s.WarehousingStartDate,
                    s.WarehousingEndDate,
                    s.CriticalInboundStartDate,
                    s.CriticalInboundEndDate,
                    s.CriticalExemptTransferStartDate,
                    s.CriticalExemptTransferEndDate,
                    s.OrderInboundStartDate,
                    s.OrderInboundEndDate,
                    s.OrderExemptTransferStartDate,
                    s.OrderExemptTransferEndDate,
                    s.EstimatedProcessCompletionDate,
                    // 整数（含可空）
                    s.TotalItemCount,
                    s.TotalQuantity,
                    s.MaterialPlanExecutionStatus,
                    s.TotalBatchCount,
                    s.InputQuantity,
                    s.ValidBatchCount,
                    s.ValidInputQuantity,
                    s.FlowTotalBatchCount,
                    s.FlowIncompleteBatchCount,
                    s.FlowMaxRemainingWorkDays,
                    s.WarehousingTotalQty,
                    s.CriticalInboundQty,
                    s.CriticalExemptTransferQty,
                    s.OrderInboundQty,
                    s.OrderExemptTransferQty,
                    s.TotalRemainingWorkDays,
                    s.CapacityWorkDays,
                    s.DaysDiffFromDelivery,
                    s.MaxBatchRemainingWorkDays,
                    s.ProcessInspectionDefectQty,
                    s.FinalInspectionDefectQty,
                    // 小数（含可空）
                    s.MinLength,
                    s.MaxLength,
                    s.TotalMeters,
                    s.TotalWeight,
                    s.MaterialPlanRate,
                    s.ActualMaterialPlanRate,
                    s.ProductionPlanRate,
                    s.PurchasePlanRate,
                    s.InputWeight,
                    s.TheoreticalOutputQty,
                    s.PreLossOutputQty,
                    s.TheoreticalOutputWeight,
                    s.InputOutputRatio,
                    s.ValidInputWeight,
                    s.ValidOutputQty,
                    s.RealtimePreLossOutputQty,
                    s.ValidOutputWeight,
                    s.FlowOutputRatio,
                    s.WarehousingTotalWeight,
                    s.EffectiveInboundRatio,
                    s.CriticalInboundRatio,
                    s.CriticalInboundWeight,
                    s.CriticalExemptTransferRatio,
                    s.CriticalExemptTransferWeight,
                    s.OrderInboundRatio,
                    s.OrderInboundWeight,
                    s.OrderExemptTransferRatio,
                    s.OrderExemptTransferWeight,
                    s.SubProdMadeRatio,
                    s.SubInspMadeRatio,
                    s.SubProdRecoveryStatus,
                    s.SubProdRecoveredQty,
                    s.SubProdRecoveredWeight,
                    s.ConvertedFinishedDefectQty,
                    s.ConvertedFinishedDefectWeight,
                    s.PiercingPlanWeight,
                    s.PiercingSubOutWeight,
                    s.PiercingSubInWeight,
                    s.PiercingSubPendingWeight,
                    s.PiercingActualOrderWeight,
                    s.PiercingActualMaterialPlanRate,
                    s.PiercingActualOrderQuantity,
                    s.SemiPlanWeight,
                    s.SemiOrderWeight,
                    s.SemiInWeight,
                    s.SemiPendingWeight,
                    s.SemiActualOrderWeight,
                    s.SemiActualMaterialPlanRate,
                    s.SemiActualOrderQuantity,
                    s.FinishPlanWeight,
                    s.FinishOrderWeight,
                    s.FinishInWeight,
                    s.FinishPendingWeight,
                    s.FinishActualOrderWeight,
                    s.FinishActualMaterialPlanRate,
                    s.FinishActualOrderQuantity,
                    // G4 用料计划及执行实况聚合列（2026-11-09 重构）所需字段
                    s.PiercingOutWeight,
                    s.SemiOutWeight,
                    s.FinishOutWeight,
                    s.PiercingPendingOutWeight,
                    s.SemiPendingOutWeight,
                    s.FinishPendingOutWeight,
                    s.PiercingNonPickOutWeight,
                    s.SemiNonPickOutWeight,
                    s.FinishNonPickOutWeight,
                    s.PiercingOutSelfUnopenedWeight,
                    s.SemiOutSelfUnopenedWeight,
                    s.FinishOutSelfUnopenedWeight,
                    s.PiercingOutOtherUnopenedWeight,
                    s.SemiOutOtherUnopenedWeight,
                    s.FinishOutOtherUnopenedWeight,
                    s.PiercingOutSelfUsedWeight,
                    s.SemiOutSelfUsedWeight,
                    s.FinishOutSelfUsedWeight,
                    s.PiercingOutOtherUsedWeight,
                    s.SemiOutOtherUsedWeight,
                    s.FinishOutOtherUsedWeight,
                    s.PiercingSubMfgRawWeight,
                    s.SemiSubMfgRawWeight,
                    s.FinishSubMfgRawWeight,
                    s.InventoryOutUnopenedWeight,
                    s.InventoryOutSelfUsedWeight,
                    s.SplitInputWeight,
                    // 委外制作/委外检验回收进度（筛选项；MadeRatio/RecoveredQty/RecoveredWeight 见上方小数块）
                    s.SubProdStartDate,
                    s.SubProdRequireRecoveryDate,
                    s.SubProdRawQty,
                    s.SubProdRawWeight,
                    s.SubProdTargetQty,
                    s.SubProdTargetWeight,
                    s.SubProdRecoveryDeadline,
                    s.SubInspStartDate,
                    s.SubInspRequireRecoveryDate,
                    s.SubInspRawQty,
                    s.SubInspRawWeight,
                    s.SubInspTargetQty,
                    s.SubInspTargetWeight,
                    s.SubInspRecoveryDeadline,
                    s.SubInspRecoveredQty,
                    s.SubInspRecoveredWeight,
                    // G4 估算列（2026-11-10）：支数口径（开卡/拆分已按工艺卡制成倍数折算）
                    s.InventoryOutUnopenedQuantity,
                    s.InventoryOutSelfUsedQuantity,
                    s.SplitInputQuantity,
                    s.UnpurchasedWeight,
                    s.UnpurchasedMaterialPlanRate,
                    s.PurchasedPendingMaterialPlanRate,
                    s.PendingSections!.RoughTubeProcessing,
                    s.PendingSections.InProcessRepair,
                    s.PendingSections.ColdRoll110,
                    s.PendingSections.ColdRoll90,
                    s.PendingSections.ColdRoll60,
                    s.PendingSections.ColdRoll50,
                    s.PendingSections.ColdRoll30,
                    s.PendingSections.ColdRoll20,
                    s.PendingSections.LD50,
                    s.PendingSections.ThreeRollColdRoll,
                    s.PendingSections.LD15,
                    s.PendingSections.ColdDraw,
                    s.PendingSections.PipeBending,
                    s.PendingSections.PipeCorrugating,
                    s.PendingSections.PipeFinning,
                })
                .ToListAsync();

            // 批七十一 三字段：读模型无列，回查源 WorkOrder 供筛选下拉取值
            var threeFieldWoIds = all.Select(x => x.WorkOrderId).Distinct().ToList();
            var threeFieldRows = new List<(string? StandardGrade, string? DeliveryStateAppendix)>();
            if (threeFieldWoIds.Count > 0)
            {
                var rawThreeField = await _context.Set<WoEntity>().AsNoTracking()
                    .Where(w => threeFieldWoIds.Contains(w.Id))
                    .Select(w => new { w.StandardGrade, w.DeliveryStateAppendix })
                    .ToListAsync();
                threeFieldRows.AddRange(rawThreeField.Select(r => (r.StandardGrade, r.DeliveryStateAppendix)));
            }

            // 数值/日期列 DISTINCT 格式化辅助（与列表页单元格显示口径一致：小数 G29、日期 yyyy-MM-dd）
            List<string> DistinctInts(IEnumerable<int> vals) =>
                vals.Distinct().OrderBy(v => v).Select(v => v.ToString()).ToList();
            List<string> DistinctNullableInts(IEnumerable<int?> vals) =>
                vals.Where(v => v.HasValue).Select(v => v!.Value).Distinct().OrderBy(v => v).Select(v => v.ToString()).ToList();
            List<string> DistinctDecimals(IEnumerable<decimal> vals) =>
                vals.Distinct().OrderBy(v => v).Select(v => v.ToString("G29")).ToList();
            List<string> DistinctNullableDecimals(IEnumerable<decimal?> vals) =>
                vals.Where(v => v.HasValue).Select(v => v!.Value).Distinct().OrderBy(v => v).Select(v => v.ToString("G29")).ToList();
            List<string> DistinctDates(IEnumerable<DateTime> vals) =>
                vals.Select(v => v.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList();
            List<string> DistinctNullableDates(IEnumerable<DateTime?> vals) =>
                vals.Where(v => v.HasValue).Select(v => v!.Value.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList();

            // 「关注生产模式」筛选项：取配置表全部启用生产模式（按 DisplayOrder），保证可选项完整，
            // 而非仅读模型中实际出现的少数值（旧实现用 DISTINCT，导致下拉只有部分生产模式）
            var attentionProcessOptions = (await _processDefinitionService.GetEnabledProcessesAsync())
                .OrderBy(p => p.DisplayOrder)
                .Select(p => p.ProcessKey)
                .ToList();

            return new Dictionary<string, List<string>>
            {
                // ===== 字符串 =====
                ["WorkOrderNo"] = all.Select(x => x.WorkOrderNo).Distinct().OrderBy(x => x).ToList(),
                ["Salesman"] = all.Select(x => x.Salesman).Distinct().OrderBy(x => x).ToList(),
                ["CustomerShortName"] = all.Select(x => x.CustomerShortName).Distinct().OrderBy(x => x).ToList(),
                ["SalesOrderNo"] = all.Select(x => x.SalesOrderNo).Distinct().OrderBy(x => x).ToList(),
                ["PlantGrade"] = all.Select(x => x.PlantGrade).Distinct().OrderBy(x => x).ToList(),
                ["Specification"] = all.Select(x => x.Specification).Distinct().OrderBy(x => x).ToList(),
                ["UrgencyLevel"] = all.Where(x => x.UrgencyLevel != null).Select(x => x.UrgencyLevel!).Distinct().OrderBy(x => x).ToList(),
                ["RawMaterialLockRemark"] = all.Where(x => x.RawMaterialLockRemark != null).Select(x => x.RawMaterialLockRemark!).Distinct().OrderBy(x => x).ToList(),
                ["ProductionFlowProperty"] = new List<string> { ProductionFlowKeys.Paused, ProductionFlowKeys.Normal, ProductionFlowKeys.Waiting, ProductionFlowKeys.Doubt, ProductionFlowKeys.Skip },
                ["ProductionAttentionProcess"] = attentionProcessOptions,
                ["CurrentProcess"] = attentionProcessOptions,
                ["NextProcess"] = attentionProcessOptions,
                ["AdjustmentRemark"] = all.Where(x => x.AdjustmentRemark != null).Select(x => x.AdjustmentRemark!).Distinct().OrderBy(x => x).ToList(),
                ["StandardGrade"] = threeFieldRows.Where(r => r.StandardGrade != null).Select(r => r.StandardGrade!).Distinct().OrderBy(x => x).ToList(),
                ["DeliveryStateAppendix"] = threeFieldRows.Where(r => r.DeliveryStateAppendix != null).Select(r => r.DeliveryStateAppendix!).Distinct().OrderBy(x => x).ToList(),

                // ===== 日期 =====
                ["SignDate"] = DistinctDates(all.Select(x => x.SignDate)),
                ["DeliveryDate"] = DistinctDates(all.Select(x => x.DeliveryDate)),
                ["TheoreticalCutoffDate"] = DistinctNullableDates(all.Select(x => x.TheoreticalCutoffDate)),
                ["CutoffArrivalDate"] = DistinctNullableDates(all.Select(x => x.CutoffArrivalDate)),
                ["InputStartDate"] = DistinctNullableDates(all.Select(x => x.InputStartDate)),
                ["InputEndDate"] = DistinctNullableDates(all.Select(x => x.InputEndDate)),
                ["WarehousingStartDate"] = DistinctNullableDates(all.Select(x => x.WarehousingStartDate)),
                ["WarehousingEndDate"] = DistinctNullableDates(all.Select(x => x.WarehousingEndDate)),
                ["CriticalInboundStartDate"] = DistinctNullableDates(all.Select(x => x.CriticalInboundStartDate)),
                ["CriticalInboundEndDate"] = DistinctNullableDates(all.Select(x => x.CriticalInboundEndDate)),
                ["CriticalExemptTransferStartDate"] = DistinctNullableDates(all.Select(x => x.CriticalExemptTransferStartDate)),
                ["CriticalExemptTransferEndDate"] = DistinctNullableDates(all.Select(x => x.CriticalExemptTransferEndDate)),
                ["OrderInboundStartDate"] = DistinctNullableDates(all.Select(x => x.OrderInboundStartDate)),
                ["OrderInboundEndDate"] = DistinctNullableDates(all.Select(x => x.OrderInboundEndDate)),
                ["OrderExemptTransferStartDate"] = DistinctNullableDates(all.Select(x => x.OrderExemptTransferStartDate)),
                ["OrderExemptTransferEndDate"] = DistinctNullableDates(all.Select(x => x.OrderExemptTransferEndDate)),
                ["EstimatedProcessCompletionDate"] = DistinctNullableDates(all.Select(x => x.EstimatedProcessCompletionDate)),
                ["SubProdStartDate"] = DistinctNullableDates(all.Select(x => x.SubProdStartDate)),
                ["SubProdRequireRecoveryDate"] = DistinctNullableDates(all.Select(x => x.SubProdRequireRecoveryDate)),
                ["SubProdRecoveryDeadline"] = DistinctNullableDates(all.Select(x => x.SubProdRecoveryDeadline)),
                ["SubInspStartDate"] = DistinctNullableDates(all.Select(x => x.SubInspStartDate)),
                ["SubInspRequireRecoveryDate"] = DistinctNullableDates(all.Select(x => x.SubInspRequireRecoveryDate)),
                ["SubInspRecoveryDeadline"] = DistinctNullableDates(all.Select(x => x.SubInspRecoveryDeadline)),

                // ===== 整数 =====
                ["TotalItemCount"] = DistinctInts(all.Select(x => x.TotalItemCount)),
                ["TotalQuantity"] = DistinctInts(all.Select(x => x.TotalQuantity)),
                // 主号计划执行状态：不返回 DISTINCT，前端回退 IntStatusDisplayHelper.GetMaterialPlanExecutionStatusOptions() 中文下拉（4 档）
                ["TotalBatchCount"] = DistinctInts(all.Select(x => x.TotalBatchCount)),
                ["InputQuantity"] = DistinctInts(all.Select(x => x.InputQuantity)),
                ["ValidBatchCount"] = DistinctInts(all.Select(x => x.ValidBatchCount)),
                ["ValidInputQuantity"] = DistinctInts(all.Select(x => x.ValidInputQuantity)),
                ["FlowTotalBatchCount"] = DistinctInts(all.Select(x => x.FlowTotalBatchCount)),
                ["FlowIncompleteBatchCount"] = DistinctInts(all.Select(x => x.FlowIncompleteBatchCount)),
                ["FlowMaxRemainingWorkDays"] = DistinctInts(all.Select(x => x.FlowMaxRemainingWorkDays)),
                ["WarehousingTotalQty"] = DistinctInts(all.Select(x => x.WarehousingTotalQty)),
                ["CriticalInboundQty"] = DistinctInts(all.Select(x => x.CriticalInboundQty)),
                ["CriticalExemptTransferQty"] = DistinctInts(all.Select(x => x.CriticalExemptTransferQty)),
                ["OrderInboundQty"] = DistinctInts(all.Select(x => x.OrderInboundQty)),
                ["OrderExemptTransferQty"] = DistinctInts(all.Select(x => x.OrderExemptTransferQty)),
                ["TotalRemainingWorkDays"] = DistinctNullableInts(all.Select(x => x.TotalRemainingWorkDays)),
                ["CapacityWorkDays"] = DistinctNullableInts(all.Select(x => x.CapacityWorkDays)),
                ["DaysDiffFromDelivery"] = DistinctNullableInts(all.Select(x => x.DaysDiffFromDelivery)),
                ["MaxBatchRemainingWorkDays"] = DistinctNullableInts(all.Select(x => x.MaxBatchRemainingWorkDays)),
                ["ProcessInspectionDefectQty"] = DistinctNullableInts(all.Select(x => x.ProcessInspectionDefectQty)),
                ["FinalInspectionDefectQty"] = DistinctNullableInts(all.Select(x => x.FinalInspectionDefectQty)),

                // ===== 小数 =====
                ["ConvertedFinishedDefectQty"] = DistinctNullableDecimals(all.Select(x => x.ConvertedFinishedDefectQty)),
                ["ConvertedFinishedDefectWeight"] = DistinctNullableDecimals(all.Select(x => x.ConvertedFinishedDefectWeight)),
                ["MinLength"] = DistinctNullableDecimals(all.Select(x => x.MinLength)),
                ["MaxLength"] = DistinctNullableDecimals(all.Select(x => x.MaxLength)),
                ["TotalMeters"] = DistinctDecimals(all.Select(x => x.TotalMeters)),
                ["TotalWeight"] = DistinctDecimals(all.Select(x => x.TotalWeight)),
                ["MaterialPlanRate"] = DistinctDecimals(all.Select(x => x.MaterialPlanRate)),
                ["ActualMaterialPlanRate"] = DistinctNullableDecimals(all.Select(x => x.ActualMaterialPlanRate)),
                ["InputWeight"] = DistinctDecimals(all.Select(x => x.InputWeight)),
                ["TheoreticalOutputQty"] = DistinctDecimals(all.Select(x => x.TheoreticalOutputQty)),
                ["PreLossOutputQty"] = DistinctDecimals(all.Select(x => x.PreLossOutputQty)),
                ["TheoreticalOutputWeight"] = DistinctDecimals(all.Select(x => x.TheoreticalOutputWeight)),
                ["InputOutputRatio"] = DistinctDecimals(all.Select(x => x.InputOutputRatio)),
                ["ValidInputWeight"] = DistinctDecimals(all.Select(x => x.ValidInputWeight)),
                ["ValidOutputQty"] = DistinctDecimals(all.Select(x => x.ValidOutputQty)),
                ["RealtimePreLossOutputQty"] = DistinctDecimals(all.Select(x => x.RealtimePreLossOutputQty)),
                ["ValidOutputWeight"] = DistinctDecimals(all.Select(x => x.ValidOutputWeight)),
                ["FlowOutputRatio"] = DistinctDecimals(all.Select(x => x.FlowOutputRatio)),
                ["WarehousingTotalWeight"] = DistinctDecimals(all.Select(x => x.WarehousingTotalWeight)),
                ["EffectiveInboundRatio"] = DistinctNullableDecimals(all.Select(x => x.EffectiveInboundRatio)),
                ["CriticalInboundRatio"] = DistinctNullableDecimals(all.Select(x => x.CriticalInboundRatio)),
                ["CriticalInboundWeight"] = DistinctDecimals(all.Select(x => x.CriticalInboundWeight)),
                ["CriticalExemptTransferRatio"] = DistinctNullableDecimals(all.Select(x => x.CriticalExemptTransferRatio)),
                ["CriticalExemptTransferWeight"] = DistinctDecimals(all.Select(x => x.CriticalExemptTransferWeight)),
                ["OrderInboundRatio"] = DistinctNullableDecimals(all.Select(x => x.OrderInboundRatio)),
                ["OrderInboundWeight"] = DistinctDecimals(all.Select(x => x.OrderInboundWeight)),
                ["OrderExemptTransferRatio"] = DistinctNullableDecimals(all.Select(x => x.OrderExemptTransferRatio)),
                ["OrderExemptTransferWeight"] = DistinctDecimals(all.Select(x => x.OrderExemptTransferWeight)),
                ["PiercingPlanWeight"] = DistinctDecimals(all.Select(x => x.PiercingPlanWeight)),
                ["PiercingSubOutWeight"] = DistinctDecimals(all.Select(x => x.PiercingSubOutWeight)),
                ["PiercingSubInWeight"] = DistinctDecimals(all.Select(x => x.PiercingSubInWeight)),
                ["PiercingSubPendingWeight"] = DistinctDecimals(all.Select(x => x.PiercingSubPendingWeight)),
                ["PiercingActualOrderWeight"] = DistinctDecimals(all.Select(x => x.PiercingActualOrderWeight)),
                ["PiercingActualMaterialPlanRate"] = DistinctNullableDecimals(all.Select(x => x.PiercingActualMaterialPlanRate)),
                ["SemiPlanWeight"] = DistinctDecimals(all.Select(x => x.SemiPlanWeight)),
                ["SemiOrderWeight"] = DistinctDecimals(all.Select(x => x.SemiOrderWeight)),
                ["SemiInWeight"] = DistinctDecimals(all.Select(x => x.SemiInWeight)),
                ["SemiPendingWeight"] = DistinctDecimals(all.Select(x => x.SemiPendingWeight)),
                ["SemiActualOrderWeight"] = DistinctDecimals(all.Select(x => x.SemiActualOrderWeight)),
                ["SemiActualMaterialPlanRate"] = DistinctNullableDecimals(all.Select(x => x.SemiActualMaterialPlanRate)),
                ["FinishPlanWeight"] = DistinctDecimals(all.Select(x => x.FinishPlanWeight)),
                ["FinishOrderWeight"] = DistinctDecimals(all.Select(x => x.FinishOrderWeight)),
                ["FinishInWeight"] = DistinctDecimals(all.Select(x => x.FinishInWeight)),
                ["FinishPendingWeight"] = DistinctDecimals(all.Select(x => x.FinishPendingWeight)),
                ["FinishActualOrderWeight"] = DistinctDecimals(all.Select(x => x.FinishActualOrderWeight)),
                ["FinishActualMaterialPlanRate"] = DistinctNullableDecimals(all.Select(x => x.FinishActualMaterialPlanRate)),
                ["PiercingOutWeight"] = DistinctDecimals(all.Select(x => x.PiercingOutWeight)),
                ["SemiOutWeight"] = DistinctDecimals(all.Select(x => x.SemiOutWeight)),
                ["FinishOutWeight"] = DistinctDecimals(all.Select(x => x.FinishOutWeight)),
                ["PiercingNonPickOutWeight"] = DistinctDecimals(all.Select(x => x.PiercingNonPickOutWeight)),
                ["PiercingPendingOutWeight"] = DistinctDecimals(all.Select(x => x.PiercingPendingOutWeight)),
                ["PiercingOutSelfUnopenedWeight"] = DistinctDecimals(all.Select(x => x.PiercingOutSelfUnopenedWeight)),
                ["PiercingOutOtherUnopenedWeight"] = DistinctDecimals(all.Select(x => x.PiercingOutOtherUnopenedWeight)),
                ["PiercingOutSelfUsedWeight"] = DistinctDecimals(all.Select(x => x.PiercingOutSelfUsedWeight)),
                ["PiercingOutOtherUsedWeight"] = DistinctDecimals(all.Select(x => x.PiercingOutOtherUsedWeight)),
                ["SemiNonPickOutWeight"] = DistinctDecimals(all.Select(x => x.SemiNonPickOutWeight)),
                ["SemiPendingOutWeight"] = DistinctDecimals(all.Select(x => x.SemiPendingOutWeight)),
                ["SemiOutSelfUnopenedWeight"] = DistinctDecimals(all.Select(x => x.SemiOutSelfUnopenedWeight)),
                ["SemiOutOtherUnopenedWeight"] = DistinctDecimals(all.Select(x => x.SemiOutOtherUnopenedWeight)),
                ["SemiOutSelfUsedWeight"] = DistinctDecimals(all.Select(x => x.SemiOutSelfUsedWeight)),
                ["SemiOutOtherUsedWeight"] = DistinctDecimals(all.Select(x => x.SemiOutOtherUsedWeight)),
                ["FinishNonPickOutWeight"] = DistinctDecimals(all.Select(x => x.FinishNonPickOutWeight)),
                ["FinishPendingOutWeight"] = DistinctDecimals(all.Select(x => x.FinishPendingOutWeight)),
                ["FinishOutSelfUnopenedWeight"] = DistinctDecimals(all.Select(x => x.FinishOutSelfUnopenedWeight)),
                ["FinishOutOtherUnopenedWeight"] = DistinctDecimals(all.Select(x => x.FinishOutOtherUnopenedWeight)),
                ["FinishOutSelfUsedWeight"] = DistinctDecimals(all.Select(x => x.FinishOutSelfUsedWeight)),
                ["FinishOutOtherUsedWeight"] = DistinctDecimals(all.Select(x => x.FinishOutOtherUsedWeight)),
                ["InventoryOutUnopenedWeight"] = DistinctDecimals(all.Select(x => x.InventoryOutUnopenedWeight)),
                ["InventoryOutSelfUsedWeight"] = DistinctDecimals(all.Select(x => x.InventoryOutSelfUsedWeight)),
                ["SplitInputWeight"] = DistinctDecimals(all.Select(x => x.SplitInputWeight)),
                ["SubProdMadeRatio"] = DistinctNullableDecimals(all.Select(x => x.SubProdMadeRatio)),
                ["SubProdRawQty"] = DistinctNullableInts(all.Select(x => x.SubProdRawQty)),
                ["SubProdRawWeight"] = DistinctNullableDecimals(all.Select(x => x.SubProdRawWeight)),
                ["SubProdTargetQty"] = DistinctNullableInts(all.Select(x => x.SubProdTargetQty)),
                ["SubProdTargetWeight"] = DistinctNullableDecimals(all.Select(x => x.SubProdTargetWeight)),
                ["SubProdRecoveredQty"] = DistinctNullableInts(all.Select(x => x.SubProdRecoveredQty)),
                ["SubProdRecoveredWeight"] = DistinctNullableDecimals(all.Select(x => x.SubProdRecoveredWeight)),
                ["SubInspMadeRatio"] = DistinctNullableDecimals(all.Select(x => x.SubInspMadeRatio)),
                ["SubInspRawQty"] = DistinctNullableInts(all.Select(x => x.SubInspRawQty)),
                ["SubInspRawWeight"] = DistinctNullableDecimals(all.Select(x => x.SubInspRawWeight)),
                ["SubInspTargetQty"] = DistinctNullableInts(all.Select(x => x.SubInspTargetQty)),
                ["SubInspTargetWeight"] = DistinctNullableDecimals(all.Select(x => x.SubInspTargetWeight)),
                ["SubInspRecoveredQty"] = DistinctNullableInts(all.Select(x => x.SubInspRecoveredQty)),
                ["SubInspRecoveredWeight"] = DistinctNullableDecimals(all.Select(x => x.SubInspRecoveredWeight)),
                // 待委外 / 待购量（计算列，与物料上下文缺少量同口径：Max(0, 计划 − 已下单)，不门控）
                ["PiercingPendingOutsourceWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingPlanWeight - x.PiercingSubOutWeight > 0m
                        ? x.PiercingPlanWeight - x.PiercingSubOutWeight : 0m)),
                ["SemiPendingPurchaseWeight"] = DistinctDecimals(all.Select(x =>
                    x.SemiPlanWeight - x.SemiOrderWeight > 0m
                        ? x.SemiPlanWeight - x.SemiOrderWeight : 0m)),
                ["FinishPendingPurchaseWeight"] = DistinctDecimals(all.Select(x =>
                    x.FinishPlanWeight - x.FinishOrderWeight > 0m
                        ? x.FinishPlanWeight - x.FinishOrderWeight : 0m)),
                ["RoughTubeProcessing"] = DistinctNullableDecimals(all.Select(x => x.RoughTubeProcessing)),
                ["InProcessRepair"] = DistinctNullableDecimals(all.Select(x => x.InProcessRepair)),
                ["ColdRoll110"] = DistinctNullableDecimals(all.Select(x => x.ColdRoll110)),
                ["ColdRoll90"] = DistinctNullableDecimals(all.Select(x => x.ColdRoll90)),
                ["ColdRoll60"] = DistinctNullableDecimals(all.Select(x => x.ColdRoll60)),
                ["ColdRoll50"] = DistinctNullableDecimals(all.Select(x => x.ColdRoll50)),
                ["ColdRoll30"] = DistinctNullableDecimals(all.Select(x => x.ColdRoll30)),
                ["ColdRoll20"] = DistinctNullableDecimals(all.Select(x => x.ColdRoll20)),
                ["LD50"] = DistinctNullableDecimals(all.Select(x => x.LD50)),
                ["ThreeRollColdRoll"] = DistinctNullableDecimals(all.Select(x => x.ThreeRollColdRoll)),
                ["LD15"] = DistinctNullableDecimals(all.Select(x => x.LD15)),
                ["ColdDraw"] = DistinctNullableDecimals(all.Select(x => x.ColdDraw)),
                ["PipeBending"] = DistinctNullableDecimals(all.Select(x => x.PipeBending)),
                ["PipeCorrugating"] = DistinctNullableDecimals(all.Select(x => x.PipeCorrugating)),
                ["PipeFinning"] = DistinctNullableDecimals(all.Select(x => x.PipeFinning)),

                // ===== G3 计算列（DTO 计算属性，实体无列，前端按表达式值筛选） =====
                ["TotalPlanWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
                   )),
                ["TotalAvailableWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                   )),
                ["TotalMissingWeight"] = DistinctDecimals(all.Select(x =>
                {
                    // 与 DTO 计算属性同口径：缺口 > 计划投料总重×3% 或 > 200kg 才取值，否则为 0（小缺口降噪）
                    var plan = x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
                       ;
                    var missing = plan - (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                       );
                    return MaterialPlanToleranceProvider.IsSignificantGap(missing, plan) ? missing : 0m;
                })),
                ["UnpurchasedWeight"] = DistinctDecimals(all.Select(x => x.UnpurchasedWeight)),

                // ===== G4「用料计划及执行实况」聚合列（2026-11-09 重构） =====
                ["PlanTotalWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight)),
                ["PlanOrderedWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight > 0m
                        ? x.PiercingSubOutWeight + x.SemiOrderWeight + x.FinishOrderWeight
                        : 0m)),
                ["ActualOrderWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingActualOrderWeight + x.SemiActualOrderWeight + x.FinishActualOrderWeight)),
                ["ArrivedTotalWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight)),
                ["OrderedPendingWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingSubPendingWeight + x.SemiPendingWeight + x.FinishPendingWeight)),
                ["ArrivedPendingOutWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingPendingOutWeight + x.SemiPendingOutWeight + x.FinishPendingOutWeight)),
                ["NonPickOutTotalWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingNonPickOutWeight + x.SemiNonPickOutWeight + x.FinishNonPickOutWeight)),
                ["OutSelfUnopenedTotalWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingOutSelfUnopenedWeight + x.SemiOutSelfUnopenedWeight + x.FinishOutSelfUnopenedWeight)),
                ["OutOtherUnopenedTotalWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingOutOtherUnopenedWeight + x.SemiOutOtherUnopenedWeight + x.FinishOutOtherUnopenedWeight)),
                ["OutSelfUsedTotalWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingOutSelfUsedWeight + x.SemiOutSelfUsedWeight + x.FinishOutSelfUsedWeight)),
                ["OutOtherUsedTotalWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingOutOtherUsedWeight + x.SemiOutOtherUsedWeight + x.FinishOutOtherUsedWeight)),
                ["OtherInventoryUnopenedWeight"] = DistinctDecimals(all.Select(x => x.InventoryOutUnopenedWeight)),
                ["OtherInventoryUsedWeight"] = DistinctDecimals(all.Select(x => x.InventoryOutSelfUsedWeight)),
                ["OtherSplitInputWeight"] = DistinctDecimals(all.Select(x => x.SplitInputWeight)),
                ["PendingInputTotalWeight"] = DistinctDecimals(all.Select(x =>
                {
                    // 未购量（落库列，2026-12-31 起按计划口径）+ 已购未到 + 到料未出库 + 到料出库未开卡 + 其它投料库料未开卡
                    return x.UnpurchasedWeight
                        + x.PiercingSubPendingWeight + x.SemiPendingWeight + x.FinishPendingWeight
                        + x.PiercingPendingOutWeight + x.SemiPendingOutWeight + x.FinishPendingOutWeight
                        + x.PiercingOutSelfUnopenedWeight + x.SemiOutSelfUnopenedWeight + x.FinishOutSelfUnopenedWeight
                        + x.InventoryOutUnopenedWeight;
                })),
                ["TotalBatchInputWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingOutSelfUsedWeight + x.SemiOutSelfUsedWeight + x.FinishOutSelfUsedWeight
                    + x.InventoryOutSelfUsedWeight + x.SplitInputWeight)),
                // G4 估算列（2026-11-10）：口径与 DTO 计算属性一致，统一走 MaterialPlanEstimateHelper；
                // 候选值按显示精度收敛（RoundRate），否则 C# 全精度值与 SQL 除法精度不一致 → 选了筛不出行
                ["UnplannedInputRate"] = DistinctDecimals(all.Select(x =>
                    MaterialPlanEstimateHelper.RoundRate(MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
                        x.LengthStatus.IsFixedFamily(),
                        x.TotalQuantity,
                        x.InventoryOutSelfUsedQuantity, x.SplitInputQuantity, x.InventoryOutUnopenedQuantity,
                        x.TotalWeight, x.InventoryOutSelfUsedWeight, x.SplitInputWeight, x.InventoryOutUnopenedWeight)))),
                ["DivertedInputRate"] = DistinctDecimals(all.Select(x =>
                    MaterialPlanEstimateHelper.RoundRate(MaterialPlanEstimateHelper.ComputeDivertedInputRate(
                        x.PiercingActualOrderWeight + x.SemiActualOrderWeight + x.FinishActualOrderWeight,
                        x.ActualMaterialPlanRate ?? 0m,
                        x.PiercingOutOtherUnopenedWeight + x.PiercingOutOtherUsedWeight
                            + x.SemiOutOtherUnopenedWeight + x.SemiOutOtherUsedWeight
                            + x.FinishOutOtherUnopenedWeight + x.FinishOutOtherUsedWeight)))),
                ["EstimatedInputRatio"] = DistinctDecimals(all.Select(x =>
                    MaterialPlanEstimateHelper.RoundRate(MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(
                        x.FlowOutputRatio, x.OrderExemptTransferRatio ?? 0m,
                        MaterialPlanEstimateHelper.ComputeEstimatedPendingRate(
                            x.UnpurchasedMaterialPlanRate, x.PurchasedPendingMaterialPlanRate),
                        MaterialPlanEstimateHelper.ComputeUnopenedPendingRate(
                            x.TotalWeight, x.InventoryOutUnopenedWeight),
                        (x.SubProdMadeRatio ?? x.SubInspMadeRatio ?? 0m))))),
                // 估算用料状态走枚举下拉（同 MaterialPlanStatus），不返回 DISTINCT
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    // ====== G3 计算列排序表达式（SQL 可翻译，供 ApplySorting 复用） ======

    /// <summary>计划投料总重量 = G4~G8 五个计划量之和</summary>
    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G3TotalPlanWeightExpr =
        x => x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
           ;

    /// <summary>现可投料总重量 = G4委外到货 + G5采购到货 + G6采购到货 + G7出库量 + G8投料量（到货量口径：下单≠到货，未收货的量不视为"现可投料"）</summary>
    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G3TotalAvailableWeightExpr =
        x => x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
           ;

    /// <summary>理论缺失总料重量 = 计划投料总重 − 现可投料总重；仅当缺口 &gt; 计划投料总重×3%（InputConsistencyTolerance）**或** &gt; 200kg（GapMinWeight）才取值，否则为 0（与 DTO 计算属性同口径）。
    /// ⚠️ 不能用 Math.Max —— EF Core 无法翻译 System.Math.Max（SQL 排序/筛选会 500），必须写成 SQL 可翻译的内联三元。
    /// ⚠️ 容差不能直接引用静态属性（EF 无法翻译），在 Build 方法内捕获为局部变量（EF 参数化，仿 BuildPlanInputConsistencyExpr）。</summary>
    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G3TotalMissingWeightExpr =
        BuildTotalMissingWeightExpr();

    private static System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> BuildTotalMissingWeightExpr()
    {
        // 捕获 MaterialPlanToleranceProvider 当前快照：类初始化时取一次（与档5缺口率阈值同源 InputConsistencyTolerance + GapMinWeight）
        var tol = MaterialPlanToleranceProvider.InputConsistencyTolerance;
        var minW = MaterialPlanToleranceProvider.GapMinWeight;
        return x => ((x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
                   )
                    - (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                   )
                > (x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
                   ) * tol)
                || ((x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
                   )
                    - (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                   ) > minW)
                ? (x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
                   )
                    - (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                   )
                : 0m;
    }

    /// <summary>未购量(kg) = 落库列（2026-12-31 起按计划口径：Σ三档 Max0(计划重量 − 已购重量)，无计划为 0；详见 FillEstimateBaseColumns）。</summary>
    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G3UnpurchasedWeightExpr =
        x => x.UnpurchasedWeight;

    // ====== G4「用料计划及执行实况」聚合列排序表达式（2026-11-09 重构，与 DTO 计算属性同口径） ======
    // ⚠️ 2026-11-10 公式实体已抽到共享类 MaterialPlanExecutionExpressions（工单用料页 9 列共用同一口径）。
    //    此处仅保留字段别名，内部引用零改动；改公式请改共享类，勿在此重定义。

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4PlanTotalWeightExpr =
        MaterialPlanExecutionExpressions.PlanTotalWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4PlanOrderedWeightExpr =
        MaterialPlanExecutionExpressions.PlanOrderedWeight;

    // 实购量（2026-12-30）：三档实购重量之和，与用料计划无关
    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4ActualOrderWeightExpr =
        MaterialPlanExecutionExpressions.ActualOrderWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4ArrivedTotalWeightExpr =
        MaterialPlanExecutionExpressions.ArrivedTotalWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4OrderedPendingWeightExpr =
        MaterialPlanExecutionExpressions.OrderedPendingWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4ArrivedPendingOutWeightExpr =
        MaterialPlanExecutionExpressions.ArrivedPendingOutWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4NonPickOutTotalWeightExpr =
        MaterialPlanExecutionExpressions.NonPickOutTotalWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4OutSelfUnopenedTotalWeightExpr =
        MaterialPlanExecutionExpressions.OutSelfUnopenedTotalWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4OutOtherUnopenedTotalWeightExpr =
        MaterialPlanExecutionExpressions.OutOtherUnopenedTotalWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4OutSelfUsedTotalWeightExpr =
        MaterialPlanExecutionExpressions.OutSelfUsedTotalWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4OutOtherUsedTotalWeightExpr =
        MaterialPlanExecutionExpressions.OutOtherUsedTotalWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4OtherInventoryUnopenedWeightExpr =
        MaterialPlanExecutionExpressions.InventoryUnopenedWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4OtherInventoryUsedWeightExpr =
        MaterialPlanExecutionExpressions.InventoryUsedWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4OtherSplitInputWeightExpr =
        MaterialPlanExecutionExpressions.SplitInputWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4PendingInputTotalWeightExpr =
        MaterialPlanExecutionExpressions.PendingInputTotalWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4TotalBatchInputWeightExpr =
        MaterialPlanExecutionExpressions.TotalBatchInputWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4UnplannedInputRateExpr =
        MaterialPlanExecutionExpressions.UnplannedInputRate;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4DivertedInputRateExpr =
        MaterialPlanExecutionExpressions.DivertedInputRate;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4EstimatedInputRatioExpr =
        MaterialPlanExecutionExpressions.EstimatedInputRatio;

    /// <summary>
    /// 三率（计划外投料率 / 被挪用投料率 / 估算投料总比）的「in」筛选：复用排序列表达式（与 DTO 计算属性同口径），
    /// 两侧均按显示精度（<see cref="MaterialPlanEstimateHelper.RateFilterDecimals"/>）收敛后比较。
    /// ⚠️ 必须收敛：候选值来自 filter-contexts（同样已收敛），而表达式在 SQL 内按 decimal 除法全精度计算，
    /// 不收敛则「选 13.6 → 筛出 0 行」。表达式侧用 Math.Round(expr, n)，EF 翻译为 SQL ROUND（后端与前端 F1 同向）。
    /// </summary>
    private static IQueryable<WorkOrderExecutionSummary> ApplyRateInFilter(
        IQueryable<WorkOrderExecutionSummary> query,
        System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> rateExpr,
        List<decimal> vals)
    {
        var normalized = vals.Select(MaterialPlanEstimateHelper.RoundRate).ToList();
        var roundedBody = System.Linq.Expressions.Expression.Call(
            typeof(Math),
            nameof(Math.Round),
            Type.EmptyTypes,
            rateExpr.Body,
            System.Linq.Expressions.Expression.Constant(MaterialPlanEstimateHelper.RateFilterDecimals));
        var containsBody = System.Linq.Expressions.Expression.Call(
            typeof(Enumerable),
            nameof(Enumerable.Contains),
            new[] { typeof(decimal) },
            System.Linq.Expressions.Expression.Constant(normalized),
            roundedBody);
        var predicate = System.Linq.Expressions.Expression.Lambda<Func<WorkOrderExecutionSummary, bool>>(
            containsBody, rateExpr.Parameters[0]);
        return query.Where(predicate);
    }

    // ====== 待委外 / 待购量（子组明细列，与物料上下文缺少量同口径：Max(0, 计划 − 已下单)，不门控） ======
    // ⚠️ 不能用 Math.Max —— EF Core 无法翻译 System.Math.Max（SQL 排序/筛选会 500），必须写成内联三元。

    /// <summary>待委外 = Max(0, 穿孔计划量 − 穿孔委外量)</summary>
    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G5PiercingPendingOutsourceWeightExpr =
        x => x.PiercingPlanWeight - x.PiercingSubOutWeight > 0m
            ? x.PiercingPlanWeight - x.PiercingSubOutWeight : 0m;

    /// <summary>荒管待购量 = Max(0, 荒管计划量 − 荒管采购量)</summary>
    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G6SemiPendingPurchaseWeightExpr =
        x => x.SemiPlanWeight - x.SemiOrderWeight > 0m
            ? x.SemiPlanWeight - x.SemiOrderWeight : 0m;

    /// <summary>成品待购量 = Max(0, 成品计划量 − 成品采购量)</summary>
    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G7FinishPendingPurchaseWeightExpr =
        x => x.FinishPlanWeight - x.FinishOrderWeight > 0m
            ? x.FinishPlanWeight - x.FinishOrderWeight : 0m;

    /// <summary>
    /// 用投料核查（0 =「-」正常 1 =「疑问」，与 DTO 计算属性一致）：
    /// 「总量-待投料」&gt; 0 且（工单流转状态 = 满足(2)/超量(3) 或 工单关注 = 工单完成(1)）→ 1，否则 0。
    /// 语义：账上还挂着未投完的料，但生产侧已宣称不再需要投料 → 数据矛盾。
    /// </summary>
    private static System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, int>> BuildPlanInputConsistencyExpr()
        // 公式唯一实现见 MaterialPlanExecutionExpressions.PlanInputConsistency（工单用料页同用）
        => MaterialPlanExecutionExpressions.PlanInputConsistency;

    /// <summary>
    /// G3 计算列筛选：计划投料总重/现可投料总重/理论缺失总料重（decimal）与用投料核查（int 2 档：0「-」/1「疑问」）。
    /// 这些是 DTO 计算属性，实体无对应列，通用反射筛选（ApplyFilters）覆盖不到，故内联表达式 WHERE（EF 可翻译为 CASE/IN）。
    /// 仅支持 "in" 操作符（与前端 ExcelFilter 一致）。
    /// </summary>
    /// <summary>
    /// 批七十一 三字段（标准牌号/交态附录/壁厚类型）筛选：读模型无对应列，
    /// 通用反射筛选（<see cref="QueryableExtensions.ApplyFilters"/>）按属性名匹配不到会静默跳过 → 此处按源 WorkOrder 关联子查询筛选。
    /// </summary>
    private static IQueryable<WorkOrderExecutionSummary> ApplyWorkOrderFieldFilters(
        IQueryable<WorkOrderExecutionSummary> query,
        IQueryable<WoEntity> workOrders,
        List<FilterDescriptor>? filters)
    {
        if (filters == null || filters.Count == 0) return query;

        foreach (var f in filters)
        {
            if (f.Values == null || f.Values.Count == 0) continue;

            switch (f.Field)
            {
                case "StandardGrade":
                    query = query.Where(x =>
                        workOrders.Where(w => w.Id == x.WorkOrderId && f.Values.Contains(w.StandardGrade ?? "")).Any());
                    break;
                case "DeliveryStateAppendix":
                    query = query.Where(x =>
                        workOrders.Where(w => w.Id == x.WorkOrderId && f.Values.Contains(w.DeliveryStateAppendix ?? "")).Any());
                    break;
                case "WallThicknessType":
                    var wallThicknessVals = f.Values
                        .Select(v => Enum.TryParse<WallThicknessType>(v, out var t) ? (WallThicknessType?)t : null)
                        .Where(v => v.HasValue).Select(v => v!.Value).ToList();
                    if (wallThicknessVals.Count > 0)
                        query = query.Where(x =>
                            workOrders.Where(w => w.Id == x.WorkOrderId && wallThicknessVals.Contains(w.WallThicknessType)).Any());
                    break;
            }
        }

        return query;
    }

    internal static IQueryable<WorkOrderExecutionSummary> ApplyComputedFilters(
        IQueryable<WorkOrderExecutionSummary> query, List<FilterDescriptor>? filters)
    {
        if (filters == null || filters.Count == 0) return query;

        foreach (var f in filters)
        {
            if (string.IsNullOrWhiteSpace(f.Field) || f.Values == null || f.Values.Count == 0)
                continue;

            switch (f.Field.ToLowerInvariant())
            {
                case "totalplanweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
                       ));
                    break;
                }
                case "totalavailableweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                       ));
                    break;
                }
                case "totalmissingweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    // 捕获当前容差（与 DTO 计算属性同口径：缺口 > 计划×3% 或 > 200kg 才取值，否则 0）
                    var tol = MaterialPlanToleranceProvider.InputConsistencyTolerance;
                    var minW = MaterialPlanToleranceProvider.GapMinWeight;
                    // ⚠️ 不能用 Math.Max —— EF Core 无法翻译，SQL 筛选会 500，必须写成内联三元
                    query = query.Where(x => vals.Contains(
                        ((x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
                           )
                            - (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                               )
                            > (x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
                               ) * tol)
                        || ((x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
                               )
                            - (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                               )
                            > minW)
                            ? (x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
                               )
                                - (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                                   )
                            : 0m));
                    break;
                }
                case "unpurchasedweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    // 落库列（2026-12-31 起按计划口径）
                    query = query.Where(x => vals.Contains(x.UnpurchasedWeight));
                    break;
                }
                // ===== G4「用料计划及执行实况」聚合列（2026-11-09 重构） =====
                case "plantotalweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight));
                    break;
                }
                case "planorderedweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingSubOutWeight + x.SemiOrderWeight + x.FinishOrderWeight));
                    break;
                }
                case "actualorderweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingActualOrderWeight + x.SemiActualOrderWeight + x.FinishActualOrderWeight));
                    break;
                }
                case "piercingpendingoutsourceweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    // 与 DTO 同口径：Max(0, 穿孔计划量 − 穿孔委外量)，不门控
                    query = query.Where(x => vals.Contains(
                        x.PiercingPlanWeight - x.PiercingSubOutWeight > 0m
                            ? x.PiercingPlanWeight - x.PiercingSubOutWeight : 0m));
                    break;
                }
                case "semipendingpurchaseweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.SemiPlanWeight - x.SemiOrderWeight > 0m
                            ? x.SemiPlanWeight - x.SemiOrderWeight : 0m));
                    break;
                }
                case "finishpendingpurchaseweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.FinishPlanWeight - x.FinishOrderWeight > 0m
                            ? x.FinishPlanWeight - x.FinishOrderWeight : 0m));
                    break;
                }
                case "arrivedtotalweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight));
                    break;
                }
                case "orderedpendingweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingSubPendingWeight + x.SemiPendingWeight + x.FinishPendingWeight));
                    break;
                }
                case "arrivedpendingoutweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingPendingOutWeight + x.SemiPendingOutWeight + x.FinishPendingOutWeight));
                    break;
                }
                case "nonpickouttotalweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingNonPickOutWeight + x.SemiNonPickOutWeight + x.FinishNonPickOutWeight));
                    break;
                }
                case "outselfunopenedtotalweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingOutSelfUnopenedWeight + x.SemiOutSelfUnopenedWeight + x.FinishOutSelfUnopenedWeight));
                    break;
                }
                case "outotherunopenedtotalweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingOutOtherUnopenedWeight + x.SemiOutOtherUnopenedWeight + x.FinishOutOtherUnopenedWeight));
                    break;
                }
                case "outselfusedtotalweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingOutSelfUsedWeight + x.SemiOutSelfUsedWeight + x.FinishOutSelfUsedWeight));
                    break;
                }
                case "outotherusedtotalweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingOutOtherUsedWeight + x.SemiOutOtherUsedWeight + x.FinishOutOtherUsedWeight));
                    break;
                }
                case "otherinventoryunopenedweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(x.InventoryOutUnopenedWeight));
                    break;
                }
                case "otherinventoryusedweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(x.InventoryOutSelfUsedWeight));
                    break;
                }
                case "othersplitinputweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(x.SplitInputWeight));
                    break;
                }
                case "pendinginputtotalweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    // 与 DTO 计算属性同口径：未购量（落库列）+ 已购未到 + 到料未出库 + 到料出库未开卡 + 其它投料库料未开卡
                    query = query.Where(x => vals.Contains(
                        x.UnpurchasedWeight
                        + x.PiercingSubPendingWeight + x.SemiPendingWeight + x.FinishPendingWeight
                        + x.PiercingPendingOutWeight + x.SemiPendingOutWeight + x.FinishPendingOutWeight
                        + x.PiercingOutSelfUnopenedWeight + x.SemiOutSelfUnopenedWeight + x.FinishOutSelfUnopenedWeight
                        + x.InventoryOutUnopenedWeight));
                    break;
                }
                case "totalbatchinputweight":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(
                        x.PiercingOutSelfUsedWeight + x.SemiOutSelfUsedWeight + x.FinishOutSelfUsedWeight
                        + x.InventoryOutSelfUsedWeight + x.SplitInputWeight));
                    break;
                }
                case "unplannedinputrate":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    // 复用排序表达式（与 DTO 同口径），按显示精度收敛后比较
                    query = ApplyRateInFilter(query, G4UnplannedInputRateExpr, vals);
                    break;
                }
                case "divertedinputrate":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    // 复用排序表达式：生产侧/外购侧分别折算（与 DTO 同口径）
                    query = ApplyRateInFilter(query, G4DivertedInputRateExpr, vals);
                    break;
                }
                case "estimatedinputratio":
                {
                    var vals = ParseDecimalValues(f.Values);
                    if (vals.Count == 0) break;
                    // 复用排序表达式（含 [0,999] 钳制），与 DTO 同口径
                    query = ApplyRateInFilter(query, G4EstimatedInputRatioExpr, vals);
                    break;
                }
                case "estimatedinputstatus":
                {
                    var vals = ParseIntValues(f.Values);
                    if (vals.Count == 0) break;
                    query = query.Where(x => vals.Contains(x.EstimatedInputStatus));
                    break;
                }
                case "planinputconsistency":
                {
                    var vals = ParseIntValues(f.Values);
                    if (vals.Count == 0) break;
                    // 与排序表达式/DTO 计算属性同口径（表达式树不支持模式匹配与 Math.Max，一律内联三元）
                    query = query.Where(x => vals.Contains(
                        (x.UnpurchasedWeight
                        + x.PiercingSubPendingWeight + x.SemiPendingWeight + x.FinishPendingWeight
                        + x.PiercingPendingOutWeight + x.SemiPendingOutWeight + x.FinishPendingOutWeight
                        + x.PiercingOutSelfUnopenedWeight + x.SemiOutSelfUnopenedWeight + x.FinishOutSelfUnopenedWeight
                        + x.InventoryOutUnopenedWeight) > 0m
                        && (x.FlowStatus == 2 || x.FlowStatus == 3 || x.ScheduleStage == 1)
                            ? 1 : 0));
                    break;
                }
            }
        }

        return query;
    }

    /// <summary>
    /// 「订单阶段」筛选：按订单读模型 ScheduleStage 过滤（跨表，通用反射筛选覆盖不到）。
    /// 空串值 = 未排（无订单读模型行）。
    /// </summary>
    internal static IQueryable<WorkOrderExecutionSummary> ApplyOrderScheduleStageFilter(
        IQueryable<WorkOrderExecutionSummary> query,
        IQueryable<OrderListSummary> orderSummaries,
        List<FilterDescriptor>? filters)
    {
        var f = filters?.FirstOrDefault(x =>
            string.Equals(x.Field, "OrderScheduleStage", StringComparison.OrdinalIgnoreCase));
        if (f?.Values == null || f.Values.Count == 0) return query;

        var vals = ParseIntValues(f.Values);
        var includeUnplanned = f.Values.Any(string.IsNullOrWhiteSpace);

        if (includeUnplanned && vals.Count > 0)
        {
            query = query.Where(x =>
                !orderSummaries.Any(s => s.OrderNumber == x.SalesOrderNo)
                || orderSummaries.Any(s => s.OrderNumber == x.SalesOrderNo
                    && s.ScheduleStage != null && vals.Contains(s.ScheduleStage.Value)));
        }
        else if (includeUnplanned)
        {
            query = query.Where(x => !orderSummaries.Any(s => s.OrderNumber == x.SalesOrderNo));
        }
        else if (vals.Count > 0)
        {
            query = query.Where(x =>
                orderSummaries.Any(s => s.OrderNumber == x.SalesOrderNo
                    && s.ScheduleStage != null && vals.Contains(s.ScheduleStage.Value)));
        }

        return query;
    }

    /// <summary>
    /// 回填「订单工单分布」：本页涉及订单 → 一次按 (订单号, 工单阶段) 分组计数。
    /// 固定顺序 锁/产/检/停/完，零值省略，无数据 "-"（与订单阶段同一工单集合，不受列表筛选影响）。
    /// </summary>
    private async Task FillOrderWorkOrderDistributionAsync(List<WorkOrderExecutionSummaryDto> items)
    {
        if (items.Count == 0) return;

        var orderNos = items
            .Select(i => i.SalesOrderNo)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (orderNos.Count == 0) return;

        var buckets = await _context.Set<WorkOrderExecutionSummary>()
            .AsNoTracking()
            .Where(e => orderNos.Contains(e.SalesOrderNo))
            .GroupBy(e => new { e.SalesOrderNo, e.ScheduleStage })
            .Select(g => new { g.Key.SalesOrderNo, g.Key.ScheduleStage, Count = g.Count() })
            .ToListAsync();

        // SQL Server 排序规则不区分大小写；内存字典仍显式忽略大小写
        var byOrder = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in buckets)
        {
            if (b.ScheduleStage < 0 || b.ScheduleStage > 4) continue;
            if (!byOrder.TryGetValue(b.SalesOrderNo, out var counts))
            {
                counts = new int[5]; // 下标=阶段：0暂停 1完成 2原锁 3在产 4成检
                byOrder[b.SalesOrderNo] = counts;
            }
            counts[b.ScheduleStage] = b.Count;
        }

        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.SalesOrderNo)) continue;
            if (byOrder.TryGetValue(item.SalesOrderNo, out var counts))
                item.OrderWorkOrderDistribution = FormatDistribution(counts);
        }
    }

    /// <summary>订单工单分布文本：固定顺序 锁/产/检/停/完，零值省略；全 0 → "-"（统一出口 OrderStageDistributionHelper）</summary>
    internal static string FormatDistribution(int[] counts) => OrderStageDistributionHelper.FormatDistribution(counts);

    private static List<decimal> ParseDecimalValues(List<string> values)
    {
        var list = new List<decimal>();
        foreach (var v in values)
            if (decimal.TryParse(v, out var d)) list.Add(d);
        return list;
    }

    private static List<int> ParseIntValues(List<string> values)
    {
        var list = new List<int>();
        foreach (var v in values)
            if (int.TryParse(v, out var n)) list.Add(n);
        return list;
    }

    private static IQueryable<WorkOrderExecutionSummary> ApplySorting(
        IQueryable<WorkOrderExecutionSummary> query,
        IQueryable<WoEntity> workOrders,
        IQueryable<OrderListSummary> orderSummaries,
        string sortBy,
        bool isDescending)
    {
        var key = sortBy?.ToLower() ?? "workorderno";
        return (key, isDescending) switch
        {
            ("workorderno", false) => query.OrderBy(x => x.WorkOrderNo),
            ("workorderno", true) => query.OrderByDescending(x => x.WorkOrderNo),
            ("salesman", false) => query.OrderBy(x => x.Salesman),
            ("salesman", true) => query.OrderByDescending(x => x.Salesman),
            ("customershortname", false) => query.OrderBy(x => x.CustomerShortName),
            ("customershortname", true) => query.OrderByDescending(x => x.CustomerShortName),
            ("signdate", false) => query.OrderBy(x => x.SignDate),
            ("signdate", true) => query.OrderByDescending(x => x.SignDate),
            ("deliverydate", false) => query.OrderBy(x => x.DeliveryDate),
            ("deliverydate", true) => query.OrderByDescending(x => x.DeliveryDate),
            ("salesorderno", false) => query.OrderBy(x => x.SalesOrderNo),
            ("salesorderno", true) => query.OrderByDescending(x => x.SalesOrderNo),
            // 订单执行阶段（跨表子查询；无订单读模型排最后，哨兵 99 避免 null 排序歧义）
            ("orderschedulestage", false) => query.OrderBy(x => orderSummaries
                .Where(s => s.OrderNumber == x.SalesOrderNo)
                .Select(s => (int?)s.ScheduleStage).FirstOrDefault() ?? 99),
            ("orderschedulestage", true) => query.OrderByDescending(x => orderSummaries
                .Where(s => s.OrderNumber == x.SalesOrderNo)
                .Select(s => (int?)s.ScheduleStage).FirstOrDefault() ?? 99),
            ("plantgrade", false) => query.OrderBy(x => x.PlantGrade),
            ("plantgrade", true) => query.OrderByDescending(x => x.PlantGrade),
            ("specification", false) => query.OrderBy(x => x.Specification),
            ("specification", true) => query.OrderByDescending(x => x.Specification),
            ("totalquantity", false) => query.OrderBy(x => x.TotalQuantity),
            ("totalquantity", true) => query.OrderByDescending(x => x.TotalQuantity),
            ("totalweight", false) => query.OrderBy(x => x.TotalWeight),
            ("totalweight", true) => query.OrderByDescending(x => x.TotalWeight),
            ("inputquantity", false) => query.OrderBy(x => x.InputQuantity),
            ("inputquantity", true) => query.OrderByDescending(x => x.InputQuantity),
            ("inputweight", false) => query.OrderBy(x => x.InputWeight),
            ("inputweight", true) => query.OrderByDescending(x => x.InputWeight),
            ("inputoutputratio", false) => query.OrderBy(x => x.InputOutputRatio),
            ("inputoutputratio", true) => query.OrderByDescending(x => x.InputOutputRatio),
            ("inputstatus", false) => query.OrderBy(x => x.InputStatus),
            ("inputstatus", true) => query.OrderByDescending(x => x.InputStatus),
            ("lastrefreshtime", false) => query.OrderBy(x => x.LastRefreshTime),
            ("lastrefreshtime", true) => query.OrderByDescending(x => x.LastRefreshTime),
            ("delaypenalty", false) => query.OrderBy(x => x.DelayPenalty),
            ("delaypenalty", true) => query.OrderByDescending(x => x.DelayPenalty),
            ("settlementmethod", false) => query.OrderBy(x => x.SettlementMethod),
            ("settlementmethod", true) => query.OrderByDescending(x => x.SettlementMethod),
            ("materialname", false) => query.OrderBy(x => x.MaterialName),
            ("materialname", true) => query.OrderByDescending(x => x.MaterialName),
            ("deliverystate", false) => query.OrderBy(x => x.DeliveryState),
            ("deliverystate", true) => query.OrderByDescending(x => x.DeliveryState),
            ("lengthstatus", false) => query.OrderBy(x => x.LengthStatus),
            ("lengthstatus", true) => query.OrderByDescending(x => x.LengthStatus),
            ("minlength", false) => query.OrderBy(x => x.MinLength ?? 0),
            ("minlength", true) => query.OrderByDescending(x => x.MinLength ?? 0),
            ("maxlength", false) => query.OrderBy(x => x.MaxLength ?? 0),
            ("maxlength", true) => query.OrderByDescending(x => x.MaxLength ?? 0),
            ("totalitemcount", false) => query.OrderBy(x => x.TotalItemCount),
            ("totalitemcount", true) => query.OrderByDescending(x => x.TotalItemCount),
            ("totalmeters", false) => query.OrderBy(x => x.TotalMeters),
            ("totalmeters", true) => query.OrderByDescending(x => x.TotalMeters),
            ("materialplanrate", false) => query.OrderBy(x => x.MaterialPlanRate),
            ("materialplanrate", true) => query.OrderByDescending(x => x.MaterialPlanRate),
            ("materialplanstatus", false) => query.OrderBy(x => x.MaterialPlanStatus),
            ("materialplanstatus", true) => query.OrderByDescending(x => x.MaterialPlanStatus),
            ("materialplanexecutionstatus", false) => query.OrderBy(x => x.MaterialPlanExecutionStatus),
            ("materialplanexecutionstatus", true) => query.OrderByDescending(x => x.MaterialPlanExecutionStatus),
            ("processcycle", false) => query.OrderBy(x => x.ProcessCycle),
            ("processcycle", true) => query.OrderByDescending(x => x.ProcessCycle),
            ("materialplanproportion", false) => query.OrderBy(x => x.MaterialPlanProportion ?? ""),
            ("materialplanproportion", true) => query.OrderByDescending(x => x.MaterialPlanProportion ?? ""),
            ("theoreticalcutoffdate", false) => query.OrderBy(x => x.TheoreticalCutoffDate),
            ("theoreticalcutoffdate", true) => query.OrderByDescending(x => x.TheoreticalCutoffDate),
            ("cutoffarrivaldate", false) => query.OrderBy(x => x.CutoffArrivalDate),
            ("cutoffarrivaldate", true) => query.OrderByDescending(x => x.CutoffArrivalDate),

            // G15 次品总量
            ("processinspectiondefectqty", false) => query.OrderBy(x => x.ProcessInspectionDefectQty),
            ("processinspectiondefectqty", true) => query.OrderByDescending(x => x.ProcessInspectionDefectQty),
            ("finalinspectiondefectqty", false) => query.OrderBy(x => x.FinalInspectionDefectQty),
            ("finalinspectiondefectqty", true) => query.OrderByDescending(x => x.FinalInspectionDefectQty),
            ("convertedfinisheddefectqty", false) => query.OrderBy(x => x.ConvertedFinishedDefectQty),
            ("convertedfinisheddefectqty", true) => query.OrderByDescending(x => x.ConvertedFinishedDefectQty),
            ("convertedfinisheddefectweight", false) => query.OrderBy(x => x.ConvertedFinishedDefectWeight),
            ("convertedfinisheddefectweight", true) => query.OrderByDescending(x => x.ConvertedFinishedDefectWeight),

            ("inputstartdate", false) => query.OrderBy(x => x.InputStartDate),
            ("inputstartdate", true) => query.OrderByDescending(x => x.InputStartDate),
            ("inputenddate", false) => query.OrderBy(x => x.InputEndDate),
            ("inputenddate", true) => query.OrderByDescending(x => x.InputEndDate),
            ("totalbatchcount", false) => query.OrderBy(x => x.TotalBatchCount),
            ("totalbatchcount", true) => query.OrderByDescending(x => x.TotalBatchCount),
            ("theoreticaloutputqty", false) => query.OrderBy(x => x.TheoreticalOutputQty),
            ("theoreticaloutputqty", true) => query.OrderByDescending(x => x.TheoreticalOutputQty),
            ("prelossoutputqty", false) => query.OrderBy(x => x.PreLossOutputQty),
            ("prelossoutputqty", true) => query.OrderByDescending(x => x.PreLossOutputQty),
            ("theoreticaloutputweight", false) => query.OrderBy(x => x.TheoreticalOutputWeight),
            ("theoreticaloutputweight", true) => query.OrderByDescending(x => x.TheoreticalOutputWeight),
            ("validbatchcount", false) => query.OrderBy(x => x.ValidBatchCount),
            ("validbatchcount", true) => query.OrderByDescending(x => x.ValidBatchCount),
            ("validinputquantity", false) => query.OrderBy(x => x.ValidInputQuantity),
            ("validinputquantity", true) => query.OrderByDescending(x => x.ValidInputQuantity),
            ("validinputweight", false) => query.OrderBy(x => x.ValidInputWeight),
            ("validinputweight", true) => query.OrderByDescending(x => x.ValidInputWeight),
            ("validoutputqty", false) => query.OrderBy(x => x.ValidOutputQty),
            ("validoutputqty", true) => query.OrderByDescending(x => x.ValidOutputQty),
            ("realtimeprelossoutputqty", false) => query.OrderBy(x => x.RealtimePreLossOutputQty),
            ("realtimeprelossoutputqty", true) => query.OrderByDescending(x => x.RealtimePreLossOutputQty),
            ("validoutputweight", false) => query.OrderBy(x => x.ValidOutputWeight),
            ("validoutputweight", true) => query.OrderByDescending(x => x.ValidOutputWeight),
            // G12
            ("flowoutputratio", false) => query.OrderBy(x => x.FlowOutputRatio),
            ("flowoutputratio", true) => query.OrderByDescending(x => x.FlowOutputRatio),
            ("flowtotalbatchcount", false) => query.OrderBy(x => x.FlowTotalBatchCount),
            ("flowtotalbatchcount", true) => query.OrderByDescending(x => x.FlowTotalBatchCount),
            ("flowincompletebatchcount", false) => query.OrderBy(x => x.FlowIncompleteBatchCount),
            ("flowincompletebatchcount", true) => query.OrderByDescending(x => x.FlowIncompleteBatchCount),
            ("flowmaxremainingworkdays", false) => query.OrderBy(x => x.FlowMaxRemainingWorkDays),
            ("flowmaxremainingworkdays", true) => query.OrderByDescending(x => x.FlowMaxRemainingWorkDays),
            ("flowstatus", false) => query.OrderBy(x => x.FlowStatus),
            ("flowstatus", true) => query.OrderByDescending(x => x.FlowStatus),

            // G15
            ("warehousingstartdate", false) => query.OrderBy(x => x.WarehousingStartDate),
            ("warehousingstartdate", true) => query.OrderByDescending(x => x.WarehousingStartDate),
            ("warehousingenddate", false) => query.OrderBy(x => x.WarehousingEndDate),
            ("warehousingenddate", true) => query.OrderByDescending(x => x.WarehousingEndDate),
            ("warehousingtotalqty", false) => query.OrderBy(x => x.WarehousingTotalQty),
            ("warehousingtotalqty", true) => query.OrderByDescending(x => x.WarehousingTotalQty),
            ("warehousingtotalweight", false) => query.OrderBy(x => x.WarehousingTotalWeight),
            ("warehousingtotalweight", true) => query.OrderByDescending(x => x.WarehousingTotalWeight),
            ("wowarehousingstatus", false) => query.OrderBy(x => x.WoWarehousingStatus),
            ("wowarehousingstatus", true) => query.OrderByDescending(x => x.WoWarehousingStatus),
            ("orderwarehousingstatus", false) => query.OrderBy(x => x.OrderWarehousingStatus),
            ("orderwarehousingstatus", true) => query.OrderByDescending(x => x.OrderWarehousingStatus),
            ("effectiveinboundratio", false) => query.OrderBy(x => x.EffectiveInboundRatio),
            ("effectiveinboundratio", true) => query.OrderByDescending(x => x.EffectiveInboundRatio),
            ("criticalinboundratio", false) => query.OrderBy(x => x.CriticalInboundRatio),
            ("criticalinboundratio", true) => query.OrderByDescending(x => x.CriticalInboundRatio),
            ("criticalinboundstartdate", false) => query.OrderBy(x => x.CriticalInboundStartDate),
            ("criticalinboundstartdate", true) => query.OrderByDescending(x => x.CriticalInboundStartDate),
            ("criticalinboundenddate", false) => query.OrderBy(x => x.CriticalInboundEndDate),
            ("criticalinboundenddate", true) => query.OrderByDescending(x => x.CriticalInboundEndDate),
            ("criticalinboundqty", false) => query.OrderBy(x => x.CriticalInboundQty),
            ("criticalinboundqty", true) => query.OrderByDescending(x => x.CriticalInboundQty),
            ("criticalinboundweight", false) => query.OrderBy(x => x.CriticalInboundWeight),
            ("criticalinboundweight", true) => query.OrderByDescending(x => x.CriticalInboundWeight),
            ("criticalexempttransferratio", false) => query.OrderBy(x => x.CriticalExemptTransferRatio),
            ("criticalexempttransferratio", true) => query.OrderByDescending(x => x.CriticalExemptTransferRatio),
            ("criticalexempttransferstartdate", false) => query.OrderBy(x => x.CriticalExemptTransferStartDate),
            ("criticalexempttransferstartdate", true) => query.OrderByDescending(x => x.CriticalExemptTransferStartDate),
            ("criticalexempttransferenddate", false) => query.OrderBy(x => x.CriticalExemptTransferEndDate),
            ("criticalexempttransferenddate", true) => query.OrderByDescending(x => x.CriticalExemptTransferEndDate),
            ("criticalexempttransferqty", false) => query.OrderBy(x => x.CriticalExemptTransferQty),
            ("criticalexempttransferqty", true) => query.OrderByDescending(x => x.CriticalExemptTransferQty),
            ("criticalexempttransferweight", false) => query.OrderBy(x => x.CriticalExemptTransferWeight),
            ("criticalexempttransferweight", true) => query.OrderByDescending(x => x.CriticalExemptTransferWeight),
            ("orderinboundratio", false) => query.OrderBy(x => x.OrderInboundRatio),
            ("orderinboundratio", true) => query.OrderByDescending(x => x.OrderInboundRatio),
            ("orderinboundstartdate", false) => query.OrderBy(x => x.OrderInboundStartDate),
            ("orderinboundstartdate", true) => query.OrderByDescending(x => x.OrderInboundStartDate),
            ("orderinboundenddate", false) => query.OrderBy(x => x.OrderInboundEndDate),
            ("orderinboundenddate", true) => query.OrderByDescending(x => x.OrderInboundEndDate),
            ("orderinboundqty", false) => query.OrderBy(x => x.OrderInboundQty),
            ("orderinboundqty", true) => query.OrderByDescending(x => x.OrderInboundQty),
            ("orderinboundweight", false) => query.OrderBy(x => x.OrderInboundWeight),
            ("orderinboundweight", true) => query.OrderByDescending(x => x.OrderInboundWeight),
            ("orderexempttransferratio", false) => query.OrderBy(x => x.OrderExemptTransferRatio),
            ("orderexempttransferratio", true) => query.OrderByDescending(x => x.OrderExemptTransferRatio),
            ("orderexempttransferstartdate", false) => query.OrderBy(x => x.OrderExemptTransferStartDate),
            ("orderexempttransferstartdate", true) => query.OrderByDescending(x => x.OrderExemptTransferStartDate),
            ("orderexempttransferenddate", false) => query.OrderBy(x => x.OrderExemptTransferEndDate),
            ("orderexempttransferenddate", true) => query.OrderByDescending(x => x.OrderExemptTransferEndDate),
            ("orderexempttransferqty", false) => query.OrderBy(x => x.OrderExemptTransferQty),
            ("orderexempttransferqty", true) => query.OrderByDescending(x => x.OrderExemptTransferQty),
            ("orderexempttransferweight", false) => query.OrderBy(x => x.OrderExemptTransferWeight),
            ("orderexempttransferweight", true) => query.OrderByDescending(x => x.OrderExemptTransferWeight),

            // G16
            ("schedulestage", false) => query.OrderBy(x => x.ScheduleStage),
            ("schedulestage", true) => query.OrderByDescending(x => x.ScheduleStage),
            ("totalremainingworkdays", false) => query.OrderBy(x => x.TotalRemainingWorkDays),
            ("totalremainingworkdays", true) => query.OrderByDescending(x => x.TotalRemainingWorkDays),
            ("urgencylevel", false) => query.OrderBy(x => x.UrgencyLevel),
            ("urgencylevel", true) => query.OrderByDescending(x => x.UrgencyLevel),
            ("estimatedprocesscompletiondate", false) => query.OrderBy(x => x.EstimatedProcessCompletionDate),
            ("estimatedprocesscompletiondate", true) => query.OrderByDescending(x => x.EstimatedProcessCompletionDate),
            ("daysdifffromdelivery", false) => query.OrderBy(x => x.DaysDiffFromDelivery),
            ("daysdifffromdelivery", true) => query.OrderByDescending(x => x.DaysDiffFromDelivery),
            ("capacityworkdays", false) => query.OrderBy(x => x.CapacityWorkDays),
            ("capacityworkdays", true) => query.OrderByDescending(x => x.CapacityWorkDays),
            ("rawmateriallockremark", false) => query.OrderBy(x => x.RawMaterialLockRemark ?? ""),
            ("rawmateriallockremark", true) => query.OrderByDescending(x => x.RawMaterialLockRemark ?? ""),

            // G18 在产节点待量（15 个生产模式，JSON 列取值）
            ("roughtubeprocessing", false) => query.OrderBy(x => x.PendingSections!.RoughTubeProcessing),
            ("roughtubeprocessing", true) => query.OrderByDescending(x => x.PendingSections!.RoughTubeProcessing),
            ("inprocessrepair", false) => query.OrderBy(x => x.PendingSections!.InProcessRepair),
            ("inprocessrepair", true) => query.OrderByDescending(x => x.PendingSections!.InProcessRepair),
            ("coldroll110", false) => query.OrderBy(x => x.PendingSections!.ColdRoll110),
            ("coldroll110", true) => query.OrderByDescending(x => x.PendingSections!.ColdRoll110),
            ("coldroll90", false) => query.OrderBy(x => x.PendingSections!.ColdRoll90),
            ("coldroll90", true) => query.OrderByDescending(x => x.PendingSections!.ColdRoll90),
            ("coldroll60", false) => query.OrderBy(x => x.PendingSections!.ColdRoll60),
            ("coldroll60", true) => query.OrderByDescending(x => x.PendingSections!.ColdRoll60),
            ("coldroll50", false) => query.OrderBy(x => x.PendingSections!.ColdRoll50),
            ("coldroll50", true) => query.OrderByDescending(x => x.PendingSections!.ColdRoll50),
            ("coldroll30", false) => query.OrderBy(x => x.PendingSections!.ColdRoll30),
            ("coldroll30", true) => query.OrderByDescending(x => x.PendingSections!.ColdRoll30),
            ("coldroll20", false) => query.OrderBy(x => x.PendingSections!.ColdRoll20),
            ("coldroll20", true) => query.OrderByDescending(x => x.PendingSections!.ColdRoll20),
            ("ld50", false) => query.OrderBy(x => x.PendingSections!.LD50),
            ("ld50", true) => query.OrderByDescending(x => x.PendingSections!.LD50),
            ("threerollcoldroll", false) => query.OrderBy(x => x.PendingSections!.ThreeRollColdRoll),
            ("threerollcoldroll", true) => query.OrderByDescending(x => x.PendingSections!.ThreeRollColdRoll),
            ("ld15", false) => query.OrderBy(x => x.PendingSections!.LD15),
            ("ld15", true) => query.OrderByDescending(x => x.PendingSections!.LD15),
            ("colddraw", false) => query.OrderBy(x => x.PendingSections!.ColdDraw),
            ("colddraw", true) => query.OrderByDescending(x => x.PendingSections!.ColdDraw),
            ("pipebending", false) => query.OrderBy(x => x.PendingSections!.PipeBending),
            ("pipebending", true) => query.OrderByDescending(x => x.PendingSections!.PipeBending),
            ("pipecorrugating", false) => query.OrderBy(x => x.PendingSections!.PipeCorrugating),
            ("pipecorrugating", true) => query.OrderByDescending(x => x.PendingSections!.PipeCorrugating),
            ("pipefinning", false) => query.OrderBy(x => x.PendingSections!.PipeFinning),
            ("pipefinning", true) => query.OrderByDescending(x => x.PendingSections!.PipeFinning),
            ("additionalfinalinspection", false) => query.OrderBy(x => x.PendingSections!.AdditionalFinalInspection),
            ("additionalfinalinspection", true) => query.OrderByDescending(x => x.PendingSections!.AdditionalFinalInspection),
            ("productionattentionprocess", false) => query.OrderBy(x => x.ProductionAttentionProcess ?? ""),
            ("productionattentionprocess", true) => query.OrderByDescending(x => x.ProductionAttentionProcess ?? ""),
            ("currentprocess", false) => query.OrderBy(x => x.CurrentProcess ?? ""),
            ("currentprocess", true) => query.OrderByDescending(x => x.CurrentProcess ?? ""),
            ("nextprocess", false) => query.OrderBy(x => x.NextProcess ?? ""),
            ("nextprocess", true) => query.OrderByDescending(x => x.NextProcess ?? ""),

            // Group 2
            ("isurging", false) => query.OrderBy(x => x.IsUrging),
            ("isurging", true) => query.OrderByDescending(x => x.IsUrging),
            ("isbatchdelivery", false) => query.OrderBy(x => x.IsBatchDelivery),
            ("isbatchdelivery", true) => query.OrderByDescending(x => x.IsBatchDelivery),
            ("ispaused", false) => query.OrderBy(x => x.IsPaused),
            ("ispaused", true) => query.OrderByDescending(x => x.IsPaused),
            ("isforcecompleted", false) => query.OrderBy(x => x.IsForceCompleted),
            ("isforcecompleted", true) => query.OrderByDescending(x => x.IsForceCompleted),
            ("adjustmentremark", false) => query.OrderBy(x => x.AdjustmentRemark ?? ""),
            ("adjustmentremark", true) => query.OrderByDescending(x => x.AdjustmentRemark ?? ""),
            ("productionflowproperty", false) => query.OrderBy(x => x.ProductionFlowProperty ?? ""),
            ("productionflowproperty", true) => query.OrderByDescending(x => x.ProductionFlowProperty ?? ""),

            // G18 在产节点待量
            ("maxbatchremainingworkdays", false) => query.OrderBy(x => x.MaxBatchRemainingWorkDays),
            ("maxbatchremainingworkdays", true) => query.OrderByDescending(x => x.MaxBatchRemainingWorkDays),

            // G3 计算列（DTO 计算属性，实体无对应列 → SQL 可翻译表达式排序）
            ("totalplanweight", false) => query.OrderBy(G3TotalPlanWeightExpr),
            ("totalplanweight", true) => query.OrderByDescending(G3TotalPlanWeightExpr),
            ("totalavailableweight", false) => query.OrderBy(G3TotalAvailableWeightExpr),
            ("totalavailableweight", true) => query.OrderByDescending(G3TotalAvailableWeightExpr),
            ("totalmissingweight", false) => query.OrderBy(G3TotalMissingWeightExpr),
            ("totalmissingweight", true) => query.OrderByDescending(G3TotalMissingWeightExpr),
            ("unpurchasedweight", false) => query.OrderBy(G3UnpurchasedWeightExpr),
            ("unpurchasedweight", true) => query.OrderByDescending(G3UnpurchasedWeightExpr),
            ("actualinputweight", false) => query.OrderBy(x => x.InputWeight),
            ("actualinputweight", true) => query.OrderByDescending(x => x.InputWeight),
            // G4 用料计划及执行实况聚合列（2026-11-09 重构）
            ("plantotalweight", false) => query.OrderBy(G4PlanTotalWeightExpr),
            ("plantotalweight", true) => query.OrderByDescending(G4PlanTotalWeightExpr),
            ("planorderedweight", false) => query.OrderBy(G4PlanOrderedWeightExpr),
            ("planorderedweight", true) => query.OrderByDescending(G4PlanOrderedWeightExpr),
            ("actualorderweight", false) => query.OrderBy(G4ActualOrderWeightExpr),
            ("actualorderweight", true) => query.OrderByDescending(G4ActualOrderWeightExpr),
            ("actualmaterialplanrate", false) => query.OrderBy(x => x.ActualMaterialPlanRate ?? 0),
            ("actualmaterialplanrate", true) => query.OrderByDescending(x => x.ActualMaterialPlanRate ?? 0),
            ("arrivedtotalweight", false) => query.OrderBy(G4ArrivedTotalWeightExpr),
            ("arrivedtotalweight", true) => query.OrderByDescending(G4ArrivedTotalWeightExpr),
            ("orderedpendingweight", false) => query.OrderBy(G4OrderedPendingWeightExpr),
            ("orderedpendingweight", true) => query.OrderByDescending(G4OrderedPendingWeightExpr),
            ("arrivedpendingoutweight", false) => query.OrderBy(G4ArrivedPendingOutWeightExpr),
            ("arrivedpendingoutweight", true) => query.OrderByDescending(G4ArrivedPendingOutWeightExpr),
            ("nonpickouttotalweight", false) => query.OrderBy(G4NonPickOutTotalWeightExpr),
            ("nonpickouttotalweight", true) => query.OrderByDescending(G4NonPickOutTotalWeightExpr),
            ("outselfunopenedtotalweight", false) => query.OrderBy(G4OutSelfUnopenedTotalWeightExpr),
            ("outselfunopenedtotalweight", true) => query.OrderByDescending(G4OutSelfUnopenedTotalWeightExpr),
            ("outotherunopenedtotalweight", false) => query.OrderBy(G4OutOtherUnopenedTotalWeightExpr),
            ("outotherunopenedtotalweight", true) => query.OrderByDescending(G4OutOtherUnopenedTotalWeightExpr),
            ("outselfusedtotalweight", false) => query.OrderBy(G4OutSelfUsedTotalWeightExpr),
            ("outselfusedtotalweight", true) => query.OrderByDescending(G4OutSelfUsedTotalWeightExpr),
            ("outotherusedtotalweight", false) => query.OrderBy(G4OutOtherUsedTotalWeightExpr),
            ("outotherusedtotalweight", true) => query.OrderByDescending(G4OutOtherUsedTotalWeightExpr),
            ("otherinventoryunopenedweight", false) => query.OrderBy(G4OtherInventoryUnopenedWeightExpr),
            ("otherinventoryunopenedweight", true) => query.OrderByDescending(G4OtherInventoryUnopenedWeightExpr),
            ("otherinventoryusedweight", false) => query.OrderBy(G4OtherInventoryUsedWeightExpr),
            ("otherinventoryusedweight", true) => query.OrderByDescending(G4OtherInventoryUsedWeightExpr),
            ("othersplitinputweight", false) => query.OrderBy(G4OtherSplitInputWeightExpr),
            ("othersplitinputweight", true) => query.OrderByDescending(G4OtherSplitInputWeightExpr),
            ("pendinginputtotalweight", false) => query.OrderBy(G4PendingInputTotalWeightExpr),
            ("pendinginputtotalweight", true) => query.OrderByDescending(G4PendingInputTotalWeightExpr),
            ("totalbatchinputweight", false) => query.OrderBy(G4TotalBatchInputWeightExpr),
            ("totalbatchinputweight", true) => query.OrderByDescending(G4TotalBatchInputWeightExpr),
            ("unplannedinputrate", false) => query.OrderBy(G4UnplannedInputRateExpr),
            ("unplannedinputrate", true) => query.OrderByDescending(G4UnplannedInputRateExpr),
            ("divertedinputrate", false) => query.OrderBy(G4DivertedInputRateExpr),
            ("divertedinputrate", true) => query.OrderByDescending(G4DivertedInputRateExpr),
            ("estimatedinputratio", false) => query.OrderBy(G4EstimatedInputRatioExpr),
            ("estimatedinputratio", true) => query.OrderByDescending(G4EstimatedInputRatioExpr),
            ("estimatedinputstatus", false) => query.OrderBy(x => x.EstimatedInputStatus),
            ("estimatedinputstatus", true) => query.OrderByDescending(x => x.EstimatedInputStatus),
            ("planinputconsistency", false) => query.OrderBy(BuildPlanInputConsistencyExpr()),
            ("planinputconsistency", true) => query.OrderByDescending(BuildPlanInputConsistencyExpr()),

            // G5 圆棒穿孔
            ("piercingplanweight", false) => query.OrderBy(x => x.PiercingPlanWeight),
            ("piercingplanweight", true) => query.OrderByDescending(x => x.PiercingPlanWeight),
            ("piercingsuboutweight", false) => query.OrderBy(x => x.PiercingSubOutWeight),
            ("piercingsuboutweight", true) => query.OrderByDescending(x => x.PiercingSubOutWeight),
            ("piercingpendingoutsourceweight", false) => query.OrderBy(G5PiercingPendingOutsourceWeightExpr),
            ("piercingpendingoutsourceweight", true) => query.OrderByDescending(G5PiercingPendingOutsourceWeightExpr),
            ("piercingsubstatus", false) => query.OrderBy(x => x.PiercingSubStatus),
            ("piercingsubstatus", true) => query.OrderByDescending(x => x.PiercingSubStatus),
            ("piercingactualorderweight", false) => query.OrderBy(x => x.PiercingActualOrderWeight),
            ("piercingactualorderweight", true) => query.OrderByDescending(x => x.PiercingActualOrderWeight),
            ("piercingactualmaterialplanrate", false) => query.OrderBy(x => x.PiercingActualMaterialPlanRate ?? 0),
            ("piercingactualmaterialplanrate", true) => query.OrderByDescending(x => x.PiercingActualMaterialPlanRate ?? 0),
            ("piercingsubinweight", false) => query.OrderBy(x => x.PiercingSubInWeight),
            ("piercingsubinweight", true) => query.OrderByDescending(x => x.PiercingSubInWeight),
            ("piercingsubpendingweight", false) => query.OrderBy(x => x.PiercingSubPendingWeight),
            ("piercingsubpendingweight", true) => query.OrderByDescending(x => x.PiercingSubPendingWeight),
            ("piercingreturnstatus", false) => query.OrderBy(x => x.PiercingReturnStatus),
            ("piercingreturnstatus", true) => query.OrderByDescending(x => x.PiercingReturnStatus),
            ("piercingoutweight", false) => query.OrderBy(x => x.PiercingOutWeight),
            ("piercingoutweight", true) => query.OrderByDescending(x => x.PiercingOutWeight),
            ("piercingpendingoutweight", false) => query.OrderBy(x => x.PiercingPendingOutWeight),
            ("piercingpendingoutweight", true) => query.OrderByDescending(x => x.PiercingPendingOutWeight),
            ("piercingnonpickoutweight", false) => query.OrderBy(x => x.PiercingNonPickOutWeight),
            ("piercingnonpickoutweight", true) => query.OrderByDescending(x => x.PiercingNonPickOutWeight),
            ("piercingoutstatus", false) => query.OrderBy(x => x.PiercingOutStatus),
            ("piercingoutstatus", true) => query.OrderByDescending(x => x.PiercingOutStatus),
            ("piercingoutselfunopenedweight", false) => query.OrderBy(x => x.PiercingOutSelfUnopenedWeight),
            ("piercingoutselfunopenedweight", true) => query.OrderByDescending(x => x.PiercingOutSelfUnopenedWeight),
            ("piercingoutotherunopenedweight", false) => query.OrderBy(x => x.PiercingOutOtherUnopenedWeight),
            ("piercingoutotherunopenedweight", true) => query.OrderByDescending(x => x.PiercingOutOtherUnopenedWeight),
            ("piercingoutselfusedweight", false) => query.OrderBy(x => x.PiercingOutSelfUsedWeight),
            ("piercingoutselfusedweight", true) => query.OrderByDescending(x => x.PiercingOutSelfUsedWeight),
            ("piercingoutotherusedweight", false) => query.OrderBy(x => x.PiercingOutOtherUsedWeight),
            ("piercingoutotherusedweight", true) => query.OrderByDescending(x => x.PiercingOutOtherUsedWeight),

            // G6 荒管采购
            ("semiplanweight", false) => query.OrderBy(x => x.SemiPlanWeight),
            ("semiplanweight", true) => query.OrderByDescending(x => x.SemiPlanWeight),
            ("semiorderweight", false) => query.OrderBy(x => x.SemiOrderWeight),
            ("semiorderweight", true) => query.OrderByDescending(x => x.SemiOrderWeight),
            ("semipendingpurchaseweight", false) => query.OrderBy(G6SemiPendingPurchaseWeightExpr),
            ("semipendingpurchaseweight", true) => query.OrderByDescending(G6SemiPendingPurchaseWeightExpr),
            ("semiorderstatus", false) => query.OrderBy(x => x.SemiOrderStatus),
            ("semiorderstatus", true) => query.OrderByDescending(x => x.SemiOrderStatus),
            ("semiactualorderweight", false) => query.OrderBy(x => x.SemiActualOrderWeight),
            ("semiactualorderweight", true) => query.OrderByDescending(x => x.SemiActualOrderWeight),
            ("semiactualmaterialplanrate", false) => query.OrderBy(x => x.SemiActualMaterialPlanRate ?? 0),
            ("semiactualmaterialplanrate", true) => query.OrderByDescending(x => x.SemiActualMaterialPlanRate ?? 0),
            ("semiinweight", false) => query.OrderBy(x => x.SemiInWeight),
            ("semiinweight", true) => query.OrderByDescending(x => x.SemiInWeight),
            ("semipendingweight", false) => query.OrderBy(x => x.SemiPendingWeight),
            ("semipendingweight", true) => query.OrderByDescending(x => x.SemiPendingWeight),
            ("semiinstatus", false) => query.OrderBy(x => x.SemiInStatus),
            ("semiinstatus", true) => query.OrderByDescending(x => x.SemiInStatus),
            ("semioutweight", false) => query.OrderBy(x => x.SemiOutWeight),
            ("semioutweight", true) => query.OrderByDescending(x => x.SemiOutWeight),
            ("semipendingoutweight", false) => query.OrderBy(x => x.SemiPendingOutWeight),
            ("semipendingoutweight", true) => query.OrderByDescending(x => x.SemiPendingOutWeight),
            ("seminonpickoutweight", false) => query.OrderBy(x => x.SemiNonPickOutWeight),
            ("seminonpickoutweight", true) => query.OrderByDescending(x => x.SemiNonPickOutWeight),
            ("semioutstatus", false) => query.OrderBy(x => x.SemiOutStatus),
            ("semioutstatus", true) => query.OrderByDescending(x => x.SemiOutStatus),
            ("semioutselfunopenedweight", false) => query.OrderBy(x => x.SemiOutSelfUnopenedWeight),
            ("semioutselfunopenedweight", true) => query.OrderByDescending(x => x.SemiOutSelfUnopenedWeight),
            ("semioutotherunopenedweight", false) => query.OrderBy(x => x.SemiOutOtherUnopenedWeight),
            ("semioutotherunopenedweight", true) => query.OrderByDescending(x => x.SemiOutOtherUnopenedWeight),
            ("semioutselfusedweight", false) => query.OrderBy(x => x.SemiOutSelfUsedWeight),
            ("semioutselfusedweight", true) => query.OrderByDescending(x => x.SemiOutSelfUsedWeight),
            ("semioutotherusedweight", false) => query.OrderBy(x => x.SemiOutOtherUsedWeight),
            ("semioutotherusedweight", true) => query.OrderByDescending(x => x.SemiOutOtherUsedWeight),

            // G7 成品采购
            ("finishplanweight", false) => query.OrderBy(x => x.FinishPlanWeight),
            ("finishplanweight", true) => query.OrderByDescending(x => x.FinishPlanWeight),
            ("finishorderweight", false) => query.OrderBy(x => x.FinishOrderWeight),
            ("finishorderweight", true) => query.OrderByDescending(x => x.FinishOrderWeight),
            ("finishpendingpurchaseweight", false) => query.OrderBy(G7FinishPendingPurchaseWeightExpr),
            ("finishpendingpurchaseweight", true) => query.OrderByDescending(G7FinishPendingPurchaseWeightExpr),
            ("finishorderstatus", false) => query.OrderBy(x => x.FinishOrderStatus),
            ("finishorderstatus", true) => query.OrderByDescending(x => x.FinishOrderStatus),
            ("finishactualorderweight", false) => query.OrderBy(x => x.FinishActualOrderWeight),
            ("finishactualorderweight", true) => query.OrderByDescending(x => x.FinishActualOrderWeight),
            ("finishactualmaterialplanrate", false) => query.OrderBy(x => x.FinishActualMaterialPlanRate ?? 0),
            ("finishactualmaterialplanrate", true) => query.OrderByDescending(x => x.FinishActualMaterialPlanRate ?? 0),
            ("finishinweight", false) => query.OrderBy(x => x.FinishInWeight),
            ("finishinweight", true) => query.OrderByDescending(x => x.FinishInWeight),
            ("finishpendingweight", false) => query.OrderBy(x => x.FinishPendingWeight),
            ("finishpendingweight", true) => query.OrderByDescending(x => x.FinishPendingWeight),
            ("finishinstatus", false) => query.OrderBy(x => x.FinishInStatus),
            ("finishinstatus", true) => query.OrderByDescending(x => x.FinishInStatus),
            ("finishoutweight", false) => query.OrderBy(x => x.FinishOutWeight),
            ("finishoutweight", true) => query.OrderByDescending(x => x.FinishOutWeight),
            ("finishpendingoutweight", false) => query.OrderBy(x => x.FinishPendingOutWeight),
            ("finishpendingoutweight", true) => query.OrderByDescending(x => x.FinishPendingOutWeight),
            ("finishnonpickoutweight", false) => query.OrderBy(x => x.FinishNonPickOutWeight),
            ("finishnonpickoutweight", true) => query.OrderByDescending(x => x.FinishNonPickOutWeight),
            ("finishoutstatus", false) => query.OrderBy(x => x.FinishOutStatus),
            ("finishoutstatus", true) => query.OrderByDescending(x => x.FinishOutStatus),
            ("finishoutselfunopenedweight", false) => query.OrderBy(x => x.FinishOutSelfUnopenedWeight),
            ("finishoutselfunopenedweight", true) => query.OrderByDescending(x => x.FinishOutSelfUnopenedWeight),
            ("finishoutotherunopenedweight", false) => query.OrderBy(x => x.FinishOutOtherUnopenedWeight),
            ("finishoutotherunopenedweight", true) => query.OrderByDescending(x => x.FinishOutOtherUnopenedWeight),
            ("finishoutselfusedweight", false) => query.OrderBy(x => x.FinishOutSelfUsedWeight),
            ("finishoutselfusedweight", true) => query.OrderByDescending(x => x.FinishOutSelfUsedWeight),
            ("finishoutotherusedweight", false) => query.OrderBy(x => x.FinishOutOtherUsedWeight),
            ("finishoutotherusedweight", true) => query.OrderByDescending(x => x.FinishOutOtherUsedWeight),

            // G8 库料使用（入方视角）
            ("inventoryoutunopenedweight", false) => query.OrderBy(x => x.InventoryOutUnopenedWeight),
            ("inventoryoutunopenedweight", true) => query.OrderByDescending(x => x.InventoryOutUnopenedWeight),
            ("inventoryoutselfusedweight", false) => query.OrderBy(x => x.InventoryOutSelfUsedWeight),
            ("inventoryoutselfusedweight", true) => query.OrderByDescending(x => x.InventoryOutSelfUsedWeight),

            // G9 批号拆分投料
            ("splitinputweight", false) => query.OrderBy(x => x.SplitInputWeight),
            ("splitinputweight", true) => query.OrderByDescending(x => x.SplitInputWeight),

            // G10 委外制成品-生产侧
            ("subprodmaderatio", false) => query.OrderBy(x => x.SubProdMadeRatio ?? 0),
            ("subprodmaderatio", true) => query.OrderByDescending(x => x.SubProdMadeRatio ?? 0),
            ("subprodstartdate", false) => query.OrderBy(x => x.SubProdStartDate),
            ("subprodstartdate", true) => query.OrderByDescending(x => x.SubProdStartDate),
            ("subprodrequirerecoverydate", false) => query.OrderBy(x => x.SubProdRequireRecoveryDate),
            ("subprodrequirerecoverydate", true) => query.OrderByDescending(x => x.SubProdRequireRecoveryDate),
            ("subprodrawnqty", false) => query.OrderBy(x => x.SubProdRawQty ?? 0),
            ("subprodrawnqty", true) => query.OrderByDescending(x => x.SubProdRawQty ?? 0),
            ("subprodrawnweight", false) => query.OrderBy(x => x.SubProdRawWeight ?? 0),
            ("subprodrawnweight", true) => query.OrderByDescending(x => x.SubProdRawWeight ?? 0),
            ("subprodtargetqty", false) => query.OrderBy(x => x.SubProdTargetQty ?? 0),
            ("subprodtargetqty", true) => query.OrderByDescending(x => x.SubProdTargetQty ?? 0),
            ("subprodtargetweight", false) => query.OrderBy(x => x.SubProdTargetWeight ?? 0),
            ("subprodtargetweight", true) => query.OrderByDescending(x => x.SubProdTargetWeight ?? 0),
            ("subprodrecoverystatus", false) => query.OrderBy(x => x.SubProdRecoveryStatus),
            ("subprodrecoverystatus", true) => query.OrderByDescending(x => x.SubProdRecoveryStatus),
            ("subprodrecoverydeadline", false) => query.OrderBy(x => x.SubProdRecoveryDeadline),
            ("subprodrecoverydeadline", true) => query.OrderByDescending(x => x.SubProdRecoveryDeadline),
            ("subprodrecoveredqty", false) => query.OrderBy(x => x.SubProdRecoveredQty ?? 0),
            ("subprodrecoveredqty", true) => query.OrderByDescending(x => x.SubProdRecoveredQty ?? 0),
            ("subprodrecoveredweight", false) => query.OrderBy(x => x.SubProdRecoveredWeight ?? 0),
            ("subprodrecoveredweight", true) => query.OrderByDescending(x => x.SubProdRecoveredWeight ?? 0),

            // G11 委外制成品-检验侧
            ("subinspmaderatio", false) => query.OrderBy(x => x.SubInspMadeRatio ?? 0),
            ("subinspmaderatio", true) => query.OrderByDescending(x => x.SubInspMadeRatio ?? 0),
            ("subinspstartdate", false) => query.OrderBy(x => x.SubInspStartDate),
            ("subinspstartdate", true) => query.OrderByDescending(x => x.SubInspStartDate),
            ("subinsprequirerecoverydate", false) => query.OrderBy(x => x.SubInspRequireRecoveryDate),
            ("subinsprequirerecoverydate", true) => query.OrderByDescending(x => x.SubInspRequireRecoveryDate),
            ("subinsprawnqty", false) => query.OrderBy(x => x.SubInspRawQty ?? 0),
            ("subinsprawnqty", true) => query.OrderByDescending(x => x.SubInspRawQty ?? 0),
            ("subinsprawnweight", false) => query.OrderBy(x => x.SubInspRawWeight ?? 0),
            ("subinsprawnweight", true) => query.OrderByDescending(x => x.SubInspRawWeight ?? 0),
            ("subinsptargetqty", false) => query.OrderBy(x => x.SubInspTargetQty ?? 0),
            ("subinsptargetqty", true) => query.OrderByDescending(x => x.SubInspTargetQty ?? 0),
            ("subinsptargetweight", false) => query.OrderBy(x => x.SubInspTargetWeight ?? 0),
            ("subinsptargetweight", true) => query.OrderByDescending(x => x.SubInspTargetWeight ?? 0),
            ("subinsprecoverystatus", false) => query.OrderBy(x => x.SubInspRecoveryStatus),
            ("subinsprecoverystatus", true) => query.OrderByDescending(x => x.SubInspRecoveryStatus),
            ("subinsprecoverydeadline", false) => query.OrderBy(x => x.SubInspRecoveryDeadline),
            ("subinsprecoverydeadline", true) => query.OrderByDescending(x => x.SubInspRecoveryDeadline),
            ("subinsprecoveredqty", false) => query.OrderBy(x => x.SubInspRecoveredQty ?? 0),
            ("subinsprecoveredqty", true) => query.OrderByDescending(x => x.SubInspRecoveredQty ?? 0),
            ("subinsprecoveredweight", false) => query.OrderBy(x => x.SubInspRecoveredWeight ?? 0),
            ("subinsprecoveredweight", true) => query.OrderByDescending(x => x.SubInspRecoveredWeight ?? 0),

            // 批七十一 三字段（读模型无列，回查源 WorkOrder 关联子查询）
            ("standardgrade", false) => query.OrderBy(x => workOrders.Where(w => w.Id == x.WorkOrderId).Select(w => w.StandardGrade).FirstOrDefault()),
            ("standardgrade", true) => query.OrderByDescending(x => workOrders.Where(w => w.Id == x.WorkOrderId).Select(w => w.StandardGrade).FirstOrDefault()),
            ("deliverystateappendix", false) => query.OrderBy(x => workOrders.Where(w => w.Id == x.WorkOrderId).Select(w => w.DeliveryStateAppendix).FirstOrDefault()),
            ("deliverystateappendix", true) => query.OrderByDescending(x => workOrders.Where(w => w.Id == x.WorkOrderId).Select(w => w.DeliveryStateAppendix).FirstOrDefault()),
            ("wallthicknesstype", false) => query.OrderBy(x => workOrders.Where(w => w.Id == x.WorkOrderId).Select(w => (WallThicknessType?)w.WallThicknessType).FirstOrDefault()),
            ("wallthicknesstype", true) => query.OrderByDescending(x => workOrders.Where(w => w.Id == x.WorkOrderId).Select(w => (WallThicknessType?)w.WallThicknessType).FirstOrDefault()),

            _ => query.OrderByDescending(x => x.LastRefreshTime),
        };
    }

    /// <summary>从规格中解析外径（如 "25*2.5" → 25）</summary>
    private static decimal? ParseOuterDiameter(string? specification)
    {
        if (string.IsNullOrWhiteSpace(specification)) return null;
        var sep = new[] { '*', '×', 'x', 'X' };
        var parts = specification.Split(sep, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0 && decimal.TryParse(parts[0].Trim(), out var od))
            return od;
        return null;
    }

    // ========== 打印 ==========

    /// <summary>打印选中行（Mode A：前端已准备数据）</summary>
    public Task<byte[]> PrintFileAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        var pdfBytes = WorkOrderExecutionPrintHelper.GeneratePdf(title, items, columns);
        return Task.FromResult(pdfBytes);
    }
}
