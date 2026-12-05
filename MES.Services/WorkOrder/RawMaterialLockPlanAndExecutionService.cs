using Microsoft.EntityFrameworkCore;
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
using MES.Core.Constants;
using MES.Core.Enums;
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
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Auth;
using MES.Core.Helpers;
using MES.Services.Helpers;
using MES.Services.Printing;

namespace MES.Services.WorkOrder;

/// <summary>
/// 原锁计划服务（LEFT JOIN 实时查询）
/// </summary>
public class RawMaterialLockPlanAndExecutionService : IRawMaterialLockPlanAndExecutionService
{
    private readonly AppDbContext _context;
    private readonly IConfigParameterService _configService;

    public RawMaterialLockPlanAndExecutionService(AppDbContext context, IConfigParameterService configService)
    {
        _context = context;
        _configService = configService;
    }

    /// <summary>
    /// 原锁「待投料量汇总」：标量 + 待投料矩阵（备注 × 计划性）。
    /// 口径 = 前端 RawMaterialLockPlanAndExecution.RecalculateSummary（2026-08-19 配置化后）：
    /// - PendingCalc 走 ProductionSummaryHelper.CalcPending（质量补料按流转比缺口折算不减已投料，其余减已投料，倍率走 ProcessingDiscount/RawMaterialRatio 默认 1.1）；
    /// - PurchaseCalc（基础 3 行）= Max(0, 成品计划量 − 成品到货量)；
    /// - 执行档拆行（拆行模式）各行的量走未购量 / 在途量等阶段口径（同工单页「未购量·在途量」列口径）；
    ///   成购亦拆四行，与执行档两行同键（未购行 = 成品未购量、在途行 = 成品在途量）。
    /// 全部数值 kg，前端 /1000 转吨 F1。
    /// </summary>
    /// <param name="splitRows">
    /// true = 拆行模式（2026-12 改版，**报表总览 Tab3 与工单用料页卡片使用**）：
    /// 待投料 7 行 = 完善用料单行（粗略补料量）+ 执行用料 5 阶段（计划料未购 / 已购未至 / 已至在库 / 已出库未开卡 / 非计划料；
    /// 原料侧剔除成品档、不门控）+ 质量补料单行（与完善用料同公式）；
    /// 成购 4 行 = 部分采购 / 已计划 / 未购 / 在途（共 11 行，见 <see cref="RawMaterialLockMatrixRows.SplitRows"/>）。
    /// false（默认）= 基础 3 行（<see cref="RawMaterialLockRemarkKeys.All"/>，原锁计划页不传此参）。
    /// </param>
    public async Task<RawMaterialLockPendingSummaryDto> GetPendingSummaryAsync(bool splitRows = false)
    {
        // ⚠️ LEFT JOIN 用料计划总览读模型仅为取 MaterialPlanStatus（拆行分流用）；两表 WorkOrderId 均唯一（真库核验 0 重复），不会放大行数
        // ⚠️ 2026-12 改版：完善用料 / 质量补料的「粗略补料量」需「估算投料总比」，该值**不是落库列**，
        //    只能由 <see cref="MaterialPlanExecutionExpressions.EstimatedInputRatioFunc"/> 在内存按全实体计算
        //    → 取整行实体 <c>E</c>（连同 WLS 的用料计划态一并 LEFT JOIN）。
        var summaries = await (from e in _context.Set<WorkOrderExecutionSummary>().AsNoTracking()
                               join s in _context.Set<WorkOrderListSummary>().AsNoTracking()
                                   on e.WorkOrderId equals s.WorkOrderId into g
                               from s in g.DefaultIfEmpty()
                               where e.ScheduleStage == 2
                               select new
                               {
                                   E = e,
                                   // 用料计划态（缺读模型行 = null → 归一「未计划」）
                                   PlanStatus = (int?)s.MaterialPlanStatus,
                               })
            .ToListAsync();

        // 配置：投料倍率
        var rawRatioMap = await _configService.GetConfigMapAsync("ProcessingDiscount");
        var rawRatio = rawRatioMap.GetValueOrDefault("RawMaterialRatio", 1.1m);

        // 标量（口径 = 前端 RecalculateSummary；方案 B：待投料排除「单一成品采购」工单，
        // 成购 2026-09-10 用户决策收紧为「仅执行用料工单」）
        // 「单一成品采购」= FinishPlanWeight > 0 且其余 6 类计划量（穿孔/荒管/库存/库改/在产改/主工单）全部 ≤ 0
        var totalWeight = 0m;
        var purchaseCount = 0;
        var purchaseWeight = 0m;
        var pendingWeight = 0m;
        var totalOrderCount = 0;
        foreach (var s in summaries)
        {
            var e = s.E;
            // 成购口径（2026-09-10 用户决策）：成购属「执行用料」子类，仅统计备注=执行用料(ExecutePlan)的工单；
            // 2026-12 拆 4 阶段（未购 / 已购未至 / 已至在库 / 已出库未开卡）= 与成购矩阵四行合计同源
            if (RawMaterialLockRemarkKeys.ToKey(e.RawMaterialLockRemark) == RawMaterialLockRemarkKeys.ExecutePlan)
            {
                var fWeight = RawMaterialPendingHelper.CalcFinishUnpurchasedWeight(e.FinishPlanWeight, e.FinishOrderWeight)
                    + e.FinishPendingWeight + e.FinishPendingOutWeight + e.FinishOutSelfUnopenedWeight;
                if (fWeight > 0m) purchaseCount++;
                purchaseWeight += fWeight;
            }

            // 待投料口径（方案 B）：TotalOrderCount/TotalWeight/PendingWeight 排除「单一成品采购」工单
            if (RawMaterialPendingHelper.IsSingleFinishPurchase(e.FinishPlanWeight, e.PiercingPlanWeight, e.SemiPlanWeight))
                continue;

            totalOrderCount++;
            totalWeight += e.TotalWeight;
            pendingWeight += ProductionSummaryHelper.CalcPending(
                e.TotalWeight, e.FinishPlanWeight, e.FinishInWeight, e.InputWeight, e.FlowOutputRatio, e.RawMaterialLockRemark, rawRatio);
        }

        // 矩阵：行 × 计划性（列排除 EPaused 暂停档）。
        // 拆行模式（2026-12 用户决策）：
        // · 待投料 7 行 = 完善用料（单行，粗略补料量）+ 执行用料 5 阶段（计划料未购 / 已购未至 / 已至在库 / 已出库未开卡 / 非计划料）+ 质量补料（单行）；
        // · 成购（外购成品）4 行 = 未购 / 已购未至 / 已至在库 / 已出库未开卡（均挂执行档，对齐原料侧四档流转）。
        // 「单一成品采购」工单排除所有**待投料**行；成购块（执行档 4 阶段）仍含它。
        // 非拆行模式（原锁计划页）= 基础 3 行，保持旧口径（CalcPending + 执行档基础成购格）。
        var matrix = new Dictionary<string, PendingMatrixCellDto>(StringComparer.Ordinal);
        // 矩阵涉及工单去重集（卡片顶部「工单总数」口径，按表格口径展示）
        // 计入 = 对矩阵任意单元格有贡献的工单（执行档两行的量 / 其余档 CalcPending / 成购行）；
        // ⚠️ 暂停档在矩阵中不可见（列排除 EPaused），故不计入，与 MatrixGrandTotals 的可见范围一致
        var urgencyColumns = UrgencyLevelKeys.All.Where(k => k != UrgencyLevelKeys.EPaused).ToArray();
        var urgencyColumnSet = urgencyColumns.ToHashSet(StringComparer.Ordinal);
        var matrixOrderIds = new HashSet<int>();
        foreach (var s in summaries)
        {
            var e = s.E;
            var remarkKey = RawMaterialLockRemarkKeys.ToKey(e.RawMaterialLockRemark);
            if (remarkKey == null) continue;   // 未知备注不入矩阵（原实现落在无所属行的「|计划性」键，行定义中不存在该行）
            var urgencyKey = UrgencyLevelKeys.ToKey(e.UrgencyLevel) ?? "";
            var inMatrixColumns = urgencyColumnSet.Contains(urgencyKey);
            var singleFinish = RawMaterialPendingHelper.IsSingleFinishPurchase(e.FinishPlanWeight, e.PiercingPlanWeight, e.SemiPlanWeight);

            if (!splitRows)
            {
                // ===== 基础 3 行（原锁计划页）——旧口径保持不变 =====
                var rowKey = remarkKey;
                var cell = GetMatrixCell(matrix, rowKey, urgencyKey);
                if (!singleFinish)
                {
                    cell.Count++;
                    cell.PendingWeight += ProductionSummaryHelper.CalcPending(
                        e.TotalWeight, e.FinishPlanWeight, e.FinishInWeight, e.InputWeight, e.FlowOutputRatio, e.RawMaterialLockRemark, rawRatio);
                    if (inMatrixColumns) matrixOrderIds.Add(e.WorkOrderId);
                }
                // 成购仅 ExecutePlan 工单（非拆行模式下矩阵结构保留该行，其余行恒为 0）
                if (rowKey == RawMaterialLockRemarkKeys.ExecutePlan)
                {
                    if (inMatrixColumns && e.FinishPlanWeight > 0) matrixOrderIds.Add(e.WorkOrderId);
                    cell.PurchaseCount += e.FinishPlanWeight > 0 ? 1 : 0;
                    cell.PurchaseWeight += Math.Max(0m, e.FinishPlanWeight - e.FinishInWeight);
                }
                continue;
            }

            // ===== 拆行模式：待投料 7 行 + 成购 4 行 =====
            var contributed = false;

            if (remarkKey == RawMaterialLockRemarkKeys.ImprovePlan)
            {
                // 待投料格：粗略补料量（估算投料总比 < 105% 时 = 总重 × 倍率 × 缺口），排除「单一成品采购」
                if (!singleFinish)
                {
                    var w = ProductionSummaryHelper.CalcRoughPending(e.TotalWeight, rawRatio,
                        MaterialPlanExecutionExpressions.EstimatedInputRatioFunc(e));
                    if (w > 0m)
                    {
                        var c = GetMatrixCell(matrix, RawMaterialLockRemarkKeys.ImprovePlan, urgencyKey);
                        c.Count++;
                        c.PendingWeight += w;
                        contributed = true;
                    }
                }
            }
            else if (remarkKey == RawMaterialLockRemarkKeys.QualityReplenish)
            {
                // 待投料格：粗略补料量（同完善用料公式），排除「单一成品采购」
                if (!singleFinish)
                {
                    var w = ProductionSummaryHelper.CalcRoughPending(e.TotalWeight, rawRatio,
                        MaterialPlanExecutionExpressions.EstimatedInputRatioFunc(e));
                    if (w > 0m)
                    {
                        var c = GetMatrixCell(matrix, RawMaterialLockRemarkKeys.QualityReplenish, urgencyKey);
                        c.Count++;
                        c.PendingWeight += w;
                        contributed = true;
                    }
                }
            }
            else if (remarkKey == RawMaterialLockRemarkKeys.ExecutePlan)
            {
                // 成购（外购成品）4 阶段（含「单一成品采购」，对齐原料侧：未购 → 已购未至 → 已至在库 → 已出库未开卡）
                // ⚠️ 阶段①未购沿用门控公式（3%+200kg）；余三阶段取读模型实值（不门控），与下钻同源
                contributed |= AccumulatePurchaseStage(matrix, RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased, urgencyKey,
                    RawMaterialPendingHelper.CalcFinishUnpurchasedWeight(e.FinishPlanWeight, e.FinishOrderWeight));
                contributed |= AccumulatePurchaseStage(matrix, RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending, urgencyKey,
                    MaterialPlanExecutionExpressions.FinishOrderedPendingWeightFunc(e));
                contributed |= AccumulatePurchaseStage(matrix, RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut, urgencyKey,
                    MaterialPlanExecutionExpressions.FinishArrivedPendingOutWeightFunc(e));
                contributed |= AccumulatePurchaseStage(matrix, RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened, urgencyKey,
                    MaterialPlanExecutionExpressions.FinishOutSelfUnopenedWeightFunc(e));
                // 待投料格：原料侧 5 阶段（穿孔 + 荒管；**剔除成品采购档**，避免与成购块重复计量；不门控），排除「单一成品采购」
                if (!singleFinish)
                {
                    contributed |= AccumulateStage(matrix, RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased, urgencyKey,
                        MaterialPlanExecutionExpressions.RawPlanUnpurchasedWeightFunc(e));
                    contributed |= AccumulateStage(matrix, RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending, urgencyKey,
                        MaterialPlanExecutionExpressions.RawOrderedPendingWeightFunc(e));
                    contributed |= AccumulateStage(matrix, RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut, urgencyKey,
                        MaterialPlanExecutionExpressions.RawArrivedPendingOutWeightFunc(e));
                    contributed |= AccumulateStage(matrix, RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened, urgencyKey,
                        MaterialPlanExecutionExpressions.RawOutSelfUnopenedWeightFunc(e));
                    contributed |= AccumulateStage(matrix, RawMaterialLockMatrixRows.ExecutePlanUnplanned, urgencyKey,
                        MaterialPlanExecutionExpressions.InventoryUnopenedWeightFunc(e));
                }
            }

            if (inMatrixColumns && contributed) matrixOrderIds.Add(e.WorkOrderId);
        }

        var remarkRows = RawMaterialLockMatrixRows.Sequence(splitRows);
        var matrixRows = new List<PendingMatrixRowDto>();
        foreach (var r in remarkRows)
        {
            var row = new PendingMatrixRowDto();
            foreach (var u in urgencyColumns)
            {
                var cell = matrix.GetValueOrDefault($"{r}|{u}") ?? new PendingMatrixCellDto();
                row.Cells.Add(cell);
                row.RowCount += cell.Count;
                row.RowPendingWeight += cell.PendingWeight;
                row.RowPurchaseCount += cell.PurchaseCount;
                row.RowPurchaseWeight += cell.PurchaseWeight;
            }
            matrixRows.Add(row);
        }

        var columnTotals = urgencyColumns.Select(_ => new PendingMatrixTotalsDto()).ToList();
        var grandTotals = new PendingMatrixTotalsDto();
        foreach (var row in matrixRows)
        {
            for (var ci = 0; ci < row.Cells.Count; ci++)
            {
                var c = row.Cells[ci];
                var col = columnTotals[ci];
                col.Count += c.Count;
                col.PendingWeight += c.PendingWeight;
                col.PurchaseCount += c.PurchaseCount;
                col.PurchaseWeight += c.PurchaseWeight;
            }
            grandTotals.Count += row.RowCount;
            grandTotals.PendingWeight += row.RowPendingWeight;
            grandTotals.PurchaseCount += row.RowPurchaseCount;
            grandTotals.PurchaseWeight += row.RowPurchaseWeight;
        }

        return new RawMaterialLockPendingSummaryDto
        {
            TotalOrderCount = totalOrderCount,
            MatrixDistinctOrderCount = matrixOrderIds.Count,
            TotalWeight = totalWeight,
            PendingWeight = pendingWeight,
            PurchaseCount = purchaseCount,
            PurchaseWeight = purchaseWeight,
            MatrixRowLabels = remarkRows.Select(RawMaterialLockMatrixRows.ToLabel).ToList(),
            MatrixColumnLabels = urgencyColumns.Select(k => DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, k) ?? k).ToList(),
            MatrixRows = matrixRows,
            MatrixColumnTotals = columnTotals,
            MatrixGrandTotals = grandTotals,
        };
    }

    /// <summary>
    /// 「原料需求」矩阵单元格下钻：该格（行 × 计划性）对应的工单清单。
    /// 取数口径与矩阵格严格同源（2026-12 改版后）：
    /// - 待投料格（<paramref name="purchaseOnly"/> = false）：ScheduleStage=2 + 备注 + 计划性 + **排除「单一成品采购」**，
    ///   再按行键过滤——完善/质量 = 粗略补料量 &gt; 0；执行 5 阶段 = 该阶段重量 &gt; 0。
    /// - 成购格（<paramref name="purchaseOnly"/> = true）：成品采购计划量 &gt; 0（含单一成品采购），
    ///   按 4 阶段过滤——未购 / 已购未至 / 已至在库 / 已出库未开卡 = 对应成品量 &gt; 0。
    /// - 行键归一：5 阶段伪键 / 成购 4 阶段伪键经 <c>ToRemarkKey</c> 归到所属档备注。
    /// 字段来源：工单标识与基础数据取执行读模型（与矩阵同源），用料计划侧（满足率/用料态/占比/理论截止投料日）取用料计划总览读模型。
    /// 原料未至的四个分解量（未购量 / 在途量 / 成品未购量 / 成品在途量）+ 执行 5 阶段量 + 成品 4 阶段量由**同一批表达式/助手**算出，与矩阵格逐格一致。
    /// </summary>
    public async Task<List<PendingMaterialOrderDto>> GetPendingOrderDetailsAsync(string remarkKey, string urgencyKey, bool purchaseOnly)
    {
        var rawRatioMap = await _configService.GetConfigMapAsync("ProcessingDiscount");
        var rawRatio = rawRatioMap.GetValueOrDefault("RawMaterialRatio", 1.1m);

        // 行键归一：拆行伪键 → 所属档备注 Key
        var actualRemarkKey = RawMaterialLockMatrixRows.ToRemarkKey(remarkKey);

        // 行键分类
        var isImproveRow = remarkKey == RawMaterialLockRemarkKeys.ImprovePlan;
        var isQualityRow = remarkKey == RawMaterialLockRemarkKeys.QualityReplenish;
        var isStage1 = remarkKey == RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased;
        var isStage2 = remarkKey == RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending;
        var isStage3 = remarkKey == RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut;
        var isStage4 = remarkKey == RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened;
        var isStage5 = remarkKey == RawMaterialLockMatrixRows.ExecutePlanUnplanned;
        var isFinishUnpurchasedRow = remarkKey == RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased;
        var isFinishOrderedPendingRow = remarkKey == RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending;
        var isFinishArrivedPendingOutRow = remarkKey == RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut;
        var isFinishOutSelfUnopenedRow = remarkKey == RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened;

        var execQuery = _context.Set<WorkOrderExecutionSummary>().AsNoTracking()
            .Where(e => e.ScheduleStage == 2 && e.RawMaterialLockRemark == actualRemarkKey);
        if (!string.IsNullOrEmpty(urgencyKey))
            execQuery = execQuery.Where(e => e.UrgencyLevel == urgencyKey);
        // 成购格只列有成品采购计划的工单（其余格在内存按各行口径过滤）
        if (purchaseOnly)
            execQuery = execQuery.Where(e => e.FinishPlanWeight > 0);

        var rows = await (from e in execQuery
                          join s in _context.Set<WorkOrderListSummary>().AsNoTracking()
                              on e.WorkOrderId equals s.WorkOrderId into g
                          from s in g.DefaultIfEmpty()
                          select new { e, s }).ToListAsync();

        var list = new List<PendingMaterialOrderDto>();
        foreach (var r in rows)
        {
            // 读模型缺行 = 尚无用料计划 → 归「未计划」
            var planStatus = r.s == null ? MaterialPlanStatus.NotPlanned : (MaterialPlanStatus)r.s.MaterialPlanStatus;

            // 「原料未至」五分解量（与矩阵格同源：同一批助手方法）
            var unpurchased = RawMaterialPendingHelper.CalcUnpurchasedWeight(r.e.PiercingPlanWeight, r.e.PiercingSubOutWeight,
                r.e.SemiPlanWeight, r.e.SemiOrderWeight, r.e.FinishPlanWeight, r.e.FinishOrderWeight);
            var finishUnpurchased = RawMaterialPendingHelper.CalcFinishUnpurchasedWeight(r.e.FinishPlanWeight, r.e.FinishOrderWeight);
            var finishInTransit = RawMaterialPendingHelper.CalcFinishInTransitWeight(r.e.FinishOrderWeight, r.e.FinishInWeight);
            var rawUnpurchased = unpurchased - finishUnpurchased;
            var inTransit = RawMaterialPendingHelper.CalcInTransitWeight(
                RawMaterialPendingHelper.CalcPlanWeight(r.e.PiercingPlanWeight, r.e.SemiPlanWeight, r.e.FinishPlanWeight),
                RawMaterialPendingHelper.CalcAvailableWeight(r.e.PiercingSubInWeight, r.e.SemiInWeight, r.e.FinishInWeight),
                unpurchased, finishInTransit);

            var singleFinish = RawMaterialPendingHelper.IsSingleFinishPurchase(
                r.e.FinishPlanWeight, r.e.PiercingPlanWeight, r.e.SemiPlanWeight);

            // 执行 5 阶段 + 粗略补料量（与矩阵格同源表达式）
            var roughPending = ProductionSummaryHelper.CalcRoughPending(r.e.TotalWeight, rawRatio,
                MaterialPlanExecutionExpressions.EstimatedInputRatioFunc(r.e));
            var stageWeight = isStage1 ? MaterialPlanExecutionExpressions.RawPlanUnpurchasedWeightFunc(r.e)
                : isStage2 ? MaterialPlanExecutionExpressions.RawOrderedPendingWeightFunc(r.e)
                : isStage3 ? MaterialPlanExecutionExpressions.RawArrivedPendingOutWeightFunc(r.e)
                : isStage4 ? MaterialPlanExecutionExpressions.RawOutSelfUnopenedWeightFunc(r.e)
                : isStage5 ? MaterialPlanExecutionExpressions.InventoryUnopenedWeightFunc(r.e)
                : 0m;

            // 成购（外购成品）4 阶段量（与矩阵格同源表达式）
            var finishOrderedPending = MaterialPlanExecutionExpressions.FinishOrderedPendingWeightFunc(r.e);
            var finishArrivedPendingOut = MaterialPlanExecutionExpressions.FinishArrivedPendingOutWeightFunc(r.e);
            var finishOutSelfUnopened = MaterialPlanExecutionExpressions.FinishOutSelfUnopenedWeightFunc(r.e);

            // 行内过滤（与矩阵格逐格同源）
            bool include;
            if (isImproveRow || isQualityRow)
                include = !singleFinish && roughPending > 0m;
            else if (isStage1 || isStage2 || isStage3 || isStage4 || isStage5)
                include = !singleFinish && stageWeight > 0m;
            else if (isFinishUnpurchasedRow)
                include = finishUnpurchased > 0m;
            else if (isFinishOrderedPendingRow)
                include = finishOrderedPending > 0m;
            else if (isFinishArrivedPendingOutRow)
                include = finishArrivedPendingOut > 0m;
            else if (isFinishOutSelfUnopenedRow)
                include = finishOutSelfUnopened > 0m;
            else
                continue;   // 未知/不可下钻行键 → 空清单
            if (!include) continue;

            var rate = r.s?.MaterialPlanRate ?? 0m;
            var missing = r.e.TotalWeight * rawRatio * (1 - rate / 100m);

            list.Add(new PendingMaterialOrderDto
            {
                WorkOrderId = r.e.WorkOrderId,
                WorkOrderNo = r.e.WorkOrderNo,
                Salesman = r.e.Salesman,
                CustomerShortName = r.e.CustomerShortName,
                DeliveryDate = r.e.DeliveryDate,
                DeliveryState = Enum.TryParse<DeliveryState>(r.e.DeliveryState, true, out var ds) ? ds : default,
                PlantGrade = r.e.PlantGrade,
                Specification = r.e.Specification,
                LengthStatus = Enum.TryParse<LengthStatus>(r.e.LengthStatus, true, out var ls) ? ls : default,
                MinLength = r.e.MinLength,
                MaxLength = r.e.MaxLength,
                TotalQuantity = r.e.TotalQuantity,
                TotalWeight = r.e.TotalWeight,
                ScheduleStage = r.e.ScheduleStage,
                UrgencyLevel = r.e.UrgencyLevel,
                MaterialPlanStatus = planStatus,
                MaterialPlanProportion = r.s?.MaterialPlanProportion,
                TheoreticalCutoffDate = r.s?.TheoreticalCutoffDate,
                MaterialPlanRate = rate,
                TheoryMissingWeight = missing > 0 ? missing : 0m,
                // 理论补料量 = 本行矩阵格同源的待投料量：
                //   完善/质量 = 粗略补料量（CalcRoughPending）；执行 5 阶段 = 该阶段重量
                TheoryReplenishWeight = (isImproveRow || isQualityRow) ? roughPending : stageWeight,
                UnpurchasedWeight = rawUnpurchased,
                InTransitWeight = inTransit,
                FinishUnpurchasedWeight = finishUnpurchased,
                FinishInTransitWeight = finishInTransit,
                FinishOrderedPendingWeight = finishOrderedPending,
                FinishArrivedPendingOutWeight = finishArrivedPendingOut,
                FinishOutSelfUnopenedWeight = finishOutSelfUnopened,
                PlanUnpurchasedWeight = isStage1 ? stageWeight : 0m,
                PlanOrderedPendingWeight = isStage2 ? stageWeight : 0m,
                PlanArrivedPendingOutWeight = isStage3 ? stageWeight : 0m,
                PlanOutSelfUnopenedWeight = isStage4 ? stageWeight : 0m,
                UnplannedWeight = isStage5 ? stageWeight : 0m,
            });
        }

        return list
            .OrderBy(x => x.DeliveryDate)
            .ThenBy(x => x.WorkOrderNo, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>取（行键 × 计划性）矩阵格，缺则新建（表内不存在该行的格不落表）</summary>
    private static PendingMatrixCellDto GetMatrixCell(
        Dictionary<string, PendingMatrixCellDto> matrix, string rowKey, string urgencyKey)
    {
        var key = $"{rowKey}|{urgencyKey}";
        if (!matrix.TryGetValue(key, out var cell))
        {
            cell = new PendingMatrixCellDto();
            matrix[key] = cell;
        }
        return cell;
    }

    /// <summary>
    /// 执行用料 5 阶段累加：重量 &gt; 0 时该格工单数 +1、待投料重量累加；返回是否计入（贡献判定用）。
    /// ⚠️ 不门控（3%/200kg 阈值只用于列表列「未购/在途」口径，矩阵阶段格一律按实值拆分）。
    /// </summary>
    private static bool AccumulateStage(
        Dictionary<string, PendingMatrixCellDto> matrix, string rowKey, string urgencyKey, decimal weight)
    {
        if (weight <= 0m) return false;
        var cell = GetMatrixCell(matrix, rowKey, urgencyKey);
        cell.Count++;
        cell.PendingWeight += weight;
        return true;
    }

    /// <summary>
    /// 成购（外购成品）4 阶段累加：重量 &gt; 0 时该格工单数 +1、成交重量累加；返回是否计入（贡献判定用）。
    /// ⚠️ 阶段①未购沿用门控公式（3%+200kg），余三阶段取读模型实值（不设门槛），与下钻同源。
    /// </summary>
    private static bool AccumulatePurchaseStage(
        Dictionary<string, PendingMatrixCellDto> matrix, string rowKey, string urgencyKey, decimal weight)
    {
        if (weight <= 0m) return false;
        var cell = GetMatrixCell(matrix, rowKey, urgencyKey);
        cell.PurchaseCount++;
        cell.PurchaseWeight += weight;
        return true;
    }
}
