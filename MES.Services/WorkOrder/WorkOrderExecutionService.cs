using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.DTOs.Auth;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Infrastructure;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.StandardRegister;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.DataExchange;
using MES.Core.Interfaces.Equipment;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.Order;
using MES.Core.Interfaces.StandardRegister;
using MES.Core.Interfaces.Quality;
using MES.Core.Interfaces.Warehouse;
using MES.Core.Interfaces.WorkOrder;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Order;
using MES.Data.Entities.WorkOrder;
using MES.Services.Extensions;
using MES.Services.Helpers;
using MES.Services.Printing;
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

    public WorkOrderExecutionService(AppDbContext context, ILogger<WorkOrderExecutionService> logger,
        IConfigParameterService configService,
        IProcessCycleDefaultService processCycleDefaultService,
        IDailyOutputEstimateService dailyOutputService,
        IMemoryCache cache,
        IServiceScopeFactory serviceScopeFactory,
        IInspectionBoardQueryService finalInspectionService)
    {
        _context = context;
        _finalInspectionService = finalInspectionService;
        _logger = logger;
        _configService = configService;
        _processCycleDefaultService = processCycleDefaultService;
        _dailyOutputService = dailyOutputService;
        _cache = cache;
        _serviceScopeFactory = serviceScopeFactory;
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

        // G3 计算列（计划/可投/缺失总重、到料实投一致性）为 DTO 计算属性，通用反射筛选覆盖不到，单独表达式筛选
        q = ApplyComputedFilters(q, query.Filters);

        q = ApplySorting(q, workOrders, query.SortBy, query.IsDescending);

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
                PiercingSubInWeight = e.PiercingSubInWeight,
                PiercingSubPendingWeight = e.PiercingSubPendingWeight,
                PiercingReturnStatus = e.PiercingReturnStatus,
                PiercingOutWeight = e.PiercingOutWeight,
                PiercingPendingOutWeight = e.PiercingPendingOutWeight,
                PiercingOutStatus = e.PiercingOutStatus,
                PiercingOutSelfUnopenedWeight = e.PiercingOutSelfUnopenedWeight,
                PiercingOutOtherUnopenedWeight = e.PiercingOutOtherUnopenedWeight,
                PiercingOutSelfUsedWeight = e.PiercingOutSelfUsedWeight,
                PiercingOutOtherUsedWeight = e.PiercingOutOtherUsedWeight,
                SemiPlanWeight = e.SemiPlanWeight,
                SemiOrderWeight = e.SemiOrderWeight,
                SemiOrderStatus = e.SemiOrderStatus,
                SemiInWeight = e.SemiInWeight,
                SemiPendingWeight = e.SemiPendingWeight,
                SemiInStatus = e.SemiInStatus,
                SemiOutWeight = e.SemiOutWeight,
                SemiPendingOutWeight = e.SemiPendingOutWeight,
                SemiOutStatus = e.SemiOutStatus,
                SemiOutSelfUnopenedWeight = e.SemiOutSelfUnopenedWeight,
                SemiOutOtherUnopenedWeight = e.SemiOutOtherUnopenedWeight,
                SemiOutSelfUsedWeight = e.SemiOutSelfUsedWeight,
                SemiOutOtherUsedWeight = e.SemiOutOtherUsedWeight,
                FinishPlanWeight = e.FinishPlanWeight,
                FinishOrderWeight = e.FinishOrderWeight,
                FinishOrderStatus = e.FinishOrderStatus,
                FinishInWeight = e.FinishInWeight,
                FinishPendingWeight = e.FinishPendingWeight,
                FinishInStatus = e.FinishInStatus,
                FinishOutWeight = e.FinishOutWeight,
                FinishPendingOutWeight = e.FinishPendingOutWeight,
                FinishOutStatus = e.FinishOutStatus,
                FinishOutSelfUnopenedWeight = e.FinishOutSelfUnopenedWeight,
                FinishOutOtherUnopenedWeight = e.FinishOutOtherUnopenedWeight,
                FinishOutSelfUsedWeight = e.FinishOutSelfUsedWeight,
                FinishOutOtherUsedWeight = e.FinishOutOtherUsedWeight,
                InventoryOutUnopenedWeight = e.InventoryOutUnopenedWeight,
                InventoryOutSelfUsedWeight = e.InventoryOutSelfUsedWeight,
                InventoryOutUnopenedQuantity = e.InventoryOutUnopenedQuantity,
                InventoryOutSelfUsedQuantity = e.InventoryOutSelfUsedQuantity,
                SplitInputWeight = e.SplitInputWeight,
                SplitInputQuantity = e.SplitInputQuantity,
                InputMultiple = e.InputMultiple,
                // Group 14
                ReworkTheoreticalProduceQty = e.ReworkTheoreticalProduceQty,
                ReworkTheoreticalProduceWeight = e.ReworkTheoreticalProduceWeight,
                PendingReworkOutputQty = e.PendingReworkOutputQty,
                PendingReworkOutputWeight = e.PendingReworkOutputWeight,
                ReworkStatus = e.ReworkStatus,
                ReworkInputConsistency = e.ReworkInputConsistency,
                ReworkTheoreticalOutputQty = e.ReworkTheoreticalOutputQty,
                ReworkTheoreticalOutputWeight = e.ReworkTheoreticalOutputWeight,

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
                TheoreticalOutputWeight = e.TheoreticalOutputWeight,
                InputOutputRatio = e.InputOutputRatio,
                InputStatus = e.InputStatus,

                // Group 13
                ValidBatchCount = e.ValidBatchCount,
                ValidInputQuantity = e.ValidInputQuantity,
                ValidInputWeight = e.ValidInputWeight,
                ValidOutputQty = e.ValidOutputQty,
                ValidOutputWeight = e.ValidOutputWeight,

                // Group 17
                PendingSectionRoughTube = e.PendingSectionRoughTube,
                PendingSectionWarehouseFix = e.PendingSectionWarehouseFix,
                PendingSection60Roll = e.PendingSection60Roll,
                PendingSection50Roll = e.PendingSection50Roll,
                PendingSection30Roll = e.PendingSection30Roll,
                PendingSection20Roll = e.PendingSection20Roll,
                PendingSectionThreeRoll = e.PendingSectionThreeRoll,
                PendingSectionDrawBench = e.PendingSectionDrawBench,
                DeformedProcessCompleted = e.DeformedProcessCompleted,
                ProductionAttentionProcess = e.ProductionAttentionProcess,
                MaxBatchRemainingWorkDays = e.MaxBatchRemainingWorkDays,

                // Group 2
                IsUrging = e.IsUrging,
                IsBatchDelivery = e.IsBatchDelivery,
                IsPaused = e.IsPaused,
                IsForceCompleted = e.IsForceCompleted,
                AdjustmentRemark = e.AdjustmentRemark,
                ProductionFlowProperty = e.ProductionFlowProperty,
            })
            .ToListAsync();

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
        var bufferDays = processCycleDefault.BufferDays;
        var inspectionFixedDays = processCycleDefault.InspectionFixedDays;
        var urgencyAPlus = urgencyConfig.GetValueOrDefault("APlus", 0m);
        var urgencyA = urgencyConfig.GetValueOrDefault("A", -5m);
        var urgencyB = urgencyConfig.GetValueOrDefault("B", -10m);
        var urgencyC = urgencyConfig.GetValueOrDefault("C", -17m);
        var groupDiscountRate = processingDiscountConfig.GetValueOrDefault("GroupDiscountRate", 0.025m);
        var supplySatisfiedRate = materialPlanStatusConfig.GetValueOrDefault("SupplySatisfiedRate", 100m);
        var fixedSatisfied = materialPlanStatusConfig.GetValueOrDefault("FixedSatisfied", 110m);
        var nonFixedSatisfied = materialPlanStatusConfig.GetValueOrDefault("NonFixedSatisfied", 120m);
        var fixedPartial = materialPlanStatusConfig.GetValueOrDefault("FixedPartial", 102m);
        var nonFixedPartial = materialPlanStatusConfig.GetValueOrDefault("NonFixedPartial", 105m);
        var finishedPurchasePartial = materialPlanStatusConfig.GetValueOrDefault("FinishedPurchasePartial", 100m);
        var smallBatchMaxQty = materialPlanStatusConfig.GetValueOrDefault("SmallBatchMaxQty", 20m);
        var smallBatchSatisfiedRate = materialPlanStatusConfig.GetValueOrDefault("SmallBatchSatisfiedRate", 100m);
        var qualifiedRate = materialPlanStatusConfig.GetValueOrDefault("QualifiedRate", 98m) / 100m;
        var defaultProcessCycle = processCycleDefault.DefaultProcessCycle;

        var planToleranceConfig = await _configService.GetConfigMapAsync("MaterialPlanTolerance");
        var externalLower = planToleranceConfig.GetValueOrDefault("ExternalLower", 0.97m);
        var externalUpper = planToleranceConfig.GetValueOrDefault("ExternalUpper", 1.03m);
        var warehouseLower = planToleranceConfig.GetValueOrDefault("WarehouseLower", 0.95m);
        var warehouseUpper = planToleranceConfig.GetValueOrDefault("WarehouseUpper", 1.50m);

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
        var batches = await _context.ProductionBatches
            .AsNoTracking()
            .Include(b => b.ProcessGroups)
            .Where(b => workOrderNos.Contains(b.WorkOrderNo))
            .ToListAsync();

        // 按 WorkOrderNo 分组（OrdinalIgnoreCase 防止 SQL 大小写不敏感与内存查找不一致）
        var batchesByWo = batches
            .GroupBy(b => b.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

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
        var invUsage = await LoadInventoryUsageDataAsync(workOrderNos);
        var splitInputByWoNo = await LoadSplitInputDataAsync(workOrderNos);

        // 批量加载成品检验数据（用于 Group 20 成检不合格，仅 "订单成品" 物料）
        // 通过 ProductionBatch 关联获取工单信息（避免实体冗余字段）
        var finalInspections = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Include(fi => fi.ProductionBatch)
            .Where(InspectionRecordFilters.Final)
            .Where(fi => (fi.ProductionBatch.ManufacturingItem == InventoryMaterialTypes.OrderFinished || fi.ProductionBatch.ManufacturingItem == InventoryMaterialTypes.CriticalFinished)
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
            .Where(pi => (pi.ProductionBatch.ManufacturingItem == InventoryMaterialTypes.OrderFinished || pi.ProductionBatch.ManufacturingItem == InventoryMaterialTypes.CriticalFinished)
                      && pi.ProductionBatch.WorkOrderNo != null
                      && workOrderNos.Contains(pi.ProductionBatch.WorkOrderNo))
            .ToListAsync();
        var piByWoNo = processInspections
            .GroupBy(pi => pi.ProductionBatch.WorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 批量加载成品入库数据（InventoryBatch，用于 Group 15 成品入库）
        // MaterialType 存储枚举名 "OrderFinished"
        var inventoryBatches = await _context.InventoryBatches
            .AsNoTracking()
            .Where(ib => ib.MaterialType == InventoryMaterialTypes.OrderFinished
                      && ib.WorkOrderNo != null
                      && workOrderNos.Contains(ib.WorkOrderNo))
            .ToListAsync();
        var ibByWoNo = inventoryBatches
            .GroupBy(ib => ib.WorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var now = DateTime.Now;
        var summaries = new List<WorkOrderExecutionSummary>();

        foreach (var wo in workOrders)
        {
            var woBatches = batchesByWo.TryGetValue(wo.WorkOrderNo, out var b) ? b : new List<ProductionBatch>();

            fiByWoNo.TryGetValue(wo.WorkOrderNo, out var woFiList);

            // G15 次品总量：过程检/成检次品聚合（仅订单成品批次）
            piByWoNo.TryGetValue(wo.WorkOrderNo, out var woPiList);
            var reworkSourceEntries = BuildReworkSourceEntries(woPiList, woFiList);

            var summary = ComputeSummary(wo, customerShortNameByWo.TryGetValue(wo.Id, out var csn) ? csn : "", customerSalesmanByWo.TryGetValue(wo.Id, out var sm) ? sm : "", woBatches, completeRatio, completeDeviation, completeOverRatio, groupDiscountRate, supplySatisfiedRate, fixedSatisfied, nonFixedSatisfied, qualifiedRate, woPiList, woFiList, reworkSourceEntries);

            // G3: 从用料计划总览读预计算值（避免重算 4 张原始计划表）
            if (execSummaryByWoId.TryGetValue(wo.Id, out var listSummary))
            {
                summary.MaterialPlanStatus = listSummary.MaterialPlanStatus;
                summary.MaterialPlanRate = listSummary.MaterialPlanRate;
                summary.ProcessCycle = listSummary.MaxStandardCycle;
                summary.MaterialPlanProportion = listSummary.MaterialPlanProportion;
                summary.TheoreticalCutoffDate = listSummary.TheoreticalCutoffDate;
            }

            // G4 估算口径：满足率按生产侧/外购侧拆分（与 ComputeWorkOrderRate 同一实现），供估算总比与被挪用折算使用
            summary.ProductionPlanRate = PlanRateCalculator.ComputeProductionPlanRate(
                wo,
                semiByWoId.TryGetValue(wo.Id, out var semiForRate) ? semiForRate : new List<PurchaseSemiPlan>(),
                piercingByWoId.TryGetValue(wo.Id, out var pierceForRate) ? pierceForRate : new List<RoundBarPiercingPlan>());
            summary.PurchasePlanRate = PlanRateCalculator.ComputePurchasePlanRate(
                wo, finishByWoId.TryGetValue(wo.Id, out var finishForRate) ? finishForRate : new List<PurchaseFinishedPlan>());

            // ========== G4~G8: 5 种用料计划执行状况 ==========

            var allPoList = allPoByWoNo.TryGetValue(wo.WorkOrderNo, out var apo) ? apo : new List<PurchaseOrder>();
            var allRiList = riByWoNo.TryGetValue(wo.WorkOrderNo, out var ari) ? ari : new List<SubcontractReturnItem>();

            // G4: 圆棒穿孔（对外 ±3%）
            if (piercingByWoId.TryGetValue(wo.Id, out var piercingList))
            {
                summary.PiercingPlanWeight = piercingList.Sum(p => p.RequiredWeight);

                // 强制完成的委外子项：委外量按实回收计（2026-11-10，与 G5/G6 采购量按实收计同口径），
                // 否则「委外量 − 回收量」会残留永不到货的缺口
                var piercingOrderWeight = allRiList.Where(ri => ri.MaterialCategory == InventoryMaterialTypes.RoughTube)
                    .Sum(ri => ri.IsForceCompleted ? ri.ReturnedWeight : (ri.RequiredWeight ?? 0m));
                var piercingReturnWeight = allRiList.Where(ri => ri.MaterialCategory == InventoryMaterialTypes.RoughTube).Sum(ri => ri.ReturnedWeight);

                summary.PiercingSubOutWeight = piercingOrderWeight;
                summary.PiercingSubStatus = ComputePlanStatus(piercingOrderWeight, summary.PiercingPlanWeight, externalLower, externalUpper);

                summary.PiercingSubInWeight = piercingReturnWeight;
                // 待回收：只对「未回收/部分回收」且未强制完成的子项逐项计缺口（与物料管理「圆钢在穿孔」IsUnfinished 同口径）；
                // 已完成/超量回收/强制完成的子项不再挂账（2026-11-09）
                summary.PiercingSubPendingWeight = allRiList
                    .Where(ri => ri.MaterialCategory == InventoryMaterialTypes.RoughTube && IsPendingSubcontractItem(ri))
                    .Sum(ri => Math.Max(0m, (ri.RequiredWeight ?? 0m) - ri.ReturnedWeight));
                summary.PiercingReturnStatus = piercingOrderWeight > 0
                    ? ComputePlanStatus(piercingReturnWeight, piercingOrderWeight, externalLower, externalUpper, treatZeroActualAsPartial: true)
                    : 0;

                // 出库量/出库三档：委外回收入库批（圆棒+委外）按入库批工单号归属
                var piercingOutWeight = g4g8Aux.GetOutWeight(wo.WorkOrderNo, 4);
                summary.PiercingOutWeight = piercingOutWeight;
                summary.PiercingPendingOutWeight = Math.Max(0m, piercingReturnWeight - piercingOutWeight);
                summary.PiercingOutStatus = piercingReturnWeight > 0
                    ? ComputePlanStatus(piercingOutWeight, piercingReturnWeight, warehouseLower, warehouseUpper, treatZeroActualAsPartial: true)
                    : 0;
                summary.PiercingOutSelfUnopenedWeight = g4g8Aux.GetSelfUnopened(wo.WorkOrderNo, 4);
                summary.PiercingOutOtherUnopenedWeight = g4g8Aux.GetOtherUnopened(wo.WorkOrderNo, 4);
                summary.PiercingOutSelfUsedWeight = g4g8Aux.GetSelfUsed(wo.WorkOrderNo, 4);
                summary.PiercingOutOtherUsedWeight = g4g8Aux.GetOtherUsed(wo.WorkOrderNo, 4);
            }

            // G5: 荒管采购（对外 ±3%）
            if (semiByWoId.TryGetValue(wo.Id, out var semiList))
            {
                summary.SemiPlanWeight = semiList.Sum(p => p.RequiredWeight);

                // 强制完成的采购单：采购量按实收计（视为「这单就这样」），否则「采购量 − 到货量」会残留永不到货的缺口
                var semiOrderWeight = allPoList.Where(po => po.MaterialCategory is InventoryMaterialTypes.RoughTube or InventoryMaterialTypes.SemiFinished)
                    .Sum(po => po.IsForceCompleted ? po.ReceivedWeight : po.Weight);
                var semiInWeight = allPoList.Where(po => po.MaterialCategory is InventoryMaterialTypes.RoughTube or InventoryMaterialTypes.SemiFinished).Sum(po => po.ReceivedWeight);

                summary.SemiOrderWeight = semiOrderWeight;
                summary.SemiOrderStatus = ComputePlanStatus(semiOrderWeight, summary.SemiPlanWeight, externalLower, externalUpper);

                summary.SemiInWeight = semiInWeight;
                // 待货：只对「未到料/部分到货」且未强制完成的采购单逐单计缺口（与物料管理上下文在购口径同口径）；
                // 已完成/超量到货/强制完成的单不再挂账（2026-11-09）
                summary.SemiPendingWeight = allPoList
                    .Where(po => (po.MaterialCategory is InventoryMaterialTypes.RoughTube or InventoryMaterialTypes.SemiFinished)
                              && IsPendingPurchaseOrder(po))
                    .Sum(po => Math.Max(0m, po.Weight - po.ReceivedWeight));
                summary.SemiInStatus = semiOrderWeight > 0
                    ? ComputePlanStatus(semiInWeight, semiOrderWeight, externalLower, externalUpper, treatZeroActualAsPartial: true)
                    : 0;

                // 出库量/出库三档：荒管采购入库批（圆棒/荒管+采购）按入库批工单号归属
                var semiOutWeight = g4g8Aux.GetOutWeight(wo.WorkOrderNo, 5);
                summary.SemiOutWeight = semiOutWeight;
                summary.SemiPendingOutWeight = Math.Max(0m, semiInWeight - semiOutWeight);
                summary.SemiOutStatus = semiInWeight > 0
                    ? ComputePlanStatus(semiOutWeight, semiInWeight, warehouseLower, warehouseUpper, treatZeroActualAsPartial: true)
                    : 0;
                summary.SemiOutSelfUnopenedWeight = g4g8Aux.GetSelfUnopened(wo.WorkOrderNo, 5);
                summary.SemiOutOtherUnopenedWeight = g4g8Aux.GetOtherUnopened(wo.WorkOrderNo, 5);
                summary.SemiOutSelfUsedWeight = g4g8Aux.GetSelfUsed(wo.WorkOrderNo, 5);
                summary.SemiOutOtherUsedWeight = g4g8Aux.GetOtherUsed(wo.WorkOrderNo, 5);
            }

            // G6: 成品采购（对外 ±3%）
            if (finishByWoId.TryGetValue(wo.Id, out var finishList))
            {
                summary.FinishPlanWeight = finishList.Sum(p => p.RequiredWeight);

                // 强制完成的采购单：采购量按实收计（同 G5 口径）
                var finishOrderWeight = allPoList.Where(po => po.MaterialCategory is InventoryMaterialTypes.CriticalFinished or InventoryMaterialTypes.OrderFinished)
                    .Sum(po => po.IsForceCompleted ? po.ReceivedWeight : po.Weight);
                var finishInWeight = allPoList.Where(po => po.MaterialCategory is InventoryMaterialTypes.CriticalFinished or InventoryMaterialTypes.OrderFinished).Sum(po => po.ReceivedWeight);

                summary.FinishOrderWeight = finishOrderWeight;
                summary.FinishOrderStatus = ComputePlanStatus(finishOrderWeight, summary.FinishPlanWeight, externalLower, externalUpper);

                summary.FinishInWeight = finishInWeight;
                // 待货：只对「未到料/部分到货」且未强制完成的采购单逐单计缺口（与物料管理上下文在购口径同口径）；
                // 已完成/超量到货/强制完成的单不再挂账（2026-11-09）
                summary.FinishPendingWeight = allPoList
                    .Where(po => (po.MaterialCategory is InventoryMaterialTypes.CriticalFinished or InventoryMaterialTypes.OrderFinished)
                              && IsPendingPurchaseOrder(po))
                    .Sum(po => Math.Max(0m, po.Weight - po.ReceivedWeight));
                summary.FinishInStatus = finishOrderWeight > 0
                    ? ComputePlanStatus(finishInWeight, finishOrderWeight, externalLower, externalUpper, treatZeroActualAsPartial: true)
                    : 0;

                // 出库量/出库三档：成品采购入库批（成品+采购）按入库批工单号归属
                var finishOutWeight = g4g8Aux.GetOutWeight(wo.WorkOrderNo, 6);
                summary.FinishOutWeight = finishOutWeight;
                summary.FinishPendingOutWeight = Math.Max(0m, finishInWeight - finishOutWeight);
                summary.FinishOutStatus = finishInWeight > 0
                    ? ComputePlanStatus(finishOutWeight, finishInWeight, warehouseLower, warehouseUpper, treatZeroActualAsPartial: true)
                    : 0;
                summary.FinishOutSelfUnopenedWeight = g4g8Aux.GetSelfUnopened(wo.WorkOrderNo, 6);
                summary.FinishOutOtherUnopenedWeight = g4g8Aux.GetOtherUnopened(wo.WorkOrderNo, 6);
                summary.FinishOutSelfUsedWeight = g4g8Aux.GetSelfUsed(wo.WorkOrderNo, 6);
                summary.FinishOutOtherUsedWeight = g4g8Aux.GetOtherUsed(wo.WorkOrderNo, 6);
            }

            // G7: 库料使用（入方视角：本工单从仓库领用的料，仅统计来源入库批不属于本工单的部分）
            summary.InventoryOutUnopenedWeight = invUsage.GetUnopened(wo.WorkOrderNo);
            summary.InventoryOutUnopenedQuantity = invUsage.GetUnopenedQuantity(wo.WorkOrderNo);
            summary.InventoryOutSelfUsedWeight = invUsage.GetSelfUsed(wo.WorkOrderNo);
            summary.InventoryOutSelfUsedQuantity = invUsage.GetSelfUsedQuantity(wo.WorkOrderNo);

            // G8: 批号拆分投料（源批次恒为「非工单」，只按使用方工单号归集）
            var splitAgg = splitInputByWoNo.TryGetValue(wo.WorkOrderNo, out var splitVal)
                ? splitVal : (Weight: 0m, Quantity: 0);
            summary.SplitInputWeight = splitAgg.Weight;
            summary.SplitInputQuantity = splitAgg.Quantity;

            // G4 估算列辅助：本工单投料倍率（穿孔/荒管/成品计划任一取 >0，否则记 1）
            summary.InputMultiple = ResolveInputMultiple(wo.Id, piercingByWoId, semiByWoId, finishByWoId);

            // ========== 截止到料日：G4~G6 仓库到料（SourceOrderNo 关联进库批次最大入库日期）∪ 本工单生产领用出库日期 的最大值 ==========
            var arrivalDate = arrivalDateByWoNo.TryGetValue(wo.WorkOrderNo, out var arrD) ? (DateTime?)arrD : null;
            var outboundDate = invUsage.GetMaxOutboundDate(wo.WorkOrderNo);
            summary.CutoffArrivalDate = new DateTime?[] { arrivalDate, outboundDate }.Max();

            // ========== Group 18: 成品入库（从 InventoryBatch 聚合） ==========
            ibByWoNo.TryGetValue(wo.WorkOrderNo, out var woIbList);
            if (woIbList?.Count > 0)
            {
                summary.WarehousingStartDate = woIbList.Min(ib => ib.InboundDate);
                summary.WarehousingEndDate = woIbList.Max(ib => ib.InboundDate);
                summary.WarehousingTotalQty = woIbList.Sum(ib => ib.InitialQuantity);
                summary.WarehousingTotalWeight = woIbList.Sum(ib => ib.InitialWeight);

                // 工单入库状态（4 档：0=无入库 1=入库部分 2=入库完结 3=入库超额）
                // 定尺按支数：超额=入库支数>需求支数（与工单级口径一致）；重量口径：超额=入库重>需求重×105%
                var isFixed = summary.LengthStatus.IsFixedFamily();
                bool isOver;
                bool isComplete;
                if (isFixed)
                {
                    isOver = summary.WarehousingTotalQty > wo.TotalQuantity;
                    isComplete = summary.WarehousingTotalQty == wo.TotalQuantity;
                }
                else
                {
                    isOver = summary.WarehousingTotalWeight > wo.TotalWeight * completeOverRatio;
                    isComplete = summary.WarehousingTotalWeight >= wo.TotalWeight * completeRatio
                              && summary.WarehousingTotalWeight >= wo.TotalWeight - completeDeviation;
                }

                summary.WoWarehousingStatus = (summary.WarehousingTotalQty == 0 && summary.WarehousingTotalWeight == 0)
                    ? 0  // 无入库
                    : isOver
                        ? 3  // 入库超额
                        : isComplete
                            ? 2  // 入库完结
                            : 1; // 入库部分
            }
            else
            {
                summary.WarehousingTotalQty = 0;
                summary.WarehousingTotalWeight = 0;
                summary.WoWarehousingStatus = 0; // 无入库
            }

            summary.LastRefreshTime = now;
            summaries.Add(summary);
        }

        // ProcessCycle 兜底：本工单无计划时默认 25 天（原主号级聚合已取消，改按工单号独立计算）
        foreach (var summary in summaries)
        {
            if (summary.ProcessCycle == 0)
                summary.ProcessCycle = defaultProcessCycle;
        }

        // 计算工单级投料量
        ComputeWorkOrderInputAggregation(
            summaries, workOrders, supplySatisfiedRate, fixedSatisfied, nonFixedSatisfied, externalLower,
            fixedPartial, nonFixedPartial, finishedPurchasePartial, smallBatchMaxQty, smallBatchSatisfiedRate);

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
        // 档3/4 工单级判定：本工单有活动批次（未产/在产/暂停）→ 3 生产执行；仅成检/已完成批次 → 4 成品检验
        var producingByWo = batchesByWo.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.Any(b =>
                b.Status == BatchStatus.None || b.Status == BatchStatus.InProgress || b.Status == BatchStatus.Suspended),
            StringComparer.OrdinalIgnoreCase);
        foreach (var summary in summaries)
        {
            var hasProducingBatch = producingByWo.GetValueOrDefault(summary.WorkOrderNo);
            summary.ScheduleStage = summary.IsPaused ? 0
                : summary.IsForceCompleted ? 1
                : summary.WoWarehousingStatus >= 2 ? 1
                : summary.FlowStatus is 0 or 1 ? 2
                : hasProducingBatch ? 3
                : 4;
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

        // 计算已完成批次（Status=Completed）的有效成品重量，用于产能工量扣减
        // 公式：Σ(现有效原料重量 × (1 - 有效生产模式数 × 2.5%))，按工单号归集
        var completedBatchOutputByWoNo = batchesByWo.Values
            .SelectMany(b => b)
            .Where(b => b.Status == BatchStatus.Completed
                     && !IsExternalOrStockBatch(b)
                     && (b.ManufacturingItem == InventoryMaterialTypes.OrderFinished || b.ManufacturingItem == InventoryMaterialTypes.CriticalFinished))
            .GroupBy(b => b.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    decimal total = 0;
                    foreach (var batch in g)
                    {
                        var inputWeight = batch.CurrentValidWeight ?? 0m;
                        var effectiveGroups = batch.ProcessGroups?
                            .Count(pg => HasAnySection(pg)) ?? 0;
                        var discount = 1.0m - effectiveGroups * groupDiscountRate;
                        if (discount < 0) discount = 0;
                        total += Math.Round(inputWeight * discount, 3);
                    }
                    return Math.Round(total, 3);
                },
                StringComparer.OrdinalIgnoreCase);

        foreach (var summary in summaries)
        {
            if (summary.ScheduleStage == 1)
            {
                summary.TotalRemainingWorkDays = null;
                summary.CapacityWorkDays = null;
                summary.UrgencyLevel = null;
                continue;
            }

            // 工艺剩余总工量（本工单值）
            summary.TotalRemainingWorkDays = summary.ScheduleStage switch
            {
                0 => summary.FlowMaxRemainingWorkDays,   // 暂停：剩余工量停滞展示（恢复后继续）
                2 => summary.ProcessCycle + (int)bufferDays,  // 原料锁定
                3 => summary.FlowMaxRemainingWorkDays,   // 生产执行
                4 => (int)inspectionFixedDays,                // 成品检验
                _ => null
            };

            // 产能工量 = 剩余成品重量(kg) / 1000 / 日产估算(吨/天)
            // 剩余成品重量 = 工单计划成品总量 - 成品采购重量 - 已完成批次的有效成品重量
            // （2026-11-10 起用料计划不再含「库存使用 / 库料改制」，故不再扣减库存出库重量）
            if (summary.TotalRemainingWorkDays.HasValue && summary.TotalWeight > 0)
            {
                var completedOutput = completedBatchOutputByWoNo.TryGetValue(summary.WorkOrderNo, out var co) ? co : 0m;
                var remainingWeight = summary.TotalWeight - summary.FinishPlanWeight - completedOutput;
                if (remainingWeight <= 0)
                {
                    summary.CapacityWorkDays = 0;
                }
                else
                {
                    var od = ParseOuterDiameter(summary.Specification);
                    if (od.HasValue)
                    {
                        var match = dailyEstimates
                            .Where(e => e.MinOuterDiameter <= od.Value)
                            .OrderByDescending(e => e.MinOuterDiameter)
                            .FirstOrDefault();
                        if (match != null && match.DailyOutputTons > 0)
                        {
                            var totalTons = remainingWeight / 1000m;
                            summary.CapacityWorkDays = (int)Math.Ceiling(totalTons / match.DailyOutputTons);
                        }
                    }
                }
            }

            // 总工量 = 工艺剩余总工量 + 产能工量
            var totalDays = (summary.TotalRemainingWorkDays ?? 0) + (summary.CapacityWorkDays ?? 0);

            // 计划性
            var todayDays = DateOnly.FromDateTime(DateTime.Today).DayNumber;
            var deliveryDays = DateOnly.FromDateTime(summary.DeliveryDate).DayNumber;
            var diff = totalDays + todayDays - deliveryDays;

            summary.UrgencyLevel = diff > urgencyAPlus ? UrgencyLevelKeys.APlusUrgent
                : diff > urgencyA ? UrgencyLevelKeys.AUrgent
                : diff > urgencyB ? UrgencyLevelKeys.BOrder
                : diff > urgencyC ? UrgencyLevelKeys.CSlow
                : UrgencyLevelKeys.DSlow;

            // 暂停工单 → UrgencyLevel 覆盖为"E停"
            if (pausedIds.Contains(summary.WorkOrderId))
                summary.UrgencyLevel = UrgencyLevelKeys.EPaused;

            // 预计完成日 & 交期相差天数
            summary.EstimatedProcessCompletionDate = DateTime.Today.AddDays(totalDays);
            summary.DaysDiffFromDelivery = (summary.EstimatedProcessCompletionDate.Value.Date - summary.DeliveryDate.Date).Days;
        }

        // ========== G16: 原锁备注（仅 ScheduleStage=2 原料锁定时计算，工单级判定） ==========
        // 说明：原料锁定阶段（档2）的判定前提即 FlowStatus!=2，故 A/B 不再重复判断"有效流转≠满足"，
        //       仅按「投料状态 + 附返整状态 / 计划状态」区分四类锁定原因。
        foreach (var summary in summaries)
        {
            if (summary.ScheduleStage != 2)
            {
                summary.RawMaterialLockRemark = null;
                continue;
            }

            // 投料满足 → 按附返整状态分 ExecuteRework 生产返整补足 / QualityReplenish 质量补料
            if (summary.InputStatus >= 2)
            {
                // 生产返整补足（ExecuteRework）：附返整满足（缺口可由返整量补齐，处于返整执行）
                // 质量补料（QualityReplenish）：附返整不满足（连返整量算上仍不足，真缺料需补料）
                summary.RawMaterialLockRemark = summary.ReworkStatus >= 2 ? RawMaterialLockRemarkKeys.ExecuteRework : RawMaterialLockRemarkKeys.QualityReplenish;
                continue;
            }

            // 投料不满足 → 按计划状态分 ExecutePlan 执行用料计划 / ImprovePlan 完善用料计划
            var planStatus = (MaterialPlanStatus)summary.MaterialPlanStatus;
            summary.RawMaterialLockRemark = planStatus is MaterialPlanStatus.Satisfied or MaterialPlanStatus.Excess
                ? RawMaterialLockRemarkKeys.ExecutePlan
                : RawMaterialLockRemarkKeys.ImprovePlan;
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
        var bufferDays = processCycleDefault.BufferDays;
        var inspectionFixedDays = processCycleDefault.InspectionFixedDays;
        var urgencyAPlus = urgencyConfig.GetValueOrDefault("APlus", 0m);
        var urgencyA = urgencyConfig.GetValueOrDefault("A", -5m);
        var urgencyB = urgencyConfig.GetValueOrDefault("B", -10m);
        var urgencyC = urgencyConfig.GetValueOrDefault("C", -17m);
        var groupDiscountRate = processingDiscountConfig.GetValueOrDefault("GroupDiscountRate", 0.025m);
        var supplySatisfiedRate = materialPlanStatusConfig.GetValueOrDefault("SupplySatisfiedRate", 100m);
        var fixedSatisfied = materialPlanStatusConfig.GetValueOrDefault("FixedSatisfied", 110m);
        var nonFixedSatisfied = materialPlanStatusConfig.GetValueOrDefault("NonFixedSatisfied", 120m);
        var fixedPartial = materialPlanStatusConfig.GetValueOrDefault("FixedPartial", 102m);
        var nonFixedPartial = materialPlanStatusConfig.GetValueOrDefault("NonFixedPartial", 105m);
        var finishedPurchasePartial = materialPlanStatusConfig.GetValueOrDefault("FinishedPurchasePartial", 100m);
        var smallBatchMaxQty = materialPlanStatusConfig.GetValueOrDefault("SmallBatchMaxQty", 20m);
        var smallBatchSatisfiedRate = materialPlanStatusConfig.GetValueOrDefault("SmallBatchSatisfiedRate", 100m);
        var qualifiedRate = materialPlanStatusConfig.GetValueOrDefault("QualifiedRate", 98m) / 100m;
        var defaultProcessCycle = processCycleDefault.DefaultProcessCycle;

        // 用料计划容差配置（用于 G4~G8 状态计算）
        var planToleranceConfig = await _configService.GetConfigMapAsync("MaterialPlanTolerance");
        var externalLower = planToleranceConfig.GetValueOrDefault("ExternalLower", 0.97m);
        var externalUpper = planToleranceConfig.GetValueOrDefault("ExternalUpper", 1.03m);
        var warehouseLower = planToleranceConfig.GetValueOrDefault("WarehouseLower", 0.95m);
        var warehouseUpper = planToleranceConfig.GetValueOrDefault("WarehouseUpper", 1.50m);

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
        var batches = await _context.ProductionBatches
            .AsNoTracking()
            .Include(b => b.ProcessGroups)
            .Where(b => allWoNos.Contains(b.WorkOrderNo))
            .ToListAsync();
        var batchesByWo = batches
            .GroupBy(b => b.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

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
            .Where(fi => (fi.ProductionBatch.ManufacturingItem == InventoryMaterialTypes.OrderFinished || fi.ProductionBatch.ManufacturingItem == InventoryMaterialTypes.CriticalFinished) && fi.ProductionBatch.WorkOrderNo != null && allWoNos.Contains(fi.ProductionBatch.WorkOrderNo))
            .ToListAsync();
        var fiByWoNo = finalInspections
            .GroupBy(fi => fi.ProductionBatch.WorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        // 批量加载过程检验数据（用于 G15 次品总量「过程检侧」，仅订单成品物料批次，经批次关联工单）
        var processInspections = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Include(pi => pi.ProductionBatch)
            .Where(InspectionRecordFilters.Process)
            .Where(pi => (pi.ProductionBatch.ManufacturingItem == InventoryMaterialTypes.OrderFinished || pi.ProductionBatch.ManufacturingItem == InventoryMaterialTypes.CriticalFinished)
                      && pi.ProductionBatch.WorkOrderNo != null
                      && allWoNos.Contains(pi.ProductionBatch.WorkOrderNo))
            .ToListAsync();
        var piByWoNo = processInspections
            .GroupBy(pi => pi.ProductionBatch.WorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var inventoryBatches = await _context.InventoryBatches
            .AsNoTracking()
            .Where(ib => ib.MaterialType == InventoryMaterialTypes.OrderFinished && ib.WorkOrderNo != null && allWoNos.Contains(ib.WorkOrderNo))
            .ToListAsync();
        var ibByWoNo = inventoryBatches
            .GroupBy(ib => ib.WorkOrderNo!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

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
            var reworkSourceEntries = BuildReworkSourceEntries(woPiList, woFiList);

            var summary = ComputeSummary(wo,
                customerShortNameByWo.TryGetValue(wo.Id, out var csn) ? csn : "",
                customerSalesmanByWo.TryGetValue(wo.Id, out var sm) ? sm : "",
                woBatches,
                completeRatio, completeDeviation, completeOverRatio, groupDiscountRate, supplySatisfiedRate, fixedSatisfied, nonFixedSatisfied, qualifiedRate,
                woPiList, woFiList,
                reworkSourceEntries);

            // G3: 从用料计划读模型取值
            if (execSummaryByWoId.TryGetValue(wo.Id, out var ls))
            {
                summary.MaterialPlanStatus = ls.MaterialPlanStatus;
                summary.MaterialPlanRate = ls.MaterialPlanRate;
                summary.ProcessCycle = ls.MaxStandardCycle;
                summary.MaterialPlanProportion = ls.MaterialPlanProportion;
                summary.TheoreticalCutoffDate = ls.TheoreticalCutoffDate;
            }

            // G4 估算口径：满足率按生产侧/外购侧拆分（与 ComputeWorkOrderRate 同一实现），供估算总比与被挪用折算使用
            summary.ProductionPlanRate = PlanRateCalculator.ComputeProductionPlanRate(
                wo,
                semiByWoId.TryGetValue(wo.Id, out var semiForRate) ? semiForRate : new List<PurchaseSemiPlan>(),
                piercingByWoId.TryGetValue(wo.Id, out var pierceForRate) ? pierceForRate : new List<RoundBarPiercingPlan>());
            summary.PurchasePlanRate = PlanRateCalculator.ComputePurchasePlanRate(
                wo, finishByWoId.TryGetValue(wo.Id, out var finishForRate) ? finishForRate : new List<PurchaseFinishedPlan>());

            // ========== G4~G8: 5 种用料计划执行状况 ==========

            var allPoList = allPoByWoNo.TryGetValue(wo.WorkOrderNo, out var apo) ? apo : new List<PurchaseOrder>();
            var allRiList = riByWoNo.TryGetValue(wo.WorkOrderNo, out var ari) ? ari : new List<SubcontractReturnItem>();

            // G4: 圆棒穿孔（对外 ±3%）
            if (piercingByWoId.TryGetValue(wo.Id, out var piercingList))
            {
                summary.PiercingPlanWeight = piercingList.Sum(p => p.RequiredWeight);
                // 强制完成的委外子项：委外量按实回收计（2026-11-10，与 G5/G6 采购量按实收计同口径）
                var piercingOrderWeight = allRiList.Where(ri => ri.MaterialCategory == InventoryMaterialTypes.RoughTube)
                    .Sum(ri => ri.IsForceCompleted ? ri.ReturnedWeight : (ri.RequiredWeight ?? 0m));
                var piercingReturnWeight = allRiList.Where(ri => ri.MaterialCategory == InventoryMaterialTypes.RoughTube).Sum(ri => ri.ReturnedWeight);
                summary.PiercingSubOutWeight = piercingOrderWeight;
                summary.PiercingSubStatus = ComputePlanStatus(piercingOrderWeight, summary.PiercingPlanWeight, externalLower, externalUpper);
                summary.PiercingSubInWeight = piercingReturnWeight;
                // 待回收：只对「未回收/部分回收」且未强制完成的子项逐项计缺口（与物料管理「圆钢在穿孔」IsUnfinished 同口径，2026-11-09）
                summary.PiercingSubPendingWeight = allRiList
                    .Where(ri => ri.MaterialCategory == InventoryMaterialTypes.RoughTube && IsPendingSubcontractItem(ri))
                    .Sum(ri => Math.Max(0m, (ri.RequiredWeight ?? 0m) - ri.ReturnedWeight));
                summary.PiercingReturnStatus = piercingOrderWeight > 0
                    ? ComputePlanStatus(piercingReturnWeight, piercingOrderWeight, externalLower, externalUpper, treatZeroActualAsPartial: true) : 0;

                // 出库量/出库三档：委外回收入库批（圆棒+委外）按入库批工单号归属
                var piercingOutWeight = g4g8Aux.GetOutWeight(wo.WorkOrderNo, 4);
                summary.PiercingOutWeight = piercingOutWeight;
                summary.PiercingPendingOutWeight = Math.Max(0m, piercingReturnWeight - piercingOutWeight);
                summary.PiercingOutStatus = piercingReturnWeight > 0
                    ? ComputePlanStatus(piercingOutWeight, piercingReturnWeight, warehouseLower, warehouseUpper, treatZeroActualAsPartial: true) : 0;
                summary.PiercingOutSelfUnopenedWeight = g4g8Aux.GetSelfUnopened(wo.WorkOrderNo, 4);
                summary.PiercingOutOtherUnopenedWeight = g4g8Aux.GetOtherUnopened(wo.WorkOrderNo, 4);
                summary.PiercingOutSelfUsedWeight = g4g8Aux.GetSelfUsed(wo.WorkOrderNo, 4);
                summary.PiercingOutOtherUsedWeight = g4g8Aux.GetOtherUsed(wo.WorkOrderNo, 4);
            }

            // G5: 荒管采购（对外 ±3%）
            if (semiByWoId.TryGetValue(wo.Id, out var semiList))
            {
                summary.SemiPlanWeight = semiList.Sum(p => p.RequiredWeight);
                // 强制完成的采购单：采购量按实收计（视为「这单就这样」），否则「采购量 − 到货量」会残留永不到货的缺口
                var semiOrderWeight = allPoList.Where(po => po.MaterialCategory is InventoryMaterialTypes.RoughTube or InventoryMaterialTypes.SemiFinished)
                    .Sum(po => po.IsForceCompleted ? po.ReceivedWeight : po.Weight);
                var semiInWeight = allPoList.Where(po => po.MaterialCategory is InventoryMaterialTypes.RoughTube or InventoryMaterialTypes.SemiFinished).Sum(po => po.ReceivedWeight);
                summary.SemiOrderWeight = semiOrderWeight;
                summary.SemiOrderStatus = ComputePlanStatus(semiOrderWeight, summary.SemiPlanWeight, externalLower, externalUpper);
                summary.SemiInWeight = semiInWeight;
                // 待货：只对「未到料/部分到货」且未强制完成的采购单逐单计缺口（与物料管理上下文在购口径同口径，2026-11-09）
                summary.SemiPendingWeight = allPoList
                    .Where(po => (po.MaterialCategory is InventoryMaterialTypes.RoughTube or InventoryMaterialTypes.SemiFinished)
                              && IsPendingPurchaseOrder(po))
                    .Sum(po => Math.Max(0m, po.Weight - po.ReceivedWeight));
                summary.SemiInStatus = semiOrderWeight > 0
                    ? ComputePlanStatus(semiInWeight, semiOrderWeight, externalLower, externalUpper, treatZeroActualAsPartial: true) : 0;

                // 出库量/出库三档：荒管采购入库批（圆棒/荒管+采购）按入库批工单号归属
                var semiOutWeight = g4g8Aux.GetOutWeight(wo.WorkOrderNo, 5);
                summary.SemiOutWeight = semiOutWeight;
                summary.SemiPendingOutWeight = Math.Max(0m, semiInWeight - semiOutWeight);
                summary.SemiOutStatus = semiInWeight > 0
                    ? ComputePlanStatus(semiOutWeight, semiInWeight, warehouseLower, warehouseUpper, treatZeroActualAsPartial: true) : 0;
                summary.SemiOutSelfUnopenedWeight = g4g8Aux.GetSelfUnopened(wo.WorkOrderNo, 5);
                summary.SemiOutOtherUnopenedWeight = g4g8Aux.GetOtherUnopened(wo.WorkOrderNo, 5);
                summary.SemiOutSelfUsedWeight = g4g8Aux.GetSelfUsed(wo.WorkOrderNo, 5);
                summary.SemiOutOtherUsedWeight = g4g8Aux.GetOtherUsed(wo.WorkOrderNo, 5);
            }

            // G6: 成品采购（对外 ±3%）
            if (finishByWoId.TryGetValue(wo.Id, out var finishList))
            {
                summary.FinishPlanWeight = finishList.Sum(p => p.RequiredWeight);
                // 强制完成的采购单：采购量按实收计（同 G5 口径）
                var finishOrderWeight = allPoList.Where(po => po.MaterialCategory is InventoryMaterialTypes.CriticalFinished or InventoryMaterialTypes.OrderFinished)
                    .Sum(po => po.IsForceCompleted ? po.ReceivedWeight : po.Weight);
                var finishInWeight = allPoList.Where(po => po.MaterialCategory is InventoryMaterialTypes.CriticalFinished or InventoryMaterialTypes.OrderFinished).Sum(po => po.ReceivedWeight);
                summary.FinishOrderWeight = finishOrderWeight;
                summary.FinishOrderStatus = ComputePlanStatus(finishOrderWeight, summary.FinishPlanWeight, externalLower, externalUpper);
                summary.FinishInWeight = finishInWeight;
                // 待货：只对「未到料/部分到货」且未强制完成的采购单逐单计缺口（与物料管理上下文在购口径同口径，2026-11-09）
                summary.FinishPendingWeight = allPoList
                    .Where(po => (po.MaterialCategory is InventoryMaterialTypes.CriticalFinished or InventoryMaterialTypes.OrderFinished)
                              && IsPendingPurchaseOrder(po))
                    .Sum(po => Math.Max(0m, po.Weight - po.ReceivedWeight));
                summary.FinishInStatus = finishOrderWeight > 0
                    ? ComputePlanStatus(finishInWeight, finishOrderWeight, externalLower, externalUpper, treatZeroActualAsPartial: true) : 0;

                // 出库量/出库三档：成品采购入库批（成品+采购）按入库批工单号归属
                var finishOutWeight = g4g8Aux.GetOutWeight(wo.WorkOrderNo, 6);
                summary.FinishOutWeight = finishOutWeight;
                summary.FinishPendingOutWeight = Math.Max(0m, finishInWeight - finishOutWeight);
                summary.FinishOutStatus = finishInWeight > 0
                    ? ComputePlanStatus(finishOutWeight, finishInWeight, warehouseLower, warehouseUpper, treatZeroActualAsPartial: true) : 0;
                summary.FinishOutSelfUnopenedWeight = g4g8Aux.GetSelfUnopened(wo.WorkOrderNo, 6);
                summary.FinishOutOtherUnopenedWeight = g4g8Aux.GetOtherUnopened(wo.WorkOrderNo, 6);
                summary.FinishOutSelfUsedWeight = g4g8Aux.GetSelfUsed(wo.WorkOrderNo, 6);
                summary.FinishOutOtherUsedWeight = g4g8Aux.GetOtherUsed(wo.WorkOrderNo, 6);
            }

            // G7: 库料使用（入方视角：本工单从仓库领用的料，仅统计来源入库批不属于本工单的部分）
            summary.InventoryOutUnopenedWeight = invUsage.GetUnopened(wo.WorkOrderNo);
            summary.InventoryOutUnopenedQuantity = invUsage.GetUnopenedQuantity(wo.WorkOrderNo);
            summary.InventoryOutSelfUsedWeight = invUsage.GetSelfUsed(wo.WorkOrderNo);
            summary.InventoryOutSelfUsedQuantity = invUsage.GetSelfUsedQuantity(wo.WorkOrderNo);

            // G8: 批号拆分投料（源批次恒为「非工单」，只按使用方工单号归集）
            var splitAgg = splitInputByWoNo.TryGetValue(wo.WorkOrderNo, out var splitVal)
                ? splitVal : (Weight: 0m, Quantity: 0);
            summary.SplitInputWeight = splitAgg.Weight;
            summary.SplitInputQuantity = splitAgg.Quantity;

            // G4 估算列辅助：本工单投料倍率（穿孔/荒管/成品计划任一取 >0，否则记 1）
            summary.InputMultiple = ResolveInputMultiple(wo.Id, piercingByWoId, semiByWoId, finishByWoId);

            // ========== 截止到料日：G4~G6 仓库到料（SourceOrderNo 关联进库批次最大入库日期）∪ 本工单生产领用出库日期 的最大值 ==========
            var arrivalDate = arrivalDateByWoNo.TryGetValue(wo.WorkOrderNo, out var arrD) ? (DateTime?)arrD : null;
            var outboundDate = invUsage.GetMaxOutboundDate(wo.WorkOrderNo);
            summary.CutoffArrivalDate = new DateTime?[] { arrivalDate, outboundDate }.Max();

            // Group 15: 成品入库
            ibByWoNo.TryGetValue(wo.WorkOrderNo, out var woIbList);
            if (woIbList?.Count > 0)
            {
                summary.WarehousingStartDate = woIbList.Min(ib => ib.InboundDate);
                summary.WarehousingEndDate = woIbList.Max(ib => ib.InboundDate);
                summary.WarehousingTotalQty = woIbList.Sum(ib => ib.InitialQuantity);
                summary.WarehousingTotalWeight = woIbList.Sum(ib => ib.InitialWeight);
                // 工单入库状态（4 档：0=无入库 1=入库部分 2=入库完结 3=入库超额；定尺按支数/重量口径超 105% 为超额，与工单级口径一致）
                var isFixed = summary.LengthStatus.IsFixedFamily();
                var isOver = isFixed
                    ? summary.WarehousingTotalQty > wo.TotalQuantity
                    : summary.WarehousingTotalWeight > wo.TotalWeight * completeOverRatio;
                var isComplete = isFixed
                    ? summary.WarehousingTotalQty == wo.TotalQuantity
                    : summary.WarehousingTotalWeight >= wo.TotalWeight * completeRatio
                      && summary.WarehousingTotalWeight >= wo.TotalWeight - completeDeviation;
                summary.WoWarehousingStatus = (summary.WarehousingTotalQty == 0 && summary.WarehousingTotalWeight == 0)
                    ? 0 : isOver ? 3 : isComplete ? 2 : 1;
            }
            else
            {
                summary.WarehousingTotalQty = 0;
                summary.WarehousingTotalWeight = 0;
                summary.WoWarehousingStatus = 0;
            }

            summary.LastRefreshTime = now;
            summaries.Add(summary);
        }

        // 5. 工单级计算（使用全家族数据保证口径正确）
        ComputeWorkOrderInputAggregation(
            summaries, workOrders, supplySatisfiedRate, fixedSatisfied, nonFixedSatisfied, externalLower,
            fixedPartial, nonFixedPartial, finishedPurchasePartial, smallBatchMaxQty, smallBatchSatisfiedRate);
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
        // 档3/4：本工单有活动批次（未产/在产/临时暂停 Suspended）→ 3 生产执行；仅成检/已完成批次 → 4 成品检验
        var producingByWo = batchesByWo.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.Any(b =>
                b.Status == BatchStatus.None || b.Status == BatchStatus.InProgress || b.Status == BatchStatus.Suspended),
            StringComparer.OrdinalIgnoreCase);
        foreach (var summary in summaries)
        {
            var hasProducingBatch = producingByWo.GetValueOrDefault(summary.WorkOrderNo);
            summary.ScheduleStage = summary.IsPaused ? 0
                : summary.IsForceCompleted ? 1
                : summary.WoWarehousingStatus >= 2 ? 1
                : summary.FlowStatus is 0 or 1 ? 2
                : hasProducingBatch ? 3
                : 4;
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
        var completedBatchOutputByWoNo = batchesByWo.Values
            .SelectMany(b => b)
            .Where(b => b.Status == BatchStatus.Completed && !IsExternalOrStockBatch(b) && (b.ManufacturingItem == InventoryMaterialTypes.OrderFinished || b.ManufacturingItem == InventoryMaterialTypes.CriticalFinished))
            .GroupBy(b => b.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g =>
            {
                decimal total = 0;
                foreach (var batch in g)
                {
                    var inputWeight = batch.CurrentValidWeight ?? 0m;
                    var effectiveGroups = batch.ProcessGroups?.Count(pg => HasAnySection(pg)) ?? 0;
                    var discount = 1.0m - effectiveGroups * groupDiscountRate;
                    if (discount < 0) discount = 0;
                    total += Math.Round(inputWeight * discount, 3);
                }
                return Math.Round(total, 3);
            }, StringComparer.OrdinalIgnoreCase);

        foreach (var summary in summaries)
        {
            if (summary.ScheduleStage == 1) continue;

            summary.TotalRemainingWorkDays = summary.ScheduleStage switch
            {
                0 => summary.FlowMaxRemainingWorkDays,   // 暂停：剩余工量停滞展示（恢复后继续）
                2 => summary.ProcessCycle + (int)bufferDays,  // 原料锁定
                3 => summary.FlowMaxRemainingWorkDays,   // 生产执行
                4 => (int)inspectionFixedDays,                // 成品检验
                _ => null
            };

            if (summary.TotalRemainingWorkDays.HasValue && summary.TotalWeight > 0)
            {
                var completedOutput = completedBatchOutputByWoNo.TryGetValue(summary.WorkOrderNo, out var co) ? co : 0m;
                // 库料能顶多少由出库决定：扣减实际出库重量（非计划出库重量）
                var remainingWeight = summary.TotalWeight - summary.FinishPlanWeight - completedOutput;
                if (remainingWeight > 0)
                {
                    var od = ParseOuterDiameter(summary.Specification);
                    if (od.HasValue)
                    {
                        var match = dailyEstimates
                            .Where(e => e.MinOuterDiameter <= od.Value)
                            .OrderByDescending(e => e.MinOuterDiameter)
                            .FirstOrDefault();
                        if (match != null && match.DailyOutputTons > 0)
                            summary.CapacityWorkDays = (int)Math.Ceiling(remainingWeight / 1000m / match.DailyOutputTons);
                    }
                }
                else
                    summary.CapacityWorkDays = 0;
            }

            var totalDays = (summary.TotalRemainingWorkDays ?? 0) + (summary.CapacityWorkDays ?? 0);
            var todayDays = DateOnly.FromDateTime(DateTime.Today).DayNumber;
            var deliveryDays = DateOnly.FromDateTime(summary.DeliveryDate).DayNumber;
            var diff = totalDays + todayDays - deliveryDays;
            summary.UrgencyLevel = diff > urgencyAPlus ? UrgencyLevelKeys.APlusUrgent
                : diff > urgencyA ? UrgencyLevelKeys.AUrgent
                : diff > urgencyB ? UrgencyLevelKeys.BOrder
                : diff > urgencyC ? UrgencyLevelKeys.CSlow
                : UrgencyLevelKeys.DSlow;
            if (pausedIds.Contains(summary.WorkOrderId)) summary.UrgencyLevel = UrgencyLevelKeys.EPaused;
            summary.EstimatedProcessCompletionDate = DateTime.Today.AddDays(totalDays);
            summary.DaysDiffFromDelivery = (summary.EstimatedProcessCompletionDate.Value.Date - summary.DeliveryDate.Date).Days;
        }

        // G16: 原锁备注（仅 ScheduleStage=2 原料锁定时计算，工单级判定）
        // 说明：原料锁定阶段（档2）的判定前提即 FlowStatus!=2，故 A/B 不再重复判断"有效流转≠满足"，
        //       仅按「投料状态 + 附返整状态 / 用料计划状态」区分四类锁定原因。
        foreach (var summary in summaries.Where(s => s.ScheduleStage == 2))
        {
            // 投料满足 → 按附返整状态分 ExecuteRework 生产返整补足 / QualityReplenish 质量补料
            if (summary.InputStatus >= 2)
            {
                // 生产返整补足（ExecuteRework）：附返整满足（缺口可由返整量补齐，处于返整执行）
                // 质量补料（QualityReplenish）：附返整不满足（连返整量算上仍不足，真缺料需补料）
                summary.RawMaterialLockRemark = summary.ReworkStatus >= 2 ? RawMaterialLockRemarkKeys.ExecuteRework : RawMaterialLockRemarkKeys.QualityReplenish;
                continue;
            }

            // 投料不满足 → 按计划状态分 ExecutePlan 执行用料计划 / ImprovePlan 完善用料计划
            var planStatus = (MaterialPlanStatus)summary.MaterialPlanStatus;
            summary.RawMaterialLockRemark = planStatus is MaterialPlanStatus.Satisfied or MaterialPlanStatus.Excess
                ? RawMaterialLockRemarkKeys.ExecutePlan
                : RawMaterialLockRemarkKeys.ImprovePlan;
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
        decimal completeRatio = 0m,
        decimal completeDeviation = 0m,
        decimal completeOverRatio = 1.05m,
        decimal groupDiscountRate = 0m,
        decimal supplySatisfiedRate = 0m,
        decimal fixedSatisfied = 110m,
        decimal nonFixedSatisfied = 120m,
        decimal qualifiedRate = 1m,
        List<QualityInspectionRecord>? processInspections = null,
        List<QualityInspectionRecord>? finalInspections = null,
        List<(decimal Weight, decimal UnitWeight)>? reworkSourceEntries = null)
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
            .Where(b => b.ManufacturingItem == InventoryMaterialTypes.OrderFinished || b.ManufacturingItem == InventoryMaterialTypes.CriticalFinished)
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

        // 逐批计算理论成品并累加
        decimal theorQty = 0;
        decimal theorWeight = 0;
        var isFixed = summary.LengthStatus.IsFixedFamily();
        foreach (var batch in targetBatches)
        {
            var batchInputQty = batch.InputQuantity ?? 0;
            var batchInputWeight = batch.InputWeight ?? 0m;

            // 合格率：定尺按批次生产类型（库存/外购按 100%，其它投料类型按配置 QualifiedRate）；
            // 非定尺已有生产模式扣损（×2.5%/组），按产出的 100% 合格率计算
            var batchQualifiedRate = isFixed
                ? (batch.ProductionType == ProductionTypeKeys.Inventory || batch.ProductionType == ProductionTypeKeys.OutsourcedPurchased
                    ? 1.0m : qualifiedRate)
                : 1.0m;

            // 理论成品支数 = 投料支数 × 制成倍数 × 合格率
            if (batch.ProductionRatio > 0)
                theorQty += batchInputQty * batch.ProductionRatio * batchQualifiedRate;

            // 理论成品重量 = 投料重量 × (1 - 有效生产模式数 × 2.5%)
            var effectiveGroupCount = batch.ProcessGroups?
                .Count(pg => HasAnySection(pg)) ?? 0;
            var discount = 1.0m - effectiveGroupCount * groupDiscountRate;
            if (discount < 0) discount = 0;
            theorWeight += Math.Round(batchInputWeight * discount, 3);
        }
        // 理论成品支数为整数值，四舍五入
        summary.TheoreticalOutputQty = Math.Round(theorQty, 0, MidpointRounding.AwayFromZero);
        summary.TheoreticalOutputWeight = Math.Round(theorWeight, 3);

        // 投料成品比 + 状态（4 档：0=未投料 1=部分 2=满足 3=超量）
        var inputExceedRate = summary.LengthStatus.IsFixedFamily() ? fixedSatisfied : nonFixedSatisfied;
        var (ratio, status) = ComputeInputRatioAndStatus(summary, wo, supplySatisfiedRate, inputExceedRate);
        summary.InputOutputRatio = ratio;
        summary.InputStatus = status;

        // 返整批次：生产类型「返整」已移除（生产批次投料只允许仓库出库/编号拆分），不再存在返整类型批次
        var reworkBatches = new List<ProductionBatch>();

        // Group 13: 有效批次（批次范围与 G11 目标批次一致：全部，含成检/完成）
        var validBatches = targetBatches.ToList();

        summary.ValidBatchCount = validBatches.Count;
        summary.ValidInputQuantity = validBatches.Sum(b => b.CurrentValidQty ?? 0);
        summary.ValidInputWeight = validBatches.Sum(b => b.CurrentValidWeight ?? 0);

        // 流转成品（G13）= 原始投料理论产出 − 理算成品次品（2026-11-11 口径变更）
        // 「有效投料」锁死等于领料量后，本组不再按 CurrentValidQty 重复演算一遍；
        // 赋值推迟到下方「G15 理算成品次品」计算完成之后（原逐批 validTheorQty 演算已删除）。

        // G15 次品总量：过程检/成检次品聚合（仅订单成品批次，0 时不显示）
        // 2026-11-11：检验记录口径收敛为「次品支」单值 → 4 列 = 过程检次品总支 / 成检次品总支 / 理算成品总次支 / 理算成品总次重
        var processInspectionDefectQty = processInspections?.Sum(pi => pi.DefectTotalQuantity ?? 0) ?? 0;
        var finalInspectionDefectQty = finalInspections?.Sum(fi => fi.DefectTotalQuantity ?? 0) ?? 0;
        summary.ProcessInspectionDefectQty = processInspectionDefectQty > 0 ? processInspectionDefectQty : null;
        summary.FinalInspectionDefectQty = finalInspectionDefectQty > 0 ? finalInspectionDefectQty : null;

        // 理算成品次支（B 检验比折算）：过程检按「生产模式（ProcessGroupId）+ 检验项目（SectionName）」逐个组合
        // 计算次品率后累加，即 Σ(该组合次品支 ÷ 该组合检验支) × 该批理论成品支；
        // 同一组合内分次检验（如分人分次）先合并检验支与次品支，组合检验支缺失时不折算；
        // 成检 = 1:1；理算成品次重 = 理算次支 × 该批理论单支重（单支重缺失回退 理论成品重÷理论成品支 → 工单总重÷总支）
        var batchById = targetBatches.ToDictionary(b => b.Id);
        decimal ResolveBatchTheoreticalQty(ProductionBatch b)
            => b.TheoreticalOutputQty
               ?? (int)Math.Round((b.CurrentValidQty ?? 0) * (decimal)b.ProductionRatio, 0, MidpointRounding.AwayFromZero);

        decimal ResolveUnitWeight(ProductionBatch? b, decimal theoreticalQty)
        {
            if (b?.TheoreticalUnitWeight is > 0) return b.TheoreticalUnitWeight.Value;
            if (theoreticalQty > 0 && b?.TheoreticalOutputWeight is > 0)
                return WeightRoundingHelper.Round(b.TheoreticalOutputWeight.Value / theoreticalQty);
            return wo.TotalQuantity > 0 ? WeightRoundingHelper.Round(wo.TotalWeight / wo.TotalQuantity) : 0m;
        }

        decimal convertedFinishedDefectQty = 0m;
        decimal convertedFinishedDefectWeight = 0m;

        if (processInspections is { Count: > 0 })
        {
            foreach (var batchGroup in processInspections.Where(p => p.ProductionBatchId > 0)
                         .GroupBy(p => p.ProductionBatchId))
            {
                batchById.TryGetValue(batchGroup.Key, out var batch);
                var theoreticalQty = batch != null ? ResolveBatchTheoreticalQty(batch) : 0m;
                var unitWeight = ResolveUnitWeight(batch, theoreticalQty);

                // 每个「生产模式 + 检验项目」组合独立计算次品率，再跨组合累加（切忌整批检验支混加：
                // 同阶段并列检验会被重复计入、跨阶段基数不同会稀释比例）
                foreach (var combo in batchGroup.GroupBy(p => new { p.ProcessGroupId, p.SectionName }))
                {
                    var defectQty = combo.Sum(p => (decimal)(p.DefectTotalQuantity ?? 0));
                    if (defectQty <= 0) continue;

                    var inspectedQty = combo.Sum(p => (decimal)(p.Quantity ?? 0));
                    var convertedQty = inspectedQty > 0 && theoreticalQty > 0
                        ? defectQty / inspectedQty * theoreticalQty
                        : defectQty;

                    convertedFinishedDefectQty += convertedQty;
                    convertedFinishedDefectWeight += convertedQty * unitWeight;
                }
            }
        }

        if (finalInspections is { Count: > 0 })
        {
            foreach (var group in finalInspections.Where(f => f.ProductionBatchId > 0).GroupBy(f => f.ProductionBatchId))
            {
                var defectQty = group.Sum(f => (decimal)(f.DefectTotalQuantity ?? 0));
                if (defectQty <= 0) continue;

                batchById.TryGetValue(group.Key, out var batch);
                var theoreticalQty = batch != null ? ResolveBatchTheoreticalQty(batch) : 0m;

                convertedFinishedDefectQty += defectQty;
                convertedFinishedDefectWeight += defectQty * ResolveUnitWeight(batch, theoreticalQty);
            }
        }

        summary.ConvertedFinishedDefectQty = convertedFinishedDefectQty > 0
            ? Math.Round(convertedFinishedDefectQty, 0, MidpointRounding.AwayFromZero)
            : null;
        summary.ConvertedFinishedDefectWeight = convertedFinishedDefectWeight > 0
            ? WeightRoundingHelper.Round(convertedFinishedDefectWeight)
            : null;

        // Group 13: 流转成品支数/重量 = 原始投料理论产出 − 理算成品次品（负值归零）
        // 次品取页面同口径的「理算成品总次支/总次重」（已四舍五入），保证两列相减严格成立
        var flowDefectQty = (decimal)(summary.ConvertedFinishedDefectQty ?? 0);
        var flowDefectWeight = summary.ConvertedFinishedDefectWeight ?? 0m;
        summary.ValidOutputQty = Math.Max(0m, summary.TheoreticalOutputQty - flowDefectQty);
        summary.ValidOutputWeight = Math.Max(0m, summary.TheoreticalOutputWeight - flowDefectWeight);

        // 理论返整可产成支 = Σ(每条返整记录重量 ÷ 该记录原批次单支重)
        // 原批次单支重：统一按批次「理论单支重」（无论定尺）；理论单支重缺失时兜底按「领料重量 ÷ (领料支数 × 制成倍数)」估算；
        // 单支重仍缺失的返整记录不贡献可产成支（但返整量合计照常计入）
        if (reworkSourceEntries is { Count: > 0 })
        {
            var produceQty = reworkSourceEntries.Sum(e => e.Weight / e.UnitWeight);
            summary.ReworkTheoreticalProduceQty = produceQty > 0
                ? (int)Math.Round(produceQty, 0, MidpointRounding.AwayFromZero)
                : null;
        }
        else
        {
            summary.ReworkTheoreticalProduceQty = null;
        }

        // 是否必返整（ReworkInputConsistency）由工单级计算在 ComputeWorkOrderInputAggregation 统一判定，此处不设置

        decimal reworkTheorQty = 0;
        decimal reworkTheorWeight = 0;
        foreach (var batch in reworkBatches)
        {
            var batchInputQty = batch.CurrentValidQty ?? 0;
            var batchInputWeight = batch.CurrentValidWeight ?? 0m;
            // 支数折算与合格流转一致：定尺时库存/外购投料按 100%，其它投料类型按配置 QualifiedRate；非定尺按 100%
            if (batch.ProductionRatio > 0)
            {
                var batchQualifiedRate = isFixed
                    ? (batch.ProductionType == ProductionTypeKeys.Inventory || batch.ProductionType == ProductionTypeKeys.OutsourcedPurchased
                        ? 1.0m : qualifiedRate)
                    : 1.0m;
                reworkTheorQty += batchInputQty * batch.ProductionRatio * batchQualifiedRate;
            }

            var effectiveGroupCount = batch.ProcessGroups?
                .Count(pg => HasAnySection(pg)) ?? 0;
            var discount = 1.0m - effectiveGroupCount * groupDiscountRate;
            if (discount < 0) discount = 0;
            reworkTheorWeight += Math.Round(batchInputWeight * discount, 3);
        }
        summary.ReworkTheoreticalOutputQty = Math.Round(reworkTheorQty, 3);
        summary.ReworkTheoreticalOutputWeight = Math.Round(reworkTheorWeight, 3);

        // 理论返整可产成重：返整量字段随检验记录口径收敛于 2026-11-02 删除，恒为空
        summary.ReworkTheoreticalProduceWeight = null;

        // 待返整成支 = 理论返整可产成支 − 返整理论成品支（无可产成支为空，负值归0）
        summary.PendingReworkOutputQty = summary.ReworkTheoreticalProduceQty.HasValue
            ? Math.Max(0m, summary.ReworkTheoreticalProduceQty.Value - summary.ReworkTheoreticalOutputQty)
            : null;

        // 待返整成重 = 理论返整可产成重 − 返整理论成品重（无可产成重为空，负值归0）
        summary.PendingReworkOutputWeight = summary.ReworkTheoreticalProduceWeight.HasValue
            ? Math.Max(0m, summary.ReworkTheoreticalProduceWeight.Value - summary.ReworkTheoreticalOutputWeight)
            : null;

        // Group 12: 有效流转 = 流转成品（已扣理算次品）+ 返整理论产出；负值归零
        // 2026-11-11：次品已在 ValidOutputQty/ValidOutputWeight 中扣除，此处不得再减一次
        var combinedFlowQty = Math.Max(0, summary.ValidOutputQty + summary.ReworkTheoreticalOutputQty);
        var combinedFlowWeight = Math.Max(0, summary.ValidOutputWeight + summary.ReworkTheoreticalOutputWeight);
        var flowExceedRate = summary.LengthStatus.IsFixedFamily() ? fixedSatisfied : nonFixedSatisfied;
        var (flowRatio, flowStatus) = ComputeInputRatioAndStatus(
            summary.LengthStatus, combinedFlowQty, combinedFlowWeight, wo.TotalQuantity, wo.TotalWeight, supplySatisfiedRate, flowExceedRate);
        summary.FlowOutputRatio = flowRatio;
        summary.FlowStatus = flowStatus;

        // G12: 总批次数 & 未完成批数（制造物品=订单成品的所有批次）
        var allTargetBatches = targetBatches.Concat(reworkBatches).ToList();
        summary.FlowTotalBatchCount = allTargetBatches.Count;
        summary.FlowIncompleteBatchCount = allTargetBatches.Count(b => b.Status != BatchStatus.Completed);
        summary.FlowMaxRemainingWorkDays = allTargetBatches.Count > 0
            ? allTargetBatches.Max(b => b.RemainingWorkDays)
            : 0;

        // ========== Group 17: 在产节点待量 ==========
        // 8 个固定节点定义改由 ProductionPendingNodeHelper.NodeDefs 单源提供（生产模式名称, 工段名称）
        var nodeDefs = ProductionPendingNodeHelper.NodeDefs;

        // 使用所有非完成/成检批次（含正常 + 返整）
        var group14Batches = ProductionPendingNodeHelper.ActiveBatches(batches);

        // 待量计算（批次粒度，顺带产出各节点在产/在途名单）
        var pendingNodes = ProductionPendingNodeHelper.Compute(group14Batches);
        var pendingValues = ProductionPendingNodeHelper.Totals(pendingNodes);

        // 将待量赋值到 summary 的 8 个 PendingSection* 字段
        ProductionPendingNodeHelper.ApplyTo(summary, pendingNodes);

        // ========== 变形生产模式完成三档 + 生产关注生产模式（先判变形生产模式完成，再生成关注生产模式） ==========
        // 「无在产批次」= 没投料（无批次）或 生产批号既不在产也未产（批次全成检/完成）→ group14Batches 为空
        if (group14Batches.Count == 0)
        {
            // 略：无在产批次，与生产情况不相干 → 关注生产模式显示 "-"
            summary.DeformedProcessCompleted = null;
            summary.ProductionAttentionProcess = null;
        }
        else
        {
            // 变形生产模式完成 = 后6项（全部冷轧/冷拔）之和=0 → 是（收尾）；否则 → 否
            var rollingSum = pendingValues[ProcessKeys.ColdRoll60] + pendingValues[ProcessKeys.ColdRoll50] + pendingValues[ProcessKeys.ColdRoll30]
                + pendingValues[ProcessKeys.ColdRoll20] + pendingValues[ProcessKeys.ThreeRollColdRoll] + pendingValues[ProcessKeys.ColdDraw];
            summary.DeformedProcessCompleted = rollingSum == 0m;

            if (rollingSum == 0m)
            {
                // 是：变形生产模式全部完成，处于与成品检验衔接的收尾状态 → 关注生产模式「生产收尾」
                summary.ProductionAttentionProcess = ProductionAttentionKeys.Finish;
            }
            else
            {
                // 否：仍有变形待量 → 原逻辑，取待量>0 且 SequenceNumber 最小的生产模式名称
                // 取第一个有 ProcessGroup 的批次作为 SequenceNumber 参照
                var refPgMap = group14Batches
                    .Where(b => b.ProcessGroups != null && b.ProcessGroups.Count > 0)
                    .SelectMany(b => b.ProcessGroups)
                    .Where(pg => !string.IsNullOrEmpty(pg.ProcessName))
                    .GroupBy(pg => pg.ProcessName, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Min(pg => pg.SequenceNumber), StringComparer.OrdinalIgnoreCase);

                summary.ProductionAttentionProcess = nodeDefs
                    .Where(n => pendingValues[n.ProcessName] > 0 && refPgMap.ContainsKey(n.ProcessName))
                    .OrderBy(n => refPgMap[n.ProcessName])
                    .Select(n => n.ProcessName)
                    .FirstOrDefault();
            }
        }

        // MaxBatchRemainingWorkDays: 此工单号下所有批次中 RemainingWorkDays 最大值
        summary.MaxBatchRemainingWorkDays = batches.Count > 0
            ? batches.Max(b => b.RemainingWorkDays)
            : (int?)null;

        return summary;
    }

    private static (decimal ratio, int status) ComputeInputRatioAndStatus(
        WorkOrderExecutionSummary summary, WoEntity wo, decimal satisfiedRate, decimal exceedRate)
    {
        return ComputeInputRatioAndStatus(summary.LengthStatus, summary.TheoreticalOutputQty, summary.TheoreticalOutputWeight, wo.TotalQuantity, wo.TotalWeight, satisfiedRate, exceedRate);
    }

    private static (decimal ratio, int status) ComputeInputRatioAndStatus(
        string lengthStatus, decimal outputQty, decimal outputWeight, int totalQty, decimal totalWeight, decimal satisfiedRate, decimal exceedRate)
    {
        var isFixed = lengthStatus.IsFixedFamily();
        decimal ratio;

        if (isFixed)
        {
            ratio = totalQty > 0
                ? Math.Round(outputQty / totalQty * 100, 2)
                : 0;
        }
        else
        {
            ratio = totalWeight > 0
                ? Math.Round(outputWeight / totalWeight * 100, 2)
                : 0;
        }

        int status;
        if (ratio <= 0)
            status = 0;      // 未投料
        else if (ratio > exceedRate)
            status = 3;      // 超量
        else if (ratio >= satisfiedRate)
            status = 2;      // 满足
        else
            status = 1;      // 部分

        return (ratio, status);
    }

    /// <summary>
    /// 构建返整可产成支明细。
    /// <para>
    /// ⚠️ 2026-11-02：检验记录「返整重量」列已删除（不合格口径收敛为单值、次品重量不再计算），
    /// 返整可产成支明细已无数据来源 → 恒返回空集（参数保留以兼容 ComputeSummary 入参口径）。
    /// </para>
    /// </summary>
    private static List<(decimal Weight, decimal UnitWeight)> BuildReworkSourceEntries(
        List<QualityInspectionRecord>? processInspections,
        List<QualityInspectionRecord>? finalInspections)
        => new();

    /// <summary>
    /// 是否为外购/库存投料批次：其重量已由成品采购计划扣减（产能工量主公式），
    /// 批次投料完成后不再经 completedOutput 重复扣减，否则外购重量被扣除两次造成负值低估。
    /// ⚠️ 判定条件中含 ProductionTypeKeys.Inventory（库存投料批次）——用料计划的「库存使用」已删除，
    /// 该分支的扣减依据仅剩成品采购；是否继续排除库存投料批次待确认（当前行为保持不变）。
    /// </summary>
    private static bool IsExternalOrStockBatch(ProductionBatch b)
        => b.ProductionType == ProductionTypeKeys.OutsourcedPurchased || b.ProductionType == ProductionTypeKeys.Inventory;

    private static bool HasAnySection(ProcessGroup pg)
    {
        // "在制检"和"附加成检"不计入有效生产模式，不参与理论重量扣除
        if (pg.ProcessName == ProcessKeys.InProcessRepair || pg.ProcessName == ProcessKeys.AdditionalFinalInspection)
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
        decimal supplySatisfiedRate, decimal fixedSatisfied, decimal nonFixedSatisfied, decimal planExecLowerBound,
        decimal fixedPartial, decimal nonFixedPartial, decimal finishedPurchasePartial,
        decimal smallBatchMaxQty, decimal smallBatchSatisfiedRate)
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
            var groupWorkOrders = group.Select(g => g.WorkOrder).ToList();
            var groupSummaries = group.Select(g => g.Summary).ToList();

            // Group 3 的工单级用料计划（满足率/状态）已从 WorkOrderListSummary 预读，不再重算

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

            var totalQty = groupWorkOrders.Sum(wo => wo.TotalQuantity);
            var totalWeight = groupWorkOrders.Sum(wo => wo.TotalWeight);

            if (totalQty > 0 || totalWeight > 0)
            {
                var isFixed = groupSummaries.First().LengthStatus.IsFixedFamily();

                // Group 14: 附返整工单状态 —— 流转成品（已扣理算次品）+ 理论返整可产成，负值归零
                // 2026-11-11：次品已在 ValidOutputQty 中扣除，此处不再重复减 FinalInspectionDefectQty
                var totalWithReworkQty = Math.Max(0, groupSummaries.Sum(s => s.ValidOutputQty + (s.ReworkTheoreticalProduceQty ?? 0)));
                var totalWithReworkWeight = Math.Max(0, groupSummaries.Sum(s => s.ValidOutputWeight + (s.ReworkTheoreticalProduceWeight ?? 0)));

                decimal reworkMainRatio;
                if (isFixed)
                {
                    reworkMainRatio = totalQty > 0
                        ? Math.Round(totalWithReworkQty / totalQty * 100, 2)
                        : 0;
                }
                else
                {
                    reworkMainRatio = totalWeight > 0
                        ? Math.Round(totalWithReworkWeight / totalWeight * 100, 2)
                        : 0;
                }

                var reworkExceedRate = isFixed ? fixedSatisfied : nonFixedSatisfied;
                int reworkMainStatus;
                if (reworkMainRatio <= 0)
                    reworkMainStatus = 0;
                else if (reworkMainRatio > reworkExceedRate)
                    reworkMainStatus = 3;      // 超量
                else if (reworkMainRatio >= supplySatisfiedRate)
                    reworkMainStatus = 2;
                else
                    reworkMainStatus = 1;

                // 是否必返整：附返整状态=满足/超量 且 有效流转状态未满足（未投料/部分；超量视为满足）
                var mustRework = reworkMainStatus >= 2 && groupSummaries[0].FlowStatus is 0 or 1;
                foreach (var s in groupSummaries)
                {
                    s.ReworkStatus = reworkMainStatus;
                    s.ReworkInputConsistency = mustRework ? "是" : "否";
                }
            }

            // G4 估算用料状态：按「估算投料总比」判定，与「用料计划状态」共用 PlanRateCalculator.EvaluateStatus
            // （损耗折算 + 小批量规则，阈值全部来自配置表 MaterialPlanStatus 分类）
            foreach (var s in groupSummaries)
            {
                var unplannedRate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
                    s.LengthStatus.IsFixedFamily(),
                    s.TotalQuantity, s.InputMultiple,
                    s.InventoryOutSelfUsedQuantity, s.SplitInputQuantity, s.InventoryOutUnopenedQuantity,
                    s.TotalWeight, s.InventoryOutSelfUsedWeight, s.SplitInputWeight, s.InventoryOutUnopenedWeight);

                var productionPlanWeight = s.PiercingPlanWeight + s.SemiPlanWeight;
                var productionDiverted = s.PiercingOutOtherUnopenedWeight + s.PiercingOutOtherUsedWeight
                                       + s.SemiOutOtherUnopenedWeight + s.SemiOutOtherUsedWeight;
                var purchaseDiverted = s.FinishOutOtherUnopenedWeight + s.FinishOutOtherUsedWeight;

                var divertedRate = MaterialPlanEstimateHelper.ComputeDivertedInputRate(
                    s.ProductionPlanRate, s.PurchasePlanRate,
                    productionPlanWeight, s.FinishPlanWeight,
                    productionDiverted, purchaseDiverted);

                var estimatedRatio = MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(
                    s.MaterialPlanRate, unplannedRate, divertedRate);

                var (estProduction, estPurchase) = MaterialPlanEstimateHelper.ComputeEstimatedSplit(
                    s.ProductionPlanRate, s.PurchasePlanRate,
                    productionPlanWeight, s.FinishPlanWeight,
                    productionDiverted, purchaseDiverted,
                    unplannedRate);

                s.EstimatedInputStatus = (int)PlanRateCalculator.EvaluateStatus(
                    estimatedRatio, Math.Max(0m, estProduction), Math.Max(0m, estPurchase),
                    s.LengthStatus.IsFixedFamily(), s.TotalQuantity,
                    fixedSatisfied, nonFixedSatisfied,
                    fixedPartial, nonFixedPartial, finishedPurchasePartial,
                    smallBatchMaxQty, smallBatchSatisfiedRate);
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
    /// 构建 G4~G6 新增口径的辅助聚合：仓库到料批（圆棒委外回收 / 采购入库）按入库批工单号归属 → 生产领用出库量 + 出库三档。
    /// 说明：历史出库记录普遍缺出库工单号，故 G4~G6 出库量按「入库批工单号」归属，而非出库单工单号。
    /// </summary>
    private async Task<G4G8AuxData> LoadG4G8AuxDataAsync(IEnumerable<string> workOrderNos)
    {
        var data = new G4G8AuxData();
        var woNos = workOrderNos.ToList();
        var purchaseSource = InboundSource.Purchase.ToString();
        var subcontractSource = InboundSource.Subcontract.ToString();

        // ===== G4~G6 仓库到料批 =====
        var arrivalBatchRows = woNos.Count == 0
            ? new List<ArrivalBatchRow>()
            : (await _context.InventoryBatches
                .AsNoTracking()
                .Where(ib => ib.WorkOrderNo != null
                          && woNos.Contains(ib.WorkOrderNo)
                          && ((ib.MaterialType == InventoryMaterialTypes.RoughTube
                               && (ib.InboundSource == subcontractSource || ib.InboundSource == purchaseSource))
                           || (ib.InboundSource == purchaseSource
                               && (ib.MaterialType == InventoryMaterialTypes.SemiFinished
                                   || ib.MaterialType == InventoryMaterialTypes.CriticalFinished
                                   || ib.MaterialType == InventoryMaterialTypes.OrderFinished))))
                .Select(ib => new ArrivalBatchRow
                {
                    Id = ib.Id,
                    InventoryBatchNo = ib.InventoryBatchNo,
                    MaterialType = ib.MaterialType,
                    InboundSource = ib.InboundSource,
                    WorkOrderNo = ib.WorkOrderNo,
                })
                .ToListAsync());

        if (arrivalBatchRows.Count > 0)
        {
            var arrivalBatchIds = arrivalBatchRows.Select(b => b.Id).Distinct().ToList();

            // 出库单：到料批的生产领用出库（按 InventoryBatchId 归属，统一关联键）
            var outboundByBatchId = new Dictionary<int, List<ArrivalOutboundRow>>();
            foreach (var chunk in arrivalBatchIds.Chunk(1000))
            {
                var rows = await _context.OutboundRecords
                    .AsNoTracking()
                    .Where(or => or.OutboundType == OutboundType.ProductionPick
                              && chunk.Contains(or.InventoryBatchId))
                    .Select(or => new ArrivalOutboundRow
                    {
                        Id = or.Id,
                        InventoryBatchId = or.InventoryBatchId,
                        OutboundWeight = or.OutboundWeight,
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
                    : (b.MaterialType == InventoryMaterialTypes.RoughTube || b.MaterialType == InventoryMaterialTypes.SemiFinished) ? 5 : 6;

                var outs = outboundByBatchId.GetValueOrDefault(b.Id);
                decimal total = 0m, selfUsed = 0m, otherUsed = 0m;
                decimal selfUnopened = 0m, otherUnopened = 0m;
                if (outs != null)
                {
                    foreach (var o in outs)
                    {
                        total += o.OutboundWeight;
                        if (!linkedPickWorkOrder.TryGetValue(o.Id, out var linkedWo))
                        {
                            // 未开卡：按出库单工单号归属（①本工单未开卡 / ②挪用其它未开卡，含空与「非工单」）
                            if (!string.IsNullOrEmpty(o.WorkOrderNo)
                                && string.Equals(o.WorkOrderNo, b.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
                                selfUnopened += o.OutboundWeight;
                            else
                                otherUnopened += o.OutboundWeight;
                            continue;
                        }

                        if (!string.IsNullOrEmpty(linkedWo) && string.Equals(linkedWo, b.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
                            selfUsed += o.OutboundWeight;
                        else
                            otherUsed += o.OutboundWeight;
                    }

                    // 旧数据兜底：存在 OutboundRecordId 为空的仓库投料行 → 该批整体视为已开卡（①②=0），
                    // 未开卡部分按历史投料行的工单占比分摊到③/④，比例无依据（投料重合计=0）时归④
                    if (legacyByBatchId.TryGetValue(b.Id, out var legacy) && legacy.Count > 0)
                    {
                        var remaining = selfUnopened + otherUnopened;
                        if (remaining > 0m)
                        {
                            var totalInput = legacy.Sum(x => x.InputWeight);
                            if (totalInput > 0m)
                            {
                                foreach (var g in legacy.GroupBy(x => x.WorkOrderNo ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                                {
                                    var share = g.Sum(x => x.InputWeight) / totalInput * remaining;
                                    if (!string.IsNullOrEmpty(g.Key) && string.Equals(g.Key, b.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
                                        selfUsed += share;
                                    else
                                        otherUsed += share;
                                }
                            }
                            else
                            {
                                otherUsed += remaining;
                            }
                            selfUnopened = 0m;
                            otherUnopened = 0m;
                        }
                    }
                }

                data.AddOutWeight(b.WorkOrderNo, stream, total);
                data.AddSelfUsed(b.WorkOrderNo, stream, selfUsed);
                data.AddOtherUsed(b.WorkOrderNo, stream, otherUsed);
                // 四档：①本工单未开卡 + ②挪用其它未开卡 + ③本工单使用 + ④挪用其它 ≡ 出库总量
                data.AddSelfUnopened(b.WorkOrderNo, stream, selfUnopened);
                data.AddOtherUnopened(b.WorkOrderNo, stream, otherUnopened);
            }
        }

        return data;
    }

    /// <summary>
    /// 构建 G7「库料使用」聚合（入方视角：本工单从仓库领用的料）。
    /// 只统计「来源入库批不属于本工单」的部分，即入库批工单号 ≠ 领用方工单号（含入库批无工单号）。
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
                })
                .ToListAsync();
            openedRows.AddRange(rows);
        }

        if (openedRows.Count > 0)
        {
            var batchIds = openedRows.Select(r => r.InventoryBatchId).Distinct().ToList();
            var sourceWoByBatchId = new Dictionary<int, string?>();
            foreach (var chunk in batchIds.Chunk(1000))
            {
                var rows = await _context.InventoryBatches.AsNoTracking()
                    .Where(ib => chunk.Contains(ib.Id))
                    .Select(ib => new { ib.Id, ib.WorkOrderNo })
                    .ToListAsync();
                foreach (var r in rows) sourceWoByBatchId[r.Id] = r.WorkOrderNo;
            }

            foreach (var r in openedRows)
            {
                if (!sourceWoByBatchId.TryGetValue(r.InventoryBatchId, out var sourceWo)) continue;
                // 来源入库批属于本工单 → 不属于「库料使用」
                if (!string.IsNullOrEmpty(sourceWo) && string.Equals(sourceWo, r.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
                    continue;
                data.AddSelfUsed(r.WorkOrderNo, r.InputWeight, r.InputQuantity);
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
            var pickSourceWoByBatchId = new Dictionary<int, string?>();
            foreach (var chunk in pickBatchIds.Chunk(1000))
            {
                var rows = await _context.InventoryBatches.AsNoTracking()
                    .Where(ib => chunk.Contains(ib.Id))
                    .Select(ib => new { ib.Id, ib.WorkOrderNo })
                    .ToListAsync();
                foreach (var r in rows) pickSourceWoByBatchId[r.Id] = r.WorkOrderNo;
            }

            foreach (var r in pickRows)
            {
                if (r.WorkOrderNo is null) continue;
                data.SetMaxOutboundDate(r.WorkOrderNo, r.OutboundDate);
                if (openedOutboundIds.Contains(r.Id)) continue;
                if (!pickSourceWoByBatchId.TryGetValue(r.InventoryBatchId, out var sourceWo)) continue;
                // 来源入库批属于本工单（出库单工单号 = 入库批工单号）→ 不属于「库料使用」
                if (!string.IsNullOrEmpty(sourceWo) && string.Equals(sourceWo, r.WorkOrderNo, StringComparison.OrdinalIgnoreCase))
                    continue;
                data.AddUnopened(r.WorkOrderNo, r.OutboundWeight, r.OutboundQuantity);
            }
        }

        return data;
    }

    /// <summary>
    /// 构建 G8「批号拆分投料」聚合：工时卡（ProductionBatch）工单号 → SourceType=SplitFromNumber 的投料重量合计。
    /// 源批次恒为「非工单」，故只按使用方工单号归集，无未开卡/挪用维度。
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
                select new { pb.WorkOrderNo, pbi.InputWeight, pbi.InputQuantity })
                .ToListAsync();
            rows.AddRange(chunkRows.Select(r => (r.WorkOrderNo, r.InputWeight, r.InputQuantity)));
        }

        foreach (var r in rows)
        {
            if (string.IsNullOrEmpty(r.WoNo)) continue;
            var cur = result.GetValueOrDefault(r.WoNo);
            result[r.WoNo] = (cur.Weight + r.Weight, cur.Quantity + r.Quantity);
        }
        return result;
    }

    /// <summary>
    /// 解析工单投料倍率：依次取 穿孔/荒管/成品 计划中第一个 &gt;0 的 InputMultiple，全无记 1。
    /// （真库同工单倍率唯一，Semi 与 Piercing 值一致，故取任一即可）
    /// </summary>
    private static int ResolveInputMultiple(
        int workOrderId,
        Dictionary<int, List<RoundBarPiercingPlan>> piercingByWoId,
        Dictionary<int, List<PurchaseSemiPlan>> semiByWoId,
        Dictionary<int, List<PurchaseFinishedPlan>> finishByWoId)
    {
        if (piercingByWoId.TryGetValue(workOrderId, out var piercings))
        {
            var v = piercings.Select(p => p.InputMultiple).FirstOrDefault(x => x > 0);
            if (v > 0) return v;
        }

        if (semiByWoId.TryGetValue(workOrderId, out var semis))
        {
            var v = semis.Select(p => p.InputMultiple).FirstOrDefault(x => x > 0);
            if (v > 0) return v;
        }

        if (finishByWoId.TryGetValue(workOrderId, out var finishes))
        {
            var v = finishes.Select(p => p.InputMultiple ?? 0).FirstOrDefault(x => x > 0);
            if (v > 0) return v;
        }

        return 1;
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
        public string MaterialType { get; set; } = null!;
        public string InboundSource { get; set; } = null!;
        public string? WorkOrderNo { get; set; }
    }

    /// <summary>G4~G6 到料批对应的生产领用出库单投影行</summary>
    private sealed class ArrivalOutboundRow
    {
        public long Id { get; set; }
        public int InventoryBatchId { get; set; }
        public decimal OutboundWeight { get; set; }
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
    /// 采购单是否仍欠交（「未到料/部分到货」且未强制完成）。
    /// 与物料管理上下文在购口径一致（<see cref="MES.Services.Materials.PurchaseOrderService"/> 取 <c>Status ∈ {Open, Partial}</c>）；
    /// 强制完成会把 Status 置为 Completed，此处显式判 <c>IsForceCompleted</c> 与供应商待收货口径对齐。
    /// </summary>
    private static bool IsPendingPurchaseOrder(PurchaseOrder po)
        => !po.IsForceCompleted
           && po.Status is PurchaseOrderStatus.Open or PurchaseOrderStatus.Partial;

    /// <summary>
    /// 委外子项是否仍欠交（「未回收/部分回收」且未强制完成）。
    /// 与物料管理上下文 <c>SubcontractOrderService.IsUnfinished</c> 同口径（ProcessStatus 空视为未完成）。
    /// </summary>
    private static bool IsPendingSubcontractItem(SubcontractReturnItem ri)
        => !ri.IsForceCompleted
           && !string.Equals(ri.ProcessStatus, nameof(SubcontractOrderStatus.Completed), StringComparison.OrdinalIgnoreCase)
           && !string.Equals(ri.ProcessStatus, nameof(SubcontractOrderStatus.OverReceived), StringComparison.OrdinalIgnoreCase);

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
        target.PiercingSubInWeight = source.PiercingSubInWeight;
        target.PiercingSubPendingWeight = source.PiercingSubPendingWeight;
        target.PiercingReturnStatus = source.PiercingReturnStatus;
        target.PiercingOutWeight = source.PiercingOutWeight;
        target.PiercingPendingOutWeight = source.PiercingPendingOutWeight;
        target.PiercingOutStatus = source.PiercingOutStatus;
        target.PiercingOutSelfUnopenedWeight = source.PiercingOutSelfUnopenedWeight;
        target.PiercingOutOtherUnopenedWeight = source.PiercingOutOtherUnopenedWeight;
        target.PiercingOutSelfUsedWeight = source.PiercingOutSelfUsedWeight;
        target.PiercingOutOtherUsedWeight = source.PiercingOutOtherUsedWeight;
        target.SemiPlanWeight = source.SemiPlanWeight;
        target.SemiOrderWeight = source.SemiOrderWeight;
        target.SemiOrderStatus = source.SemiOrderStatus;
        target.SemiInWeight = source.SemiInWeight;
        target.SemiPendingWeight = source.SemiPendingWeight;
        target.SemiInStatus = source.SemiInStatus;
        target.SemiOutWeight = source.SemiOutWeight;
        target.SemiPendingOutWeight = source.SemiPendingOutWeight;
        target.SemiOutStatus = source.SemiOutStatus;
        target.SemiOutSelfUnopenedWeight = source.SemiOutSelfUnopenedWeight;
        target.SemiOutOtherUnopenedWeight = source.SemiOutOtherUnopenedWeight;
        target.SemiOutSelfUsedWeight = source.SemiOutSelfUsedWeight;
        target.SemiOutOtherUsedWeight = source.SemiOutOtherUsedWeight;
        target.FinishPlanWeight = source.FinishPlanWeight;
        target.FinishOrderWeight = source.FinishOrderWeight;
        target.FinishOrderStatus = source.FinishOrderStatus;
        target.FinishInWeight = source.FinishInWeight;
        target.FinishPendingWeight = source.FinishPendingWeight;
        target.FinishInStatus = source.FinishInStatus;
        target.FinishOutWeight = source.FinishOutWeight;
        target.FinishPendingOutWeight = source.FinishPendingOutWeight;
        target.FinishOutStatus = source.FinishOutStatus;
        target.FinishOutSelfUnopenedWeight = source.FinishOutSelfUnopenedWeight;
        target.FinishOutOtherUnopenedWeight = source.FinishOutOtherUnopenedWeight;
        target.FinishOutSelfUsedWeight = source.FinishOutSelfUsedWeight;
        target.FinishOutOtherUsedWeight = source.FinishOutOtherUsedWeight;
        // G7 库料使用 + G8 批号拆分投料（含量/支数两口径 + 投料倍率 + 估算用料状态）
        target.InventoryOutUnopenedWeight = source.InventoryOutUnopenedWeight;
        target.InventoryOutUnopenedQuantity = source.InventoryOutUnopenedQuantity;
        target.InventoryOutSelfUsedWeight = source.InventoryOutSelfUsedWeight;
        target.InventoryOutSelfUsedQuantity = source.InventoryOutSelfUsedQuantity;
        target.SplitInputWeight = source.SplitInputWeight;
        target.SplitInputQuantity = source.SplitInputQuantity;
        target.InputMultiple = source.InputMultiple;
        target.EstimatedInputStatus = source.EstimatedInputStatus;

        // Group 11
        target.InputStartDate = source.InputStartDate;
        target.InputEndDate = source.InputEndDate;
        target.TotalBatchCount = source.TotalBatchCount;
        target.InputQuantity = source.InputQuantity;
        target.InputWeight = source.InputWeight;
        target.TheoreticalOutputQty = source.TheoreticalOutputQty;
        target.TheoreticalOutputWeight = source.TheoreticalOutputWeight;
        target.InputOutputRatio = source.InputOutputRatio;
        target.InputStatus = source.InputStatus;

        // Group 13
        target.ValidBatchCount = source.ValidBatchCount;
        target.ValidInputQuantity = source.ValidInputQuantity;
        target.ValidInputWeight = source.ValidInputWeight;
        target.ValidOutputQty = source.ValidOutputQty;
        target.ValidOutputWeight = source.ValidOutputWeight;
        // Group 14
        target.ReworkTheoreticalProduceQty = source.ReworkTheoreticalProduceQty;
        target.ReworkTheoreticalProduceWeight = source.ReworkTheoreticalProduceWeight;
        target.PendingReworkOutputQty = source.PendingReworkOutputQty;
        target.PendingReworkOutputWeight = source.PendingReworkOutputWeight;
        target.ReworkStatus = source.ReworkStatus;
        target.ReworkInputConsistency = source.ReworkInputConsistency;
        target.ReworkTheoreticalOutputQty = source.ReworkTheoreticalOutputQty;
        target.ReworkTheoreticalOutputWeight = source.ReworkTheoreticalOutputWeight;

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

        // G16
        target.ScheduleStage = source.ScheduleStage;
        target.TotalRemainingWorkDays = source.TotalRemainingWorkDays;
        target.CapacityWorkDays = source.CapacityWorkDays;
        target.UrgencyLevel = source.UrgencyLevel;
        target.EstimatedProcessCompletionDate = source.EstimatedProcessCompletionDate;
        target.DaysDiffFromDelivery = source.DaysDiffFromDelivery;
        target.RawMaterialLockRemark = source.RawMaterialLockRemark;

        // Group 17
        target.PendingSectionRoughTube = source.PendingSectionRoughTube;
        target.PendingSectionWarehouseFix = source.PendingSectionWarehouseFix;
        target.PendingSection60Roll = source.PendingSection60Roll;
        target.PendingSection50Roll = source.PendingSection50Roll;
        target.PendingSection30Roll = source.PendingSection30Roll;
        target.PendingSection20Roll = source.PendingSection20Roll;
        target.PendingSectionThreeRoll = source.PendingSectionThreeRoll;
        target.PendingSectionDrawBench = source.PendingSectionDrawBench;
        target.DeformedProcessCompleted = source.DeformedProcessCompleted;
        target.ProductionAttentionProcess = source.ProductionAttentionProcess;
        target.MaxBatchRemainingWorkDays = source.MaxBatchRemainingWorkDays;

        // Group 2
        target.IsUrging = source.IsUrging;
        target.IsBatchDelivery = source.IsBatchDelivery;
        target.IsPaused = source.IsPaused;
        target.IsForceCompleted = source.IsForceCompleted;
        target.AdjustmentRemark = source.AdjustmentRemark;
        target.ProductionFlowProperty = source.ProductionFlowProperty;

        // 刷新时间
        target.LastRefreshTime = source.LastRefreshTime;
    }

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
        var stage2Data = await (from b in _context.ProductionBatches.AsNoTracking()
                                where b.Status == BatchStatus.None || b.Status == BatchStatus.InProgress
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
        // 对齐成检计划看板活动档（待检验/检验中）：复用 GetKanbanAsync 判定（候选=InFinalInspection 批次，
        // 行=批次+成检类型，已入库脱离、筛除「完成检验待入库」），按批次去重聚合。
        // 重量口径=ProductionWeight（生产重量），与成检计划看板完全同源。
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

    /// <summary>
    /// 「错误疑问投料」明细：到料实投一致性 ∈ {2,3,4,5}（2 疑问-到料少投/3 疑问-到料超投/4 错误-无料已投/5 错误-无需投料）的全量工单行。
    /// 复用 WorkOrderExecutionSummaryDto 的 G3 计算属性（计划投料总重/现可投料总重/理论缺失总料重/到料实投一致性），
    /// G3 为内存计算列，故先投影原始字段 ToList 后内存筛选。
    /// </summary>
    public async Task<List<ErrorDoubtInputItemDto>> GetErrorDoubtInputItemsAsync()
    {
        var rows = await _context.Set<WorkOrderExecutionSummary>().AsNoTracking()
            .Select(e => new WorkOrderExecutionSummaryDto
            {
                WorkOrderId = e.WorkOrderId,
                WorkOrderNo = e.WorkOrderNo,
                SalesOrderNo = e.SalesOrderNo,
                PlantGrade = e.PlantGrade,
                Specification = e.Specification,
                TotalWeight = e.TotalWeight,
                ScheduleStage = e.ScheduleStage,
                InputWeight = e.InputWeight,
                CutoffArrivalDate = e.CutoffArrivalDate,
                // 用料计划及执行实况（G4~G8 计划/到货/出库/投料量，供 G3 计算属性）
                PiercingPlanWeight = e.PiercingPlanWeight,
                SemiPlanWeight = e.SemiPlanWeight,
                FinishPlanWeight = e.FinishPlanWeight,
                PiercingSubInWeight = e.PiercingSubInWeight,
                SemiInWeight = e.SemiInWeight,
                FinishInWeight = e.FinishInWeight,
            })
            .ToListAsync();

        // 只针对主号-关注（ScheduleStage）=2 原料锁定的工单（其余阶段 0/1/3/4 不显示）
        return rows
            .Where(x => x.ScheduleStage == 2 && x.PlanInputConsistency is 2 or 3 or 4 or 5)
            .Select(x => new ErrorDoubtInputItemDto
            {
                WorkOrderId = x.WorkOrderId,
                WorkOrderNo = x.WorkOrderNo,
                SalesOrderNo = x.SalesOrderNo,
                PlantGrade = x.PlantGrade,
                Specification = x.Specification,
                TotalWeight = x.TotalWeight,
                TotalPlanWeight = x.TotalPlanWeight,
                CutoffArrivalDate = x.CutoffArrivalDate,
                TotalAvailableWeight = x.TotalAvailableWeight,
                TotalMissingWeight = x.TotalMissingWeight,
                ActualInputWeight = x.ActualInputWeight,
                PlanInputConsistency = x.PlanInputConsistency,
            })
            .OrderBy(x => x.WorkOrderNo)
            .ToList();
    }

    /// <summary>
    /// 「错误-用料计划及其执行」聚合：主号-关注（ScheduleStage）=1 工单完成 / 3 生产执行 / 4 成品检验 三档，
    /// 分别统计「理论原料未至」（TotalMissingWeight &gt; 0，3% 门槛口径）与「工单到料未投」（PendingInputWeight &gt; 0）的工单数 + 累计重量。
    /// G3 计算列为内存列，先投影原始字段 ToList 后内存分组。
    /// </summary>
    public async Task<List<InProductionInspectionDoubtItemDto>> GetInProductionInspectionDoubtItemsAsync()
    {
        var tol = MaterialPlanToleranceProvider.InputConsistencyTolerance;
        var minW = MaterialPlanToleranceProvider.GapMinWeight;

        var rows = await _context.Set<WorkOrderExecutionSummary>().AsNoTracking()
            .Where(e => e.ScheduleStage == 1 || e.ScheduleStage == 3 || e.ScheduleStage == 4)
            .Select(e => new
            {
                e.ScheduleStage,
                // 理论原料未至（与 WorkOrderExecutionSummaryDto.TotalMissingWeight 同口径：缺口 > 计划×3% 或 > 200kg 才取值，否则 0）
                Missing = ((e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                           
                            - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                               ))
                        > (e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                           ) * tol)
                        || ((e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                               
                            - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                               )) > minW)
                        ? e.PiercingPlanWeight + e.SemiPlanWeight + e.FinishPlanWeight
                           
                            - (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                               )
                        : 0m,
                // 工单到料未投（与 WorkOrderService.PendingInputWeight 同口径：Max(0, 现可投料总重 − 工单投料量)）
                PendingInput = (e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                                - e.InputWeight)
                            > 0m
                        ? e.PiercingSubInWeight + e.SemiInWeight + e.FinishInWeight
                            - e.InputWeight
                        : 0m,
            })
            .ToListAsync();

        return rows
            .GroupBy(r => r.ScheduleStage)
            .OrderBy(g => g.Key == 3 ? 0 : g.Key == 4 ? 1 : 2) // 生产执行 → 成品检验 → 工单完成 展示顺序
            .Select(g => new InProductionInspectionDoubtItemDto
            {
                ScheduleStage = g.Key,
                MissingOrderCount = g.Count(r => r.Missing > 0),
                MissingWeight = g.Sum(r => r.Missing),
                PendingInputOrderCount = g.Count(r => r.PendingInput > 0),
                PendingInputWeight = g.Sum(r => r.PendingInput),
            })
            .ToList();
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
                    s.ReworkInputConsistency,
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
                    s.TotalRemainingWorkDays,
                    s.CapacityWorkDays,
                    s.DaysDiffFromDelivery,
                    s.MaxBatchRemainingWorkDays,
                    s.ReworkTheoreticalProduceQty,
                    s.ProcessInspectionDefectQty,
                    s.FinalInspectionDefectQty,
                    // 小数（含可空）
                    s.MinLength,
                    s.MaxLength,
                    s.TotalMeters,
                    s.TotalWeight,
                    s.MaterialPlanRate,
                    s.ProductionPlanRate,
                    s.PurchasePlanRate,
                    s.InputWeight,
                    s.TheoreticalOutputQty,
                    s.TheoreticalOutputWeight,
                    s.InputOutputRatio,
                    s.ValidInputWeight,
                    s.ValidOutputQty,
                    s.ValidOutputWeight,
                    s.FlowOutputRatio,
                    s.WarehousingTotalWeight,
                    s.ReworkTheoreticalProduceWeight,
                    s.PendingReworkOutputQty,
                    s.PendingReworkOutputWeight,
                    s.ReworkTheoreticalOutputQty,
                    s.ReworkTheoreticalOutputWeight,
                    s.ConvertedFinishedDefectQty,
                    s.ConvertedFinishedDefectWeight,
                    s.PiercingPlanWeight,
                    s.PiercingSubOutWeight,
                    s.PiercingSubInWeight,
                    s.PiercingSubPendingWeight,
                    s.SemiPlanWeight,
                    s.SemiOrderWeight,
                    s.SemiInWeight,
                    s.SemiPendingWeight,
                    s.FinishPlanWeight,
                    s.FinishOrderWeight,
                    s.FinishInWeight,
                    s.FinishPendingWeight,
                    // G4 用料计划及执行实况聚合列（2026-11-09 重构）所需字段
                    s.PiercingPendingOutWeight,
                    s.SemiPendingOutWeight,
                    s.FinishPendingOutWeight,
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
                    s.InventoryOutUnopenedWeight,
                    s.InventoryOutSelfUsedWeight,
                    s.SplitInputWeight,
                    // G4 估算列（2026-11-10）：支数口径 + 投料倍率
                    s.InventoryOutUnopenedQuantity,
                    s.InventoryOutSelfUsedQuantity,
                    s.SplitInputQuantity,
                    s.InputMultiple,
                    s.PendingSectionRoughTube,
                    s.PendingSectionWarehouseFix,
                    s.PendingSection60Roll,
                    s.PendingSection50Roll,
                    s.PendingSection30Roll,
                    s.PendingSection20Roll,
                    s.PendingSectionThreeRoll,
                    s.PendingSectionDrawBench,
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
                ["ProductionAttentionProcess"] = all
                    .Where(x => x.ProductionAttentionProcess != null)
                    .Select(x => x.ProductionAttentionProcess!)
                    .Distinct()
                    .OrderBy(x => x)
                    .ToList(),
                ["AdjustmentRemark"] = all.Where(x => x.AdjustmentRemark != null).Select(x => x.AdjustmentRemark!).Distinct().OrderBy(x => x).ToList(),
                ["ReworkInputConsistency"] = all.Where(x => x.ReworkInputConsistency != null).Select(x => x.ReworkInputConsistency!).Distinct().OrderBy(x => x).ToList(),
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
                ["EstimatedProcessCompletionDate"] = DistinctNullableDates(all.Select(x => x.EstimatedProcessCompletionDate)),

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
                ["TotalRemainingWorkDays"] = DistinctNullableInts(all.Select(x => x.TotalRemainingWorkDays)),
                ["CapacityWorkDays"] = DistinctNullableInts(all.Select(x => x.CapacityWorkDays)),
                ["DaysDiffFromDelivery"] = DistinctNullableInts(all.Select(x => x.DaysDiffFromDelivery)),
                ["MaxBatchRemainingWorkDays"] = DistinctNullableInts(all.Select(x => x.MaxBatchRemainingWorkDays)),
                ["ReworkTheoreticalProduceQty"] = DistinctNullableInts(all.Select(x => x.ReworkTheoreticalProduceQty)),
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
                ["InputWeight"] = DistinctDecimals(all.Select(x => x.InputWeight)),
                ["TheoreticalOutputQty"] = DistinctDecimals(all.Select(x => x.TheoreticalOutputQty)),
                ["TheoreticalOutputWeight"] = DistinctDecimals(all.Select(x => x.TheoreticalOutputWeight)),
                ["InputOutputRatio"] = DistinctDecimals(all.Select(x => x.InputOutputRatio)),
                ["ValidInputWeight"] = DistinctDecimals(all.Select(x => x.ValidInputWeight)),
                ["ValidOutputQty"] = DistinctDecimals(all.Select(x => x.ValidOutputQty)),
                ["ValidOutputWeight"] = DistinctDecimals(all.Select(x => x.ValidOutputWeight)),
                ["FlowOutputRatio"] = DistinctDecimals(all.Select(x => x.FlowOutputRatio)),
                ["WarehousingTotalWeight"] = DistinctDecimals(all.Select(x => x.WarehousingTotalWeight)),
                ["ReworkTheoreticalProduceWeight"] = DistinctNullableDecimals(all.Select(x => x.ReworkTheoreticalProduceWeight)),
                ["PendingReworkOutputQty"] = DistinctNullableDecimals(all.Select(x => x.PendingReworkOutputQty)),
                ["PendingReworkOutputWeight"] = DistinctNullableDecimals(all.Select(x => x.PendingReworkOutputWeight)),
                ["ReworkTheoreticalOutputQty"] = DistinctDecimals(all.Select(x => x.ReworkTheoreticalOutputQty)),
                ["ReworkTheoreticalOutputWeight"] = DistinctDecimals(all.Select(x => x.ReworkTheoreticalOutputWeight)),
                ["PiercingPlanWeight"] = DistinctDecimals(all.Select(x => x.PiercingPlanWeight)),
                ["PiercingSubOutWeight"] = DistinctDecimals(all.Select(x => x.PiercingSubOutWeight)),
                ["PiercingSubInWeight"] = DistinctDecimals(all.Select(x => x.PiercingSubInWeight)),
                ["PiercingSubPendingWeight"] = DistinctDecimals(all.Select(x => x.PiercingSubPendingWeight)),
                ["SemiPlanWeight"] = DistinctDecimals(all.Select(x => x.SemiPlanWeight)),
                ["SemiOrderWeight"] = DistinctDecimals(all.Select(x => x.SemiOrderWeight)),
                ["SemiInWeight"] = DistinctDecimals(all.Select(x => x.SemiInWeight)),
                ["SemiPendingWeight"] = DistinctDecimals(all.Select(x => x.SemiPendingWeight)),
                ["FinishPlanWeight"] = DistinctDecimals(all.Select(x => x.FinishPlanWeight)),
                ["FinishOrderWeight"] = DistinctDecimals(all.Select(x => x.FinishOrderWeight)),
                ["FinishInWeight"] = DistinctDecimals(all.Select(x => x.FinishInWeight)),
                ["FinishPendingWeight"] = DistinctDecimals(all.Select(x => x.FinishPendingWeight)),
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
                ["PendingSectionRoughTube"] = DistinctNullableDecimals(all.Select(x => x.PendingSectionRoughTube)),
                ["PendingSectionWarehouseFix"] = DistinctNullableDecimals(all.Select(x => x.PendingSectionWarehouseFix)),
                ["PendingSection60Roll"] = DistinctNullableDecimals(all.Select(x => x.PendingSection60Roll)),
                ["PendingSection50Roll"] = DistinctNullableDecimals(all.Select(x => x.PendingSection50Roll)),
                ["PendingSection30Roll"] = DistinctNullableDecimals(all.Select(x => x.PendingSection30Roll)),
                ["PendingSection20Roll"] = DistinctNullableDecimals(all.Select(x => x.PendingSection20Roll)),
                ["PendingSectionThreeRoll"] = DistinctNullableDecimals(all.Select(x => x.PendingSectionThreeRoll)),
                ["PendingSectionDrawBench"] = DistinctNullableDecimals(all.Select(x => x.PendingSectionDrawBench)),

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
                ["UnpurchasedWeight"] = DistinctDecimals(all.Select(x =>
                {
                    // 与 DTO 计算属性同口径：逐档 Max(0, 计划 − 已委外/已采购)，不门控、不降噪（2026-11-09 与待委外/待购量统一）
                    var piercing = x.PiercingPlanWeight - x.PiercingSubOutWeight;
                    var semi = x.SemiPlanWeight - x.SemiOrderWeight;
                    var finish = x.FinishPlanWeight - x.FinishOrderWeight;
                    return (piercing > 0m ? piercing : 0m)
                         + (semi > 0m ? semi : 0m)
                         + (finish > 0m ? finish : 0m);
                })),

                // ===== G4「用料计划及执行实况」聚合列（2026-11-09 重构） =====
                ["PlanTotalWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight)),
                ["PlanOrderedWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingSubOutWeight + x.SemiOrderWeight + x.FinishOrderWeight)),
                ["ArrivedTotalWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight)),
                ["OrderedPendingWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingSubPendingWeight + x.SemiPendingWeight + x.FinishPendingWeight)),
                ["ArrivedPendingOutWeight"] = DistinctDecimals(all.Select(x =>
                    x.PiercingPendingOutWeight + x.SemiPendingOutWeight + x.FinishPendingOutWeight)),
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
                    // 未购量（逐档 Max(0, 计划−已下单)，不门控）+ 已购未到 + 到料未出库 + 到料出库未开卡 + 其它投料库料未开卡
                    var piercing = x.PiercingPlanWeight - x.PiercingSubOutWeight;
                    var semi = x.SemiPlanWeight - x.SemiOrderWeight;
                    var finish = x.FinishPlanWeight - x.FinishOrderWeight;
                    var unpurchased = (piercing > 0m ? piercing : 0m)
                        + (semi > 0m ? semi : 0m)
                        + (finish > 0m ? finish : 0m);
                    return unpurchased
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
                        x.TotalQuantity, x.InputMultiple,
                        x.InventoryOutSelfUsedQuantity, x.SplitInputQuantity, x.InventoryOutUnopenedQuantity,
                        x.TotalWeight, x.InventoryOutSelfUsedWeight, x.SplitInputWeight, x.InventoryOutUnopenedWeight)))),
                ["DivertedInputRate"] = DistinctDecimals(all.Select(x =>
                    MaterialPlanEstimateHelper.RoundRate(MaterialPlanEstimateHelper.ComputeDivertedInputRate(
                        x.ProductionPlanRate, x.PurchasePlanRate,
                        x.PiercingPlanWeight + x.SemiPlanWeight, x.FinishPlanWeight,
                        x.PiercingOutOtherUnopenedWeight + x.PiercingOutOtherUsedWeight
                            + x.SemiOutOtherUnopenedWeight + x.SemiOutOtherUsedWeight,
                        x.FinishOutOtherUnopenedWeight + x.FinishOutOtherUsedWeight)))),
                ["EstimatedInputRatio"] = DistinctDecimals(all.Select(x =>
                    MaterialPlanEstimateHelper.RoundRate(MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(
                        x.MaterialPlanRate,
                        MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
                            x.LengthStatus.IsFixedFamily(),
                            x.TotalQuantity, x.InputMultiple,
                            x.InventoryOutSelfUsedQuantity, x.SplitInputQuantity, x.InventoryOutUnopenedQuantity,
                            x.TotalWeight, x.InventoryOutSelfUsedWeight, x.SplitInputWeight, x.InventoryOutUnopenedWeight),
                        MaterialPlanEstimateHelper.ComputeDivertedInputRate(
                            x.ProductionPlanRate, x.PurchasePlanRate,
                            x.PiercingPlanWeight + x.SemiPlanWeight, x.FinishPlanWeight,
                            x.PiercingOutOtherUnopenedWeight + x.PiercingOutOtherUsedWeight
                                + x.SemiOutOtherUnopenedWeight + x.SemiOutOtherUsedWeight,
                            x.FinishOutOtherUnopenedWeight + x.FinishOutOtherUsedWeight))))),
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

    /// <summary>未购量 = 三档「计划−已委外/已采购」缺口之和（圆棒穿孔 + 荒管采购 + 成品采购）；
    /// 逐档取 <c>Max(0, 缺口)</c>，**不门控、不降噪**（2026-11-09 与待委外/待购量三明细列统一口径，与 DTO 计算属性同口径）。
    /// ⚠️ 不能用 Math.Max —— EF Core 无法翻译 System.Math.Max（SQL 排序/筛选会 500），必须写成 SQL 可翻译的内联三元。</summary>
    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G3UnpurchasedWeightExpr =
        x => (x.PiercingPlanWeight - x.PiercingSubOutWeight > 0m
                ? x.PiercingPlanWeight - x.PiercingSubOutWeight : 0m)
            + (x.SemiPlanWeight - x.SemiOrderWeight > 0m
                ? x.SemiPlanWeight - x.SemiOrderWeight : 0m)
            + (x.FinishPlanWeight - x.FinishOrderWeight > 0m
                ? x.FinishPlanWeight - x.FinishOrderWeight : 0m);

    // ====== G4「用料计划及执行实况」聚合列排序表达式（2026-11-09 重构，与 DTO 计算属性同口径） ======
    // ⚠️ 2026-11-10 公式实体已抽到共享类 MaterialPlanExecutionExpressions（工单用料页 9 列共用同一口径）。
    //    此处仅保留字段别名，内部引用零改动；改公式请改共享类，勿在此重定义。

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4PlanTotalWeightExpr =
        MaterialPlanExecutionExpressions.PlanTotalWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4PlanOrderedWeightExpr =
        MaterialPlanExecutionExpressions.PlanOrderedWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4ArrivedTotalWeightExpr =
        MaterialPlanExecutionExpressions.ArrivedTotalWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4OrderedPendingWeightExpr =
        MaterialPlanExecutionExpressions.OrderedPendingWeight;

    private static readonly System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, decimal>> G4ArrivedPendingOutWeightExpr =
        MaterialPlanExecutionExpressions.ArrivedPendingOutWeight;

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
    /// 到料实投一致性：0=一致 1=待投 2=疑问-到料少投 3=疑问-到料超投 4=错误-无料已投 5=错误-无需投料 6=略（与 DTO 计算属性一致）
    /// 阶段门控（最外层）：工单关注=生产执行(3)/成品检验(4)/工单完成(1) 已过投料期 → 理论缺失总料重(计划-现可) &gt; 计划投料总重×3% **或** &gt; 200kg（GapMinWeight）→ 5 错误-无需投料（缺口显著=计划严重未落实需修正）；其余（两个忽略条件均在容差内）→ 6 略
    /// 否则走原有五态（实际已投料量 vs 现可投料总重，现可=到货量口径）：
    /// 错误(4)：已投&gt;0 且 现可=0（无到料却投料）；疑问-到料超投(3)：已投&gt;现可×1.03；
    /// 投料滞后（已投&lt;现可×0.97）按下料到位时点细分：截止到料日=今天→1（操作时间差）；早于今天→2（需投未投）；
    /// 晚于今天或空→0（料未到位，投料滞后正常）；一致(0)：已投≈现可（±3% 内）或双零
    /// </summary>
    private static System.Linq.Expressions.Expression<Func<WorkOrderExecutionSummary, int>> BuildPlanInputConsistencyExpr()
    {
        // 局部变量捕获 MaterialPlanToleranceProvider 当前快照值：EF 参数化翻译，改配置表保存即生效（表达式每次构建取当前容差）
        var tol = MaterialPlanToleranceProvider.InputConsistencyTolerance;
        var minW = MaterialPlanToleranceProvider.GapMinWeight;
        var upper = MaterialPlanToleranceProvider.InputConsistencyUpper;
        var lower = MaterialPlanToleranceProvider.InputConsistencyLower;
        return x => (x.ScheduleStage == 1 || x.ScheduleStage == 3 || x.ScheduleStage == 4)
            ? (((x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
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
                ? 5 : 6)
            : x.InputWeight > 0 && (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                   ) <= 0
                ? 4
                : (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                   ) <= 0
                    ? 0
                    : x.InputWeight > (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                       ) * upper
                        ? 3
                        : x.InputWeight < (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                           ) * lower
                            ? (x.CutoffArrivalDate == null
                                ? 0
                                : x.CutoffArrivalDate.Value.Date < DateTime.Today
                                    ? 2
                                    : x.CutoffArrivalDate.Value.Date == DateTime.Today
                                        ? 1
                                        : 0)
                            : 0;
    }

    /// <summary>
    /// G3 计算列筛选：计划投料总重/现可投料总重/理论缺失总料重（decimal）与到料实投一致性（int 5 档 0一致/1待投/2疑问-到料少投/3疑问-到料超投/4错误-无料已投）。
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
                    // 与 DTO 计算属性同口径：逐档 Max(0, 计划 − 已委外/已采购)，不门控、不降噪（2026-11-09 与待委外/待购量统一）
                    // ⚠️ 不能用 Math.Max —— EF Core 无法翻译，SQL 筛选会 500，必须写成内联三元
                    query = query.Where(x => vals.Contains(
                        (x.PiercingPlanWeight - x.PiercingSubOutWeight > 0m
                            ? x.PiercingPlanWeight - x.PiercingSubOutWeight : 0m)
                        + (x.SemiPlanWeight - x.SemiOrderWeight > 0m
                            ? x.SemiPlanWeight - x.SemiOrderWeight : 0m)
                        + (x.FinishPlanWeight - x.FinishOrderWeight > 0m
                            ? x.FinishPlanWeight - x.FinishOrderWeight : 0m)));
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
                    // 与 DTO 计算属性同口径：未购量逐档 Max(0, 计划 − 已下单)（不门控）后再加其余四项
                    query = query.Where(x => vals.Contains(
                        (x.PiercingPlanWeight - x.PiercingSubOutWeight > 0m
                            ? x.PiercingPlanWeight - x.PiercingSubOutWeight : 0m)
                        + (x.SemiPlanWeight - x.SemiOrderWeight > 0m
                            ? x.SemiPlanWeight - x.SemiOrderWeight : 0m)
                        + (x.FinishPlanWeight - x.FinishOrderWeight > 0m
                            ? x.FinishPlanWeight - x.FinishOrderWeight : 0m)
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
                    // 捕获 Provider 当前容差：与排序表达式/DTO 计算属性同值，改配置表保存即生效（每次查询取当前快照）
                    var tol = MaterialPlanToleranceProvider.InputConsistencyTolerance;
                    var minW = MaterialPlanToleranceProvider.GapMinWeight;
                    var upper = MaterialPlanToleranceProvider.InputConsistencyUpper;
                    var lower = MaterialPlanToleranceProvider.InputConsistencyLower;
                    query = query.Where(x => vals.Contains(
                        (x.ScheduleStage == 1 || x.ScheduleStage == 3 || x.ScheduleStage == 4)
                            ? (((x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight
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
                                ? 5 : 6)
                            : x.InputWeight > 0 && (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                                   ) <= 0
                                ? 4
                                : (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                                   ) <= 0
                                    ? 0
                                    : x.InputWeight > (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                                       ) * upper
                                        ? 3
                                        : x.InputWeight < (x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight
                                           ) * lower
                                            ? (x.CutoffArrivalDate == null
                                                ? 0
                                                : x.CutoffArrivalDate.Value.Date < DateTime.Today
                                                    ? 2
                                                    : x.CutoffArrivalDate.Value.Date == DateTime.Today
                                                        ? 1
                                                        : 0)
                                            : 0));
                    break;
                }
            }
        }

        return query;
    }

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

            // G14
            ("reworktheoreticalproduceqty", false) => query.OrderBy(x => x.ReworkTheoreticalProduceQty),
            ("reworktheoreticalproduceqty", true) => query.OrderByDescending(x => x.ReworkTheoreticalProduceQty),
            ("reworktheoreticalproduceweight", false) => query.OrderBy(x => x.ReworkTheoreticalProduceWeight),
            ("reworktheoreticalproduceweight", true) => query.OrderByDescending(x => x.ReworkTheoreticalProduceWeight),
            ("pendingreworkoutputqty", false) => query.OrderBy(x => x.PendingReworkOutputQty),
            ("pendingreworkoutputqty", true) => query.OrderByDescending(x => x.PendingReworkOutputQty),
            ("pendingreworkoutputweight", false) => query.OrderBy(x => x.PendingReworkOutputWeight),
            ("pendingreworkoutputweight", true) => query.OrderByDescending(x => x.PendingReworkOutputWeight),
            ("reworkstatus", false) => query.OrderBy(x => x.ReworkStatus),
            ("reworkstatus", true) => query.OrderByDescending(x => x.ReworkStatus),
            ("reworkinputconsistency", false) => query.OrderBy(x => x.ReworkInputConsistency),
            ("reworkinputconsistency", true) => query.OrderByDescending(x => x.ReworkInputConsistency),
            ("reworktheoreticaloutputqty", false) => query.OrderBy(x => x.ReworkTheoreticalOutputQty),
            ("reworktheoreticaloutputqty", true) => query.OrderByDescending(x => x.ReworkTheoreticalOutputQty),
            ("reworktheoreticaloutputweight", false) => query.OrderBy(x => x.ReworkTheoreticalOutputWeight),
            ("reworktheoreticaloutputweight", true) => query.OrderByDescending(x => x.ReworkTheoreticalOutputWeight),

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

            // G17
            ("pendingsectionroughtube", false) => query.OrderBy(x => x.PendingSectionRoughTube),
            ("pendingsectionroughtube", true) => query.OrderByDescending(x => x.PendingSectionRoughTube),
            ("pendingsectionwarehousefix", false) => query.OrderBy(x => x.PendingSectionWarehouseFix),
            ("pendingsectionwarehousefix", true) => query.OrderByDescending(x => x.PendingSectionWarehouseFix),
            ("pendingsection60roll", false) => query.OrderBy(x => x.PendingSection60Roll),
            ("pendingsection60roll", true) => query.OrderByDescending(x => x.PendingSection60Roll),
            ("pendingsection50roll", false) => query.OrderBy(x => x.PendingSection50Roll),
            ("pendingsection50roll", true) => query.OrderByDescending(x => x.PendingSection50Roll),
            ("pendingsection30roll", false) => query.OrderBy(x => x.PendingSection30Roll),
            ("pendingsection30roll", true) => query.OrderByDescending(x => x.PendingSection30Roll),
            ("pendingsection20roll", false) => query.OrderBy(x => x.PendingSection20Roll),
            ("pendingsection20roll", true) => query.OrderByDescending(x => x.PendingSection20Roll),
            ("pendingsectionthreeroll", false) => query.OrderBy(x => x.PendingSectionThreeRoll),
            ("pendingsectionthreeroll", true) => query.OrderByDescending(x => x.PendingSectionThreeRoll),
            ("pendingsectiondrawbench", false) => query.OrderBy(x => x.PendingSectionDrawBench),
            ("pendingsectiondrawbench", true) => query.OrderByDescending(x => x.PendingSectionDrawBench),
            ("deformedprocesscompleted", false) => query.OrderBy(x => x.DeformedProcessCompleted),
            ("deformedprocesscompleted", true) => query.OrderByDescending(x => x.DeformedProcessCompleted),
            ("productionattentionprocess", false) => query.OrderBy(x => x.ProductionAttentionProcess ?? ""),
            ("productionattentionprocess", true) => query.OrderByDescending(x => x.ProductionAttentionProcess ?? ""),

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
            ("arrivedtotalweight", false) => query.OrderBy(G4ArrivedTotalWeightExpr),
            ("arrivedtotalweight", true) => query.OrderByDescending(G4ArrivedTotalWeightExpr),
            ("orderedpendingweight", false) => query.OrderBy(G4OrderedPendingWeightExpr),
            ("orderedpendingweight", true) => query.OrderByDescending(G4OrderedPendingWeightExpr),
            ("arrivedpendingoutweight", false) => query.OrderBy(G4ArrivedPendingOutWeightExpr),
            ("arrivedpendingoutweight", true) => query.OrderByDescending(G4ArrivedPendingOutWeightExpr),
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
