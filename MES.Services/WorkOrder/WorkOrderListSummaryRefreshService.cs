using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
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
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Configuration;
using MES.Data.Entities.WorkOrder;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;

namespace MES.Services.WorkOrder;

/// <summary>
/// 用料计划总览读模型刷新服务
/// 在用料计划 CRUD 完成后被调用，按 SalesOrderNo 刷新 WorkOrderListSummary 所有相关行
/// </summary>
public class WorkOrderListSummaryRefreshService : IWorkOrderListSummaryRefreshService
{
    private readonly AppDbContext _context;
    private readonly ILogger<WorkOrderListSummaryRefreshService> _logger;
    private readonly IConfigParameterService _configService;
    private readonly IProcessCycleDefaultService _processCycleDefaultService;
    private readonly IDailyOutputEstimateService _dailyOutputService;
    private readonly Dictionary<string, Dictionary<string, decimal>> _configMaps = new();

    public WorkOrderListSummaryRefreshService(
        AppDbContext context,
        ILogger<WorkOrderListSummaryRefreshService> logger,
        IConfigParameterService configService,
        IProcessCycleDefaultService processCycleDefaultService,
        IDailyOutputEstimateService dailyOutputService)
    {
        _context = context;
        _logger = logger;
        _configService = configService;
        _processCycleDefaultService = processCycleDefaultService;
        _dailyOutputService = dailyOutputService;
    }

    public async Task RefreshAllAsync()
    {
        // 全量订单号 = 工单涉及的所有 SalesOrderNo ∪ 读模型中残留的 SalesOrderNo（清理孤儿行）
        var orderNos = await _context.WorkOrders
            .AsNoTracking()
            .Where(w => !string.IsNullOrEmpty(w.SalesOrderNo))
            .Select(w => w.SalesOrderNo!)
            .Distinct()
            .ToListAsync();

        var residualNos = await _context.Set<WorkOrderListSummary>()
            .AsNoTracking()
            .Select(s => s.SalesOrderNo)
            .ToListAsync();

        var allNos = orderNos
            .Concat(residualNos)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        _logger.LogInformation("开始全量刷新用料计划总览读模型，订单数={Count}", allNos.Count);

        var success = 0;
        foreach (var no in allNos)
        {
            try
            {
                await RefreshBySalesOrderAsync(no);
                success++;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "全量刷新用料计划总览失败: SalesOrderNo={SalesOrderNo}", no);
            }
        }

        _logger.LogInformation("全量刷新用料计划总览完成，共 {Total} 单，成功 {Success} 单", allNos.Count, success);
    }

    public async Task RefreshBySalesOrderAsync(string salesOrderNo)
    {
        if (string.IsNullOrWhiteSpace(salesOrderNo))
        {
            _logger.LogWarning("RefreshBySalesOrderAsync 收到空的 salesOrderNo，跳过");
            return;
        }

        try
        {
            _logger.LogInformation("开始刷新读模型: SalesOrderNo={SalesOrderNo}", salesOrderNo);

            // 1. 加载指定订单号的所有工单
            var workOrders = await _context.WorkOrders
                .AsNoTracking()
                .Where(wo => wo.SalesOrderNo == salesOrderNo)
                .ToListAsync();

            if (workOrders.Count == 0)
            {
                _logger.LogInformation("SalesOrderNo={SalesOrderNo} 没有工单，清除已有读模型行", salesOrderNo);
                var existing = await _context.Set<WorkOrderListSummary>()
                    .Where(s => s.SalesOrderNo == salesOrderNo)
                    .ToListAsync();
                _context.Set<WorkOrderListSummary>().RemoveRange(existing);
                await _context.SaveChangesAsync();
                return;
            }

            var workOrderIds = workOrders.Select(wo => wo.Id).ToHashSet();

            // 2. 加载所有 3 种计划（荒管采购 / 成品采购 / 圆棒穿孔）
            var allSemiPlans = await _context.PurchaseSemiPlans
                .Where(p => workOrderIds.Contains(p.WorkOrderId))
                .ToListAsync();

            var allFinishPlans = await _context.PurchaseFinishedPlans
                .Where(p => workOrderIds.Contains(p.WorkOrderId))
                .ToListAsync();

            var allPiercingPlans = await _context.RoundBarPiercingPlans
                .Where(p => workOrderIds.Contains(p.WorkOrderId))
                .ToListAsync();

            // 3. 从 SalesOrder 取 Salesman/CustomerShortName
            var customerFields = await GetCustomerFieldsAsync(salesOrderNo);

            // 4. 计算按工单的计划聚合（重量/支数/日期）
            var semiWeightByWo = allSemiPlans.GroupBy(p => p.WorkOrderId).ToDictionary(g => g.Key, g => g.Sum(p => p.RequiredWeight));
            var semiPiecesByWo = allSemiPlans.GroupBy(p => p.WorkOrderId).ToDictionary(g => g.Key, g => g.Sum(p => (p.RequiredPieces ?? 0) * p.InputMultiple));

            var finishWeightByWo = allFinishPlans.GroupBy(p => p.WorkOrderId).ToDictionary(g => g.Key, g => g.Sum(p => p.RequiredWeight));
            var finishPiecesByWo = allFinishPlans.GroupBy(p => p.WorkOrderId).ToDictionary(g => g.Key, g => g.Sum(p => p.RequiredPiece ?? 0));

            var piercingWeightByWo = allPiercingPlans.GroupBy(p => p.WorkOrderId).ToDictionary(g => g.Key, g => g.Sum(p => p.RequiredWeight));
            var piercingPiecesByWo = allPiercingPlans.GroupBy(p => p.WorkOrderId).ToDictionary(g => g.Key, g => g.Sum(p => (p.RequiredPieces ?? 0) * p.InputMultiple));

            // 最新计划日期
            var latestDateByWo = new Dictionary<int, DateTime>();
            void MergeMaxDate(IEnumerable<IGrouping<int, DateTime>> groups)
            {
                foreach (var g in groups)
                {
                    var max = g.Max();
                    if (latestDateByWo.TryGetValue(g.Key, out var existing))
                    { if (max > existing) latestDateByWo[g.Key] = max; }
                    else { latestDateByWo[g.Key] = max; }
                }
            }
            MergeMaxDate(allSemiPlans.GroupBy(p => p.WorkOrderId, p => p.PlanDate));
            MergeMaxDate(allFinishPlans.GroupBy(p => p.WorkOrderId, p => p.PlanDate));
            MergeMaxDate(allPiercingPlans.GroupBy(p => p.WorkOrderId, p => p.PlanDate));

            // 最新要求到货日
            var latestRequiredDateByWo = new Dictionary<int, DateTime>();
            void MergeMaxRequiredDate(IEnumerable<IGrouping<int, DateTime?>> groups)
            {
                foreach (var g in groups)
                {
                    var nonNull = g.Where(d => d.HasValue).Select(d => d.GetValueOrDefault()).ToList();
                    if (nonNull.Count == 0) continue;
                    var max = nonNull.Max();
                    if (latestRequiredDateByWo.TryGetValue(g.Key, out var existing))
                    { if (max > existing) latestRequiredDateByWo[g.Key] = max; }
                    else { latestRequiredDateByWo[g.Key] = max; }
                }
            }
            MergeMaxRequiredDate(allSemiPlans.GroupBy(p => p.WorkOrderId, p => (DateTime?)p.RequiredDate));
            MergeMaxRequiredDate(allFinishPlans.GroupBy(p => p.WorkOrderId, p => (DateTime?)p.RequiredDate));
            MergeMaxRequiredDate(allPiercingPlans.GroupBy(p => p.WorkOrderId, p => (DateTime?)p.RequiredDate));

            // 配置阈值（用料计划状态：工单级求和式，满足下限含损耗折算 + 满足上限）
            var (fixedSatisfied, nonFixedSatisfied, fixedPartial, nonFixedPartial, finishedPurchasePartial,
                smallBatchMaxQty, smallBatchSatisfiedRate) = await LoadConfigThresholdsAsync();

            var semiByWo = allSemiPlans.GroupBy(p => p.WorkOrderId).ToDictionary(g => g.Key, g => g.ToList());
            var finishByWo = allFinishPlans.GroupBy(p => p.WorkOrderId).ToDictionary(g => g.Key, g => g.ToList());
            var piercingByWo = allPiercingPlans.GroupBy(p => p.WorkOrderId).ToDictionary(g => g.Key, g => g.ToList());
            var woById = workOrders.ToDictionary(wo => wo.Id);

            // 5. 构建每个工单的 Summary 行
            var now = DateTimeOffset.Now;
            var currentUser = "system";
            var summaryRows = new List<WorkOrderListSummary>();

            foreach (var wo in workOrders)
            {
                var semi = semiByWo.TryGetValue(wo.Id, out var s) ? s : new List<PurchaseSemiPlan>();
                var finish = finishByWo.TryGetValue(wo.Id, out var f) ? f : new List<PurchaseFinishedPlan>();
                var pierce = piercingByWo.TryGetValue(wo.Id, out var p) ? p : new List<RoundBarPiercingPlan>();

                // 计算工单级满足率/状态
                var (rate, status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semi, finish, pierce,
                    fixedSatisfied, nonFixedSatisfied, fixedPartial, nonFixedPartial, finishedPurchasePartial,
                    smallBatchMaxQty, smallBatchSatisfiedRate);

                // 计算 MaxStandardCycle
                var allCycles = semi.Select(ps => ps.StandardCycle)
                    .Concat(finish.Select(pf => pf.StandardCycle))
                    .Concat(pierce.Select(rp => rp.StandardCycle))
                    .Where(c => c > 0);

                var maxCycle = allCycles.Any() ? allCycles.Max() : 0;

                // 用料占比文本（库存使用/库料改制已改为纯查询，不计入用料占比）
                var proportionText = BuildProportionText(wo, semi, finish, pierce);

                var row = new WorkOrderListSummary
                {
                    WorkOrderId = wo.Id,
                    WorkOrderNo = wo.WorkOrderNo,
                    SalesOrderNo = wo.SalesOrderNo,
                    OrderItemIds = wo.OrderItemIds,
                    CombinedItemNos = wo.CombinedItemNos,
                    SignDate = wo.SignDate,
                    Salesman = customerFields.salesman ?? wo.Salesman,
                    CustomerShortName = customerFields.customerShortName ?? wo.CustomerShortName,
                    DeliveryDate = wo.DeliveryDate,
                    DelayPenalty = wo.DelayPenalty,
                    SettlementMethod = wo.SettlementMethod.ToString(),
                    MaterialName = wo.PipeManufacturingType.ToString(),
                    StandardCode = wo.StandardCode,
                    DeliveryState = wo.DeliveryState.ToString(),
                    PlantGrade = wo.PlantGrade,
                    Specification = wo.Specification,
                    OuterDiameterNegative = wo.OuterDiameterNegative,
                    OuterDiameterPositive = wo.OuterDiameterPositive,
                    WallThicknessNegative = wo.WallThicknessNegative,
                    WallThicknessPositive = wo.WallThicknessPositive,
                    LengthStatus = wo.LengthStatus.ToString(),
                    MinLength = wo.MinLength,
                    MaxLength = wo.MaxLength,
                    TotalQuantity = wo.TotalQuantity,
                    TotalMeters = wo.TotalMeters,
                    TotalWeight = wo.TotalWeight,
                    TotalItemCount = wo.TotalItemCount,
                    ItemDetails = wo.ItemDetails,
                    TechnicalRequirements = wo.TechnicalRequirements.ToString(),
                    Status = (int)wo.Status,
                    CreatedTime = wo.CreatedTime,
                    // 预计算计划聚合
                    LatestPlanDate = latestDateByWo.TryGetValue(wo.Id, out var ld) ? ld : null,
                    MaterialPlanRate = rate,
                    MaterialPlanStatus = status,
                    SemiPlanTotalWeight = semiWeightByWo.TryGetValue(wo.Id, out var sw) ? sw : null,
                    SemiPlanTotalPieces = semiPiecesByWo.TryGetValue(wo.Id, out var sp) ? sp : null,
                    FinishedPlanTotalWeight = finishWeightByWo.TryGetValue(wo.Id, out var fw) ? fw : null,
                    FinishedPlanTotalPieces = finishPiecesByWo.TryGetValue(wo.Id, out var fp) ? fp : null,
                    PiercingPlanTotalWeight = piercingWeightByWo.TryGetValue(wo.Id, out var pw) ? pw : null,
                    PiercingPlanTotalPieces = piercingPiecesByWo.TryGetValue(wo.Id, out var pp) ? pp : null,
                    MaxStandardCycle = maxCycle,
                    MaterialPlanProportion = proportionText,
                    LatestRequiredDate = latestRequiredDateByWo.TryGetValue(wo.Id, out var rd) ? rd : null,
                    LastRefreshTime = DateTime.Now
                };

                summaryRows.Add(row);
            }

            // 6.5 计算工单级字段：最大工艺周期、理论工量、理论截止投料日
            // 先加载已完成批次的有效产出（产能工量扣减 = 总重 - 成品采购 - 已完成批次有效产出）
            var workOrderNos = workOrders.Select(wo => wo.WorkOrderNo).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var batches = await _context.ProductionBatches
                .AsNoTracking()
                .Include(b => b.ProcessGroups)
                .Where(b => workOrderNos.Contains(b.WorkOrderNo))
                .ToListAsync();
            // 加载执行读模型的排程档位：工单完成（ScheduleStage=1，入库完结/强制完成）时产能工量置 0，与执行表一致
            var executionRows = await _context.WorkOrderExecutionSummaries
                .AsNoTracking()
                .Where(s => workOrderNos.Contains(s.WorkOrderNo))
                .ToListAsync();
            var scheduleStageByWoNo = executionRows
                .GroupBy(s => s.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Min(s => s.ScheduleStage), StringComparer.OrdinalIgnoreCase);
            var groupDiscountRate = await GetConfigAsync("ProcessingDiscount", "GroupDiscountRate", 0.025m);
            var completedOutputByWoNo = batches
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

            await ComputeWorkOrderLevelFieldsAsync(summaryRows, completedOutputByWoNo, scheduleStageByWoNo);

            // 7. 全量刷新：删除该订单的所有已有行，重新插入（避免 SetValues 修改主键的 EF Core 异常）
            var existingRows = await _context.Set<WorkOrderListSummary>()
                .Where(s => s.SalesOrderNo == salesOrderNo)
                .ToListAsync();

            _context.Set<WorkOrderListSummary>().RemoveRange(existingRows);

            foreach (var row in summaryRows)
            {
                row.UpdatedTime = now;
                row.UpdatedBy = currentUser;
                row.CreatedBy = currentUser;
                row.CreatedTime = now;
                _context.Set<WorkOrderListSummary>().Add(row);
            }

            await _context.SaveChangesAsync();

            _logger.LogInformation("读模型刷新完成: SalesOrderNo={SalesOrderNo}, 工单数={Count}",
                salesOrderNo, summaryRows.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "读模型刷新失败: SalesOrderNo={SalesOrderNo}", salesOrderNo);
            // 不抛异常，避免影响调用方的计划保存
        }
    }

    private async Task<(string? salesman, string? customerShortName)> GetCustomerFieldsAsync(string salesOrderNo)
    {
        var salesOrder = await _context.SalesOrders
            .AsNoTracking()
            .FirstOrDefaultAsync(so => so.OrderNumber == salesOrderNo);

        return (salesOrder?.Salesman, salesOrder?.CustomerShortName);
    }

    /// <summary>
    /// 加载用料计划状态阈值（满足下限=损耗折算线，生产侧计划量按 100/下限 折回；上限=超量分界）
    /// </summary>
    private async Task<(decimal fixedSatisfied, decimal nonFixedSatisfied, decimal fixedPartial, decimal nonFixedPartial,
        decimal finishedPurchasePartial, decimal smallBatchMaxQty, decimal smallBatchSatisfiedRate)> LoadConfigThresholdsAsync()
    {
        var fs = await GetConfigAsync("MaterialPlanStatus", "FixedSatisfied", 110m);
        var ns = await GetConfigAsync("MaterialPlanStatus", "NonFixedSatisfied", 120m);
        var fp = await GetConfigAsync("MaterialPlanStatus", "FixedPartial", 102m);
        var np = await GetConfigAsync("MaterialPlanStatus", "NonFixedPartial", 105m);
        // 外购成品不经生产、无损耗 → 下限默认 100%（可配）
        var fpp = await GetConfigAsync("MaterialPlanStatus", "FinishedPurchasePartial", 100m);
        // 小批量（仅定尺按支数）：支数 ≤ 阈值时不套损耗折算
        var sbq = await GetConfigAsync("MaterialPlanStatus", "SmallBatchMaxQty", 20m);
        var sbr = await GetConfigAsync("MaterialPlanStatus", "SmallBatchSatisfiedRate", 100m);
        return (fs, ns, fp, np, fpp, sbq, sbr);
    }

    private async Task<decimal> GetConfigAsync(string category, string key, decimal defaultValue)
    {
        if (!_configMaps.TryGetValue(category, out var map))
        {
            map = await _configService.GetConfigMapAsync(category);
            _configMaps[category] = map;
        }
        return map.TryGetValue(key, out var val) ? val : defaultValue;
    }

    private static string? BuildProportionText(
        WoEntity wo,
        List<PurchaseSemiPlan> semiPlans,
        List<PurchaseFinishedPlan> finishPlans,
        List<RoundBarPiercingPlan> piercingPlans)
    {
        var isFixed = wo.LengthStatus.IsFixedFamily();
        var parts = new List<string>();

        if (isFixed)
        {
            var totalQty = wo.TotalQuantity;
            if (totalQty <= 0) return null;

            var piercingPieces = (int)piercingPlans.Sum(p => (p.RequiredPieces ?? 0) * p.InputMultiple);
            if (piercingPieces > 0)
                parts.Add($"穿{piercingPieces / (decimal)totalQty * 100:F0}%");

            var semiPieces = (int)semiPlans.Sum(p => (p.RequiredPieces ?? 0) * p.InputMultiple);
            if (semiPieces > 0)
                parts.Add($"荒{semiPieces / (decimal)totalQty * 100:F0}%");

            var finishPieces = finishPlans.Sum(p => p.RequiredPiece ?? 0);
            if (finishPieces > 0)
                parts.Add($"成{finishPieces / (decimal)totalQty * 100:F0}%");
        }
        else
        {
            var totalWt = wo.TotalWeight;
            if (totalWt <= 0) return null;

            var piercingWt = piercingPlans.Sum(p => p.RequiredWeight);
            if (piercingWt > 0)
                parts.Add($"穿{piercingWt / totalWt * 100:F0}%");

            var semiWt = semiPlans.Sum(p => p.RequiredWeight);
            if (semiWt > 0)
                parts.Add($"荒{semiWt / totalWt * 100:F0}%");

            var finishWt = finishPlans.Sum(p => p.RequiredWeight);
            if (finishWt > 0)
                parts.Add($"成{finishWt / totalWt * 100:F0}%");
        }

        return parts.Any() ? string.Join(" ", parts) : null;
    }

    /// <summary>
    /// 计算工单级字段：最大工艺周期、理论工量、理论截止投料日
    /// （原主号级聚合已取消，改按工单号独立计算）
    /// </summary>
    private async Task ComputeWorkOrderLevelFieldsAsync(
        List<WorkOrderListSummary> rows,
        Dictionary<string, decimal> completedOutputByWoNo,
        Dictionary<string, int> scheduleStageByWoNo)
    {
        // 加载默认工艺周期配置（「周期-默认天数」）
        var defaultProcessCycle = (await _processCycleDefaultService.GetAsync()).DefaultProcessCycle;

        // 加载日产估算配置
        var dailyEstimates = await _dailyOutputService.GetAllAsync();

        foreach (var row in rows)
        {
            // === 1. 最大工艺周期 ===
            // 用料状态="满足"或"超量"时取本工单 MaxStandardCycle，否则用默认值 22 天
            var isSatisfied = row.MaterialPlanStatus == (int)MaterialPlanStatus.Satisfied
                           || row.MaterialPlanStatus == (int)MaterialPlanStatus.Excess;

            int maxCycle;
            if (isSatisfied)
            {
                maxCycle = row.MaxStandardCycle;
                if (maxCycle == 0)
                    maxCycle = defaultProcessCycle;
            }
            else
            {
                maxCycle = defaultProcessCycle; // 未满足时使用默认工艺周期
            }

            // === 2. 产能工量 = Ceiling((工单总重量 - 成品采购重量 - 已完成批次有效产出) / 日产估算) ===
            var capacityWeight = row.TotalWeight
                - (row.FinishedPlanTotalWeight ?? 0)
                - (completedOutputByWoNo.TryGetValue(row.WorkOrderNo, out var co) ? co : 0m);

            // 工单完成（执行读模型 ScheduleStage=1：入库完结/强制完成）：无需内部产能，产能工量置 null（显示「-」），与执行表一致
            // 非档1 且剩余重量≤0：无剩余产能，为 0（显示「0天」），与执行表一致
            int? capacityDays = null;
            var isCompleted = scheduleStageByWoNo.TryGetValue(row.WorkOrderNo, out var stage) && stage == 1;
            if (isCompleted)
            {
                capacityDays = null;
            }
            else if (capacityWeight <= 0)
            {
                capacityDays = 0;
            }
            else
            {
                var od = ParseOuterDiameter(row.Specification);
                if (od.HasValue)
                {
                    var match = dailyEstimates
                        .Where(e => e.MinOuterDiameter <= od.Value)
                        .OrderByDescending(e => e.MinOuterDiameter)
                        .FirstOrDefault();
                    if (match != null && match.DailyOutputTons > 0)
                    {
                        var totalTons = capacityWeight / 1000m;
                        capacityDays = (int)Math.Ceiling(totalTons / match.DailyOutputTons);
                    }
                }
            }

            // 3. 理论截止投料日 = 交货日期 - 最大工艺周期 - 产能工量
            var totalDays = maxCycle + (capacityDays ?? 0);
            DateTime? cutoffDate = totalDays > 0 ? row.DeliveryDate.AddDays(-totalDays) : null;

            row.WorkOrderMaxStandardCycle = maxCycle;
            row.CapacityWorkDays = capacityDays;
            row.TheoreticalCutoffDate = cutoffDate;
        }
    }

    /// <summary>
    /// 是否为外购/库存投料批次：其重量已由成品采购计划扣减（产能工量主公式），
    /// 批次投料完成后不再经 completedOutput 重复扣减，否则外购/库存重量被扣除两次造成负值低估。
    /// </summary>
    private static bool IsExternalOrStockBatch(ProductionBatch b)
        => b.ProductionType == ProductionTypeKeys.OutsourcedPurchased || b.ProductionType == ProductionTypeKeys.Inventory;

    /// <summary>
    /// 判断生产模式是否含有效工段（"在制检"和"附加成检"不计入有效生产模式）
    /// </summary>
    private static bool HasAnySection(ProcessGroup pg)
    {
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
}
