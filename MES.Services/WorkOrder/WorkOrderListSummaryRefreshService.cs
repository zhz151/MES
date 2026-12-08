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
using MES.Services.Helpers;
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

            // 配置阈值（用料计划状态：满足率按成品侧折算 + 超量上限 + 满足线）
            var (fixedYieldRate, nonFixedYieldRate, fixedSatisfied, nonFixedSatisfied,
                supplySatisfiedRate) = await LoadConfigThresholdsAsync();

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
                    fixedYieldRate, nonFixedYieldRate, fixedSatisfied, nonFixedSatisfied, supplySatisfiedRate);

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

            decimal CalcBatchEffectiveOutput(ProductionBatch batch)
            {
                var inputWeight = batch.CurrentValidWeight ?? 0m;
                var effectiveGroups = batch.ProcessGroups?
                    .Count(pg => HasAnySection(pg)) ?? 0;
                var discount = 1.0m - effectiveGroups * groupDiscountRate;
                if (discount < 0) discount = 0;
                return Math.Round(inputWeight * discount, 3);
            }

            var outputCandidateBatches = batches
                .Where(b => !IsExternalOrStockBatch(b)
                         && b.ManufacturingItem is OrderMatch.Order or OrderMatch.Critical)
                .ToList();
            // 生产产能口径：已生产产出 = 已完成 ∪ 成品检验中（未放行也算已生产）
            var producedOutputByWoNo = outputCandidateBatches
                .Where(b => b.Status == BatchStatus.Completed || b.Status == BatchStatus.InFinalInspection)
                .GroupBy(b => b.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => Math.Round(g.Sum(CalcBatchEffectiveOutput), 3),
                    StringComparer.OrdinalIgnoreCase);
            // 检验产能口径：已放行产出 = 仅已完成（成品检验中未放行，仍需检验）
            var releasedOutputByWoNo = outputCandidateBatches
                .Where(b => b.Status == BatchStatus.Completed)
                .GroupBy(b => b.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => Math.Round(g.Sum(CalcBatchEffectiveOutput), 3),
                    StringComparer.OrdinalIgnoreCase);

            // 委外制成品未回量（生产产能扣减，与执行读模型同口径）
            var subcontractOutstandingByWoNo = await LoadSubcontractOutstandingWeightsAsync(workOrderNos);

            // 成品采购计划回厂日（要求到货日 ?? 计划日）按工单取最晚值（原料锁定固定时间用）
            var latestFinishArrivalByWo = new Dictionary<int, DateTime>();
            foreach (var g in allFinishPlans.GroupBy(p => p.WorkOrderId))
            {
                latestFinishArrivalByWo[g.Key] = g.Max(p => (p.RequiredDate ?? p.PlanDate).Date);
            }

            // 原料最晚到货日（圆棒穿孔 + 荒管采购 RequiredDate 最晚值）按工单取最晚值（档2 原料等待用）
            var latestRawArrivalByWo = new Dictionary<int, DateTime>();
            foreach (var g in allPiercingPlans.GroupBy(p => p.WorkOrderId))
            {
                latestRawArrivalByWo[g.Key] = g.Max(p => p.RequiredDate.Date);
            }
            foreach (var g in allSemiPlans.GroupBy(p => p.WorkOrderId))
            {
                var d = g.Max(p => p.RequiredDate.Date);
                if (!latestRawArrivalByWo.TryGetValue(g.Key, out var existing) || d > existing)
                    latestRawArrivalByWo[g.Key] = d;
            }

            await ComputeWorkOrderLevelFieldsAsync(summaryRows, producedOutputByWoNo, releasedOutputByWoNo,
                subcontractOutstandingByWoNo, scheduleStageByWoNo, latestFinishArrivalByWo, latestRawArrivalByWo);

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
    /// 加载用料计划状态配置（2026-11-13 口径重构：满足率按成品侧折算，删损耗折算线与小批量特例）。
    /// </summary>
    private async Task<(decimal fixedYieldRate, decimal nonFixedYieldRate, decimal fixedSatisfied,
        decimal nonFixedSatisfied, decimal supplySatisfiedRate)> LoadConfigThresholdsAsync()
    {
        // 计划成品率：把原料侧计划量折算到成品侧（相当于全局正品率 / 成材率）
        var fy = await GetConfigAsync("MaterialPlanStatus", "FixedYieldRate", 98m);
        var ny = await GetConfigAsync("MaterialPlanStatus", "NonFixedYieldRate", 94m);
        // 超量上限：定尺按支数、非定尺按成品重量对比工单需求
        var fs = await GetConfigAsync("MaterialPlanStatus", "FixedSatisfied", 110m);
        var ns = await GetConfigAsync("MaterialPlanStatus", "NonFixedSatisfied", 112m);
        // 满足线：与「工单投料状态 / 流转成品比」共用同一条线
        var ss = await GetConfigAsync("MaterialPlanStatus", "SupplySatisfiedRate", 100m);
        return (fy, ny, fs, ns, ss);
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
        Dictionary<string, decimal> producedOutputByWoNo,
        Dictionary<string, decimal> releasedOutputByWoNo,
        Dictionary<string, decimal> subcontractOutstandingByWoNo,
        Dictionary<string, int> scheduleStageByWoNo,
        Dictionary<int, DateTime> latestFinishArrivalByWo,
        Dictionary<int, DateTime> latestRawArrivalByWo)
    {
        // 加载默认工艺周期配置（「周期-默认天数」）
        var defaultProcessCycle = (await _processCycleDefaultService.GetAsync()).DefaultProcessCycle;

        // 加载日产估算配置
        var dailyEstimates = await _dailyOutputService.GetAllAsync();

        // 加载工作日历（2026-12-09：理论截止投料日按工作日回退）
        var workCalendar = await WorkCalendarMap.LoadAsync(_context);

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

            // === 2. 产检工量 ===
            // 生产产能 = Ceiling(max(0, 工单总重 - 成品采购重 - 已生产产出(已完成∪成品检验中) - 委外未回量) / 生产日产)
            // 检验产能 = Ceiling(max(0, 工单总重 - 已放行产出(仅已完成，含外购)) / 成检日产[复用生产日产])
            // 档0/2/3/4 内部流转 = max(生产产能, 检验产能)（生产与检验为并行资源取瓶颈；纯外购生产产能为0→退化为检验产能）
            //   档0 暂停按其前态档（2/3/4），故同样计入检验产能
            var producedOutput = producedOutputByWoNo.TryGetValue(row.WorkOrderNo, out var po) ? po : 0m;
            var releasedOutput = releasedOutputByWoNo.TryGetValue(row.WorkOrderNo, out var ro) ? ro : 0m;
            // 委外未回量不占本厂生产产能（类同外购）；回厂后由「委外成检」批次经 producedOutput 扣减
            var subcontractOutstanding = subcontractOutstandingByWoNo.TryGetValue(row.WorkOrderNo, out var so) ? so : 0m;
            var produceWeight = row.TotalWeight - (row.FinishedPlanTotalWeight ?? 0) - producedOutput - subcontractOutstanding;
            var inspectWeight = row.TotalWeight - releasedOutput;

            // 工单完成（执行读模型 ScheduleStage=1：入库完结/强制完成）：无需内部产能，产能工量置 null（显示「-」），与执行表一致
            // 非档1 且剩余重量≤0：无剩余产能，为 0（显示「0天」），与执行表一致
            int? capacityDays = null;
            var hasStage = scheduleStageByWoNo.TryGetValue(row.WorkOrderNo, out var stage);
            var isCompleted = hasStage && stage == 1;
            if (isCompleted)
            {
                capacityDays = null;
            }
            else if (produceWeight <= 0 && inspectWeight <= 0)
            {
                capacityDays = 0;
            }
            else
            {
                // 日产档匹配：取 MinOuterDiameter ≤ 本规格外径的最高档；
                // 规格无法解析或外径低于全部档时回落「最小外径档」（即把最小档桶向下延伸，避免产能被静默丢弃致理论截止投料日偏晚）
                var od = ParseOuterDiameter(row.Specification);
                var match = dailyEstimates
                    .Where(e => od.HasValue && e.MinOuterDiameter <= od.Value)
                    .OrderByDescending(e => e.MinOuterDiameter)
                    .FirstOrDefault()
                    ?? dailyEstimates.OrderBy(e => e.MinOuterDiameter).FirstOrDefault();
                if (match != null && match.DailyOutputTons > 0)
                {
                    var produceDays = produceWeight > 0
                        ? (int)Math.Ceiling(produceWeight / 1000m / match.DailyOutputTons) : 0;
                    var inspectDays = inspectWeight > 0
                        ? (int)Math.Ceiling(inspectWeight / 1000m / match.DailyOutputTons) : 0;
                    capacityDays = (hasStage && stage is 0 or 2 or 3 or 4) ? Math.Max(produceDays, inspectDays) : produceDays;
                }
            }

            // 3. 原材料锁定固定时间（4 类口径）+ 产检工量 → 理论截止投料日 = 交货日期 - 固定时间 - 产检工量
            //    （与执行读模型档2 固定时间同口径；产检产能已按档2/3/4 取瓶颈计入 capacityDays，勿再加缓冲天数）
            var latestRawArrival = latestRawArrivalByWo.TryGetValue(row.WorkOrderId, out var rawD)
                ? rawD : (DateTime?)null;
            // 固定流转拆「自然日等待 + 生产日数」：生产日数按工作日回退，等待日数按自然日再回退
            var lockDays = ComputeInputLockDays(row, latestFinishArrivalByWo, latestRawArrival, defaultProcessCycle);
            var productionDays = lockDays.ProductionDays + (capacityDays ?? 0);
            DateTime? cutoffDate = null;
            if (lockDays.Total + (capacityDays ?? 0) > 0)
            {
                cutoffDate = workCalendar
                    .SubtractWorkDays(row.DeliveryDate, productionDays)
                    .AddDays(-lockDays.WaitDays);
            }

            row.WorkOrderMaxStandardCycle = maxCycle;
            row.CapacityWorkDays = capacityDays;
            row.TheoreticalCutoffDate = cutoffDate;
        }
    }

    /// <summary>
    /// 原料锁定时间（4 类口径，2026-12-08 修正原料等待；2026-12-09 拆「等待锚点 + 生产日数」）：与执行读模型档2 同口径。
    /// (1) 完全无计划 → (等待 0, 生产 D)；(2) 纯生产 → (原料等待, MaxStandardCycle〔0 兜底 D〕)；
    /// (3) 纯外购 → (计划回厂日 − 今日〔无回厂日兜底 0〕, 生产 0)；(4) 混合 → 取较长分支（同执行读模型）。
    /// 原料等待 = 穿孔/荒管采购计划 RequiredDate 最晚值 − 今日（无计划日兜底 0）；
    /// 计划回厂日 = 成品采购各行「要求到货日 ?? 计划日」最晚值。
    /// ⚠️ 等待按自然日、生产按工作日，故拆两段输出；`Total` 等价于原混合天数。
    /// </summary>
    private static WorkDaysBreakdown ComputeInputLockDays(
        WorkOrderListSummary row,
        Dictionary<int, DateTime> latestFinishArrivalByWo,
        DateTime? latestRawArrival,
        int defaultProcessCycle)
    {
        var hasProductionPlan = (row.PiercingPlanTotalWeight ?? 0) > 0 || (row.SemiPlanTotalWeight ?? 0) > 0;
        var hasFinishPlan = (row.FinishedPlanTotalWeight ?? 0) > 0;

        if (!hasProductionPlan && !hasFinishPlan)
            return new WorkDaysBreakdown(0, defaultProcessCycle);

        var processCycle = row.MaxStandardCycle > 0 ? row.MaxStandardCycle : defaultProcessCycle;

        var rawWaitDays = latestRawArrival.HasValue
            ? Math.Max(0, (latestRawArrival.Value.Date - DateTime.Today).Days)
            : 0;

        var finishWaitDays = latestFinishArrivalByWo.TryGetValue(row.WorkOrderId, out var d)
            ? Math.Max(0, (d.Date - DateTime.Today).Days)
            : 0;

        if (hasProductionPlan && !hasFinishPlan)
            return new WorkDaysBreakdown(rawWaitDays, processCycle);
        if (hasFinishPlan && !hasProductionPlan)
            return new WorkDaysBreakdown(finishWaitDays, 0);
        return rawWaitDays + processCycle >= finishWaitDays
            ? new WorkDaysBreakdown(rawWaitDays, processCycle)
            : new WorkDaysBreakdown(finishWaitDays, 0);
    }

    /// <summary>
    /// 委外制成品未回量（工单号 → kg）：Σ 各委外制成品单 max(0, 目标成重 − 已回收目标品重)。
    /// 用于生产产能扣减（2026-11-26，与执行读模型同口径）：外发未回厂部分不占本厂生产产能；
    /// 回厂后由「委外成检」批次经已生产产出扣减，两者互不重叠。强制完成的单视同已结束。
    /// </summary>
    private async Task<Dictionary<string, decimal>> LoadSubcontractOutstandingWeightsAsync(HashSet<string> workOrderNos)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (workOrderNos.Count == 0) return result;

        var orders = await _context.SubcontractFinishedOrders.AsNoTracking()
            .Where(o => o.WorkOrderNo != null && workOrderNos.Contains(o.WorkOrderNo) && !o.IsForceCompleted)
            .Select(o => new { o.OrderNo, o.WorkOrderNo, o.TargetWeight })
            .ToListAsync();
        if (orders.Count == 0) return result;

        var orderNos = orders.Select(o => o.OrderNo).ToList();
        var recoveredRows = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.SourceOrderNo != null && orderNos.Contains(b.SourceOrderNo))
            .Join(_context.Warehouses.AsNoTracking(),
                b => b.WarehouseId, w => w.Id,
                (b, w) => new { OrderNo = b.SourceOrderNo!, b.InitialWeight, w.Code })
            .ToListAsync();
        var recoveredByOrder = recoveredRows
            .Where(x => string.Equals(x.Code, WarehouseCodes.ExternalFinished, StringComparison.OrdinalIgnoreCase))
            .GroupBy(x => x.OrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.InitialWeight), StringComparer.OrdinalIgnoreCase);

        foreach (var order in orders)
        {
            if (string.IsNullOrWhiteSpace(order.WorkOrderNo)) continue;
            var woNo = order.WorkOrderNo;
            var recovered = recoveredByOrder.TryGetValue(order.OrderNo, out var rw) ? rw : 0m;
            var remain = order.TargetWeight - recovered;
            if (remain <= 0) continue;
            result[woNo] = result.GetValueOrDefault(woNo) + remain;
        }
        return result;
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
