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
    /// - PurchaseCalc（基础 4 行）= Max(0, 成品计划量 − 成品到货量)；
    /// - 执行档拆行（拆行模式）两行的量走未购量 / 在途量（同工单页「未购量·在途量」两列口径）；
    ///   成购亦拆两行，与执行档两行同键（未购行 = 成品未购量、在途行 = 成品在途量）。
    /// 全部数值 kg，前端 /1000 转吨 F1。
    /// </summary>
    /// <param name="splitRows">
    /// true = 报表 Tab3 拆行模式（2026-09-17 用户决策，**仅报表总览 Tab3 与工单用料页卡片使用**）：
    /// 「完善用料计划」档按「现用料计划」拆两行（未完整 = 未计划+部分 / 已计划 = 满足+超量），
    /// 「执行用料计划」档按「原料未至」分解拆两行（未购 = 未购量 &gt; 0 / 在途 = 在途量 &gt; 0；
    /// 在途量 = Max(0, 原料未至 − 未购量 − 成品在途量)，**已排除外购**）；
    /// false（默认）= 基础 4 行，行为与拆行前完全一致（原锁计划页不传此参）。
    /// </param>
    public async Task<RawMaterialLockPendingSummaryDto> GetPendingSummaryAsync(bool splitRows = false)
    {
        // ⚠️ LEFT JOIN 用料计划总览读模型仅为取 MaterialPlanStatus（拆行分流用）；两表 WorkOrderId 均唯一（真库核验 0 重复），不会放大行数
        var summaries = await (from e in _context.Set<WorkOrderExecutionSummary>().AsNoTracking()
                               join s in _context.Set<WorkOrderListSummary>().AsNoTracking()
                                   on e.WorkOrderId equals s.WorkOrderId into g
                               from s in g.DefaultIfEmpty()
                               where e.ScheduleStage == 2
                               select new
                               {
                                   e.WorkOrderId,
                                   e.TotalWeight,
                                   e.FinishPlanWeight,
                                   e.FinishInWeight,
                                   e.InputWeight,
                                   e.FlowOutputRatio,
                                   e.RawMaterialLockRemark,
                                   e.UrgencyLevel,
                                   e.PiercingPlanWeight,
                                   e.SemiPlanWeight,
                                   // 执行档拆「未购 / 在途」两行（2026-09-17）所需的「委外·采购下单量」与「到货量」
                                   e.PiercingSubOutWeight,
                                   e.SemiOrderWeight,
                                   e.FinishOrderWeight,
                                   e.PiercingSubInWeight,
                                   e.SemiInWeight,
                                   // 用料计划态（缺读模型行 = null → 归一「未计划」）
                                   PlanStatus = (int?)s.MaterialPlanStatus,
                               })
            .ToListAsync();

        // 配置：投料倍率
        var rawRatioMap = await _configService.GetConfigMapAsync("ProcessingDiscount");
        var rawRatio = rawRatioMap.GetValueOrDefault("RawMaterialRatio", 1.1m);

        // 标量（口径 = 前端 RecalculateSummary；方案 B：待投料排除「单一成品采购」工单，
        // 成购 2026-09-10 用户决策收紧为「仅执行用料计划工单」）
        // 「单一成品采购」= FinishPlanWeight > 0 且其余 6 类计划量（穿孔/荒管/库存/库改/在产改/主工单）全部 ≤ 0
        var totalWeight = 0m;
        var purchaseCount = 0;
        var purchaseWeight = 0m;
        var pendingWeight = 0m;
        var totalOrderCount = 0;
        foreach (var s in summaries)
        {
            // 成购口径（2026-09-10 用户决策）：成购属「执行用料计划」子类，仅统计备注=执行用料计划(ExecutePlan)的工单
            if (RawMaterialLockRemarkKeys.ToKey(s.RawMaterialLockRemark) == RawMaterialLockRemarkKeys.ExecutePlan)
            {
                purchaseCount += s.FinishPlanWeight > 0 ? 1 : 0;
                purchaseWeight += Math.Max(0m, s.FinishPlanWeight - s.FinishInWeight);
            }

            // 待投料口径（方案 B）：TotalOrderCount/TotalWeight/PendingWeight 排除「单一成品采购」工单
            if (RawMaterialPendingHelper.IsSingleFinishPurchase(s.FinishPlanWeight, s.PiercingPlanWeight, s.SemiPlanWeight))
                continue;

            totalOrderCount++;
            totalWeight += s.TotalWeight;
            pendingWeight += ProductionSummaryHelper.CalcPending(
                s.TotalWeight, s.FinishPlanWeight, s.FinishInWeight, s.InputWeight, s.FlowOutputRatio, s.RawMaterialLockRemark, rawRatio);
        }

        // 矩阵：行（备注；拆行模式下完善档拆「未完整 / 已计划 / 部分采购」、执行档拆「未购 / 在途」）× 计划性（列排除 EPaused 暂停档）
        // 待投料（Count/PendingWeight）：「完善·未完整」/ 质量补料 / 返整补足三档取 CalcPending 且排除「单一成品采购」工单（方案 B）；
        // 按量分流的四行（完善·已计划 + 完善·部分采购 + 执行档两行）取该工单的**原料侧**未购量 / 在途量（或两量之和），**不排除**「单一成品采购」
        // （其「在途」= 成品已下单未到货，正是该行要表达的口径，且成购矩阵挂同一行必须保留这批工单——与工单页「未购量·在途量」两列同口径）
        // 成购（PurchaseCount/PurchaseWeight）仅挂上述按量分流的四行，其余行恒为 0；
        // ⚠️「完善·部分采购」行**只累加成购格**（其待投料侧仍落「完善·未完整」行）
        var matrix = new Dictionary<string, PendingMatrixCellDto>(StringComparer.Ordinal);
        // 矩阵涉及工单去重集（卡片顶部「工单总数」口径，2026-09-17 用户决策：按表格口径展示）
        // 计入 = 对矩阵任意单元格有贡献的工单（执行档两行的量 / 其余档 CalcPending / 成购行）；
        // ⚠️ 暂停档在矩阵中不可见（列排除 EPaused），故不计入，与 MatrixGrandTotals 的可见范围一致
        var urgencyColumns = UrgencyLevelKeys.All.Where(k => k != UrgencyLevelKeys.EPaused).ToArray();
        var urgencyColumnSet = urgencyColumns.ToHashSet(StringComparer.Ordinal);
        var matrixOrderIds = new HashSet<int>();
        foreach (var s in summaries)
        {
            var remarkKey = RawMaterialLockRemarkKeys.ToKey(s.RawMaterialLockRemark);
            if (remarkKey == null) continue;   // 未知备注不入矩阵（原实现落在无所属行的「|计划性」键，行定义中不存在该行）
            var urgencyKey = UrgencyLevelKeys.ToKey(s.UrgencyLevel) ?? "";
            var inMatrixColumns = urgencyColumnSet.Contains(urgencyKey);
            var planStatus = s.PlanStatus is int ps ? (MaterialPlanStatus)ps : MaterialPlanStatus.NotPlanned;

            // 按量分流的行（2026-09-17 用户决策）：执行档两行（「原料未至」分解 未购 / 在途）+
            // 完善档「已计划」单行（取值 = 未购量 + 在途量）+ 完善档「部分采购」（**仅成购矩阵**表达）。
            // 该批工单「原料未至」的构成与执行档完全同源，且可能含外购成品 → 成购矩阵须同步展示，
            // 否则「已计划」行会被误读为「全是原料需求」（原单行取 CalcPending 的误导，2026-09-17 用户指出）。
            var isExecuteRow = splitRows && remarkKey == RawMaterialLockRemarkKeys.ExecutePlan;
            var isImprovePlannedRow = splitRows
                && remarkKey == RawMaterialLockRemarkKeys.ImprovePlan
                && planStatus is MaterialPlanStatus.Satisfied or MaterialPlanStatus.Excess;
            // 完善档「部分」子档 = 已发生部分采购的工单 → 成购矩阵须有专门展示位（2026-09-17 用户决策：
            // 「未完整」含 未计划 + 部分，其中真正在外购中体现的只有「部分采购」）；
            // ⚠️ 其**待投料**侧口径不变，仍落「完善·未完整」行（下方基础逻辑），故本块**不 continue**。
            var isImprovePartialRow = splitRows
                && remarkKey == RawMaterialLockRemarkKeys.ImprovePlan
                && planStatus is MaterialPlanStatus.Partial;
            if (isExecuteRow || isImprovePlannedRow || isImprovePartialRow)
            {
                // 「原料未至」五分解量（与下钻弹窗 <c>GetPendingOrderDetailsAsync</c> 同源：同一批私有助手方法）
                var unpurchased = RawMaterialPendingHelper.CalcUnpurchasedWeight(s.PiercingPlanWeight, s.PiercingSubOutWeight,
                    s.SemiPlanWeight, s.SemiOrderWeight, s.FinishPlanWeight, s.FinishOrderWeight);
                // 成购两态（成品未购 / 成品在途）
                var finishUnpurchased = RawMaterialPendingHelper.CalcFinishUnpurchasedWeight(s.FinishPlanWeight, s.FinishOrderWeight);
                var finishInTransit = RawMaterialPendingHelper.CalcFinishInTransitWeight(s.FinishOrderWeight, s.FinishInWeight);
                // ⚠️ 原料侧未购量（2026-09-17 修正，用户拍板「原料表剔除成品采购」）：
                //    未购量 = 圆棒穿孔缺口 + 荒管缺口 + **成品缺口**，其中成品档与成购矩阵的「成品未购量」**同源同值**。
                //    待投料矩阵（原料表）若仍取全额未购量，会与成购矩阵重复计量同一份成品缺口（两表合计 = 原料未至 + 成品未购量）
                //    → 原料表未购侧一律取下式；成品档由成购矩阵单独表达。
                //    修正后不变式：原料侧未购 + 在途 + 成品未购 + 成品在途 ≡ 原料未至（四分解正交，两矩阵之和守恒）。
                var rawUnpurchased = unpurchased - finishUnpurchased;

                if (isExecuteRow)
                {
                    var inTransit = RawMaterialPendingHelper.CalcInTransitWeight(
                        RawMaterialPendingHelper.CalcPlanWeight(s.PiercingPlanWeight, s.SemiPlanWeight, s.FinishPlanWeight),
                        RawMaterialPendingHelper.CalcAvailableWeight(s.PiercingSubInWeight, s.SemiInWeight, s.FinishInWeight),
                        unpurchased, finishInTransit);
                    // 按量分流：未购量 > 0 落「未购」行、在途量 > 0 落「在途」行。
                    // ⚠️ 同一工单可同时落两行（两量各自 > 0 时），但重量不重复计——原料侧未购 + 在途 + 成品未购 + 成品在途 ≡ 原料未至（残差定义保证）；
                    //    「N 工单」为**该格对应口径**的条数（未购行 = 未购量 > 0 的工单数，在途行 = 在途量 > 0 的工单数），故两行条数之和可能 > 该档工单总数。
                    // ⚠️ 「在途」数值**排除外购（成品在途）**（2026-09-17 用户口径）：成品「已下单未到货」不计入在途，
                    //    该部分由成购矩阵（外购成品）单独表达，两者互补不重复。
                    if (rawUnpurchased > 0m)
                    {
                        var unpurchasedCell = GetMatrixCell(matrix, RawMaterialLockMatrixRows.ExecutePlanUnpurchased, urgencyKey);
                        unpurchasedCell.Count++;
                        unpurchasedCell.PendingWeight += rawUnpurchased;
                    }
                    var transitCell = GetMatrixCell(matrix, RawMaterialLockMatrixRows.ExecutePlanInTransit, urgencyKey);
                    if (inTransit > 0m)
                    {
                        transitCell.Count++;
                        transitCell.PendingWeight += inTransit;
                    }
                    // 成购（外购成品）与本组两行同键：成品未购（成品计划 − 成品已采购，显著门控）挂「未购」行、
                    // 成品在途（已采购未到货）挂「在途」行；含「单一成品采购」。
                    var purchaseUnpurchasedCell = GetMatrixCell(matrix, RawMaterialLockMatrixRows.ExecutePlanUnpurchased, urgencyKey);
                    purchaseUnpurchasedCell.PurchaseCount += finishUnpurchased > 0m ? 1 : 0;
                    purchaseUnpurchasedCell.PurchaseWeight += finishUnpurchased;
                    transitCell.PurchaseCount += finishInTransit > 0m ? 1 : 0;
                    transitCell.PurchaseWeight += finishInTransit;
                    if (inMatrixColumns && (rawUnpurchased > 0m || inTransit > 0m || finishUnpurchased > 0m || finishInTransit > 0m))
                        matrixOrderIds.Add(s.WorkOrderId);
                    continue;
                }

                if (isImprovePlannedRow)
                {
                    // 完善档「已计划」**单行两量之和**：待投料格 = 原料侧未购量 + 在途量、成购格 = 成品未购量 + 成品在途量，
                    // 按量 > 0 计「N 工单」（两量同 > 0 也只计 1 单，与该格「工单数」语义一致）。
                    // ⚠️ 待投料侧取**原料侧**未购量（同执行档未购行，2026-09-17 修正）→ 两格之和 ≡ 原料未至，不重复计量成品缺口。
                    var plannedInTransit = RawMaterialPendingHelper.CalcInTransitWeight(
                        RawMaterialPendingHelper.CalcPlanWeight(s.PiercingPlanWeight, s.SemiPlanWeight, s.FinishPlanWeight),
                        RawMaterialPendingHelper.CalcAvailableWeight(s.PiercingSubInWeight, s.SemiInWeight, s.FinishInWeight),
                        unpurchased, finishInTransit);
                    var pendingTotal = rawUnpurchased + plannedInTransit;
                    var purchaseTotal = finishUnpurchased + finishInTransit;
                    var plannedCell = GetMatrixCell(matrix, RawMaterialLockMatrixRows.ImprovePlanPlanned, urgencyKey);
                    if (pendingTotal > 0m)
                    {
                        plannedCell.Count++;
                        plannedCell.PendingWeight += pendingTotal;
                    }
                    if (purchaseTotal > 0m)
                    {
                        plannedCell.PurchaseCount++;
                        plannedCell.PurchaseWeight += purchaseTotal;
                    }
                    if (inMatrixColumns && (pendingTotal > 0m || purchaseTotal > 0m))
                        matrixOrderIds.Add(s.WorkOrderId);
                    continue;
                }

                // 完善档「部分」子档：**只累加成购格**（待投料侧口径不变，继续走下方基础逻辑落「完善·未完整」行）
                var partialPurchaseTotal = finishUnpurchased + finishInTransit;
                if (partialPurchaseTotal > 0m)
                {
                    var partialCell = GetMatrixCell(matrix, RawMaterialLockMatrixRows.ImprovePlanPartialPurchase, urgencyKey);
                    partialCell.PurchaseCount++;
                    partialCell.PurchaseWeight += partialPurchaseTotal;
                    if (inMatrixColumns) matrixOrderIds.Add(s.WorkOrderId);
                }
            }

            var rowKey = RawMaterialLockMatrixRows.ResolveRowKey(s.RawMaterialLockRemark, splitRows);
            if (rowKey == null) continue;
            var cell = GetMatrixCell(matrix, rowKey, urgencyKey);
            if (!RawMaterialPendingHelper.IsSingleFinishPurchase(s.FinishPlanWeight, s.PiercingPlanWeight, s.SemiPlanWeight))
            {
                cell.Count++;
                cell.PendingWeight += ProductionSummaryHelper.CalcPending(
                    s.TotalWeight, s.FinishPlanWeight, s.FinishInWeight, s.InputWeight, s.FlowOutputRatio, s.RawMaterialLockRemark, rawRatio);
                if (inMatrixColumns) matrixOrderIds.Add(s.WorkOrderId);
            }
            // 成购仅 ExecutePlan 工单（非拆行模式下矩阵结构保留该行，其余行恒为 0）
            if (rowKey == RawMaterialLockRemarkKeys.ExecutePlan)
            {
                if (inMatrixColumns && s.FinishPlanWeight > 0) matrixOrderIds.Add(s.WorkOrderId);
                cell.PurchaseCount += s.FinishPlanWeight > 0 ? 1 : 0;
                cell.PurchaseWeight += Math.Max(0m, s.FinishPlanWeight - s.FinishInWeight);
            }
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
    /// 「原料需求」矩阵单元格下钻（2026-09-17 用户指定）：该格（字 × 计划性）对应的工单清单。
    /// 取数口径与矩阵格严格同源：
    /// - 待投料格（<paramref name="purchaseOnly"/> = false）= ScheduleStage=2 + 备注 + 计划性 + **排除「单一成品采购」**（同 <c>GetPendingSummaryAsync</c> 的 Count/PendingWeight）；
    /// - 成购格（<paramref name="purchaseOnly"/> = true）= 上述 + **成品采购计划量 &gt; 0**（含单一成品采购，同 PurchaseCount/PurchaseWeight）。
    /// - 「现用料计划」过滤**按档位区分（2026-09-17 修正）**：
    ///   · **完善用料计划** = 用料计划尚未编好 → 未完整行列 未计划/部分、已计划行列 满足/超量、部分采购行列 部分
    ///     （三行互斥且并集 = 该档全量）；
    ///   · **执行用料计划** = 不做状态过滤，该格工单全部列出。
    ///   ⚠️ 历史教训：曾对两档套用同一过滤 → 真库 ExecutePlan 的 ScheduleStage=2 工单用料计划态**全部为「满足(60)/超量(32)」、零条未计划/部分** → 执行档弹窗恒空（用户报「显示无数据」）。
    /// - **拆分伪键（2026-09-17）**：<c>remarkKey</c> 亦可为
    ///   <c>ImprovePlanIncomplete</c>（经 <c>ToRemarkKey</c> + <c>ToPlanStatuses</c> 归一）与四个**按量分流**伪键
    ///   <c>ImprovePlanPlanned</c> / <c>ImprovePlanPartialPurchase</c> / <c>ExecutePlanUnpurchased</c> / <c>ExecutePlanInTransit</c>
    ///   （归一为所属档备注 + **按该格对应量 &gt; 0 过滤**：未购行 → 未购量（成购 = 成品未购量）、在途行 → 在途量（成购 = 成品在途量）、
    ///   已计划行 → 未购量 + 在途量（成购 = 成品未购量 + 成品在途量）、部分采购行 → 仅成购口径同「已计划」）。
    ///   ⚠️ 四伪键**不排除**「单一成品采购」（其「成品未购 / 成品在途」正是该行要表达的口径，且成购矩阵挂同一行键）。
    ///   ⚠️「部分采购」行的**待投料侧不存在**（该行只在成购矩阵渲染、格值恒 0）→ 显式返回空清单，
    ///      保持「格显示 0 ⟺ 下钻无数据」不变式。
    /// 字段来源：工单标识与基础数据取执行读模型（与矩阵同源），用料计划侧（满足率/用料态/占比/理论截止投料日）取用料计划总览读模型（与「工单用料」页同源）。
    /// 原料未至的四个分解量（未购量 / 在途量 / 成品未购量 / 成品在途量）由**同一批私有助手方法**算出，与矩阵格逐格一致；
    /// 弹窗吨位取「本档关键量」（完善·未完整行 = 理论缺少量；完善·已计划 / 部分采购行与执行两行 = 未购量 / 在途量；
    /// 成购四行 = 成品未购量 / 成品在途量），由前端按列形态选取。
    /// </summary>
    public async Task<List<PendingMaterialOrderDto>> GetPendingOrderDetailsAsync(string remarkKey, string urgencyKey, bool purchaseOnly)
    {
        var rawRatioMap = await _configService.GetConfigMapAsync("ProcessingDiscount");
        var rawRatio = rawRatioMap.GetValueOrDefault("RawMaterialRatio", 1.1m);

        // 行键归一：拆行伪键 → 所属档备注 Key + 「现用料计划」限定档（按量分流四伪键 → 不限 / 部分采购 → 仅「部分」）
        var actualRemarkKey = RawMaterialLockMatrixRows.ToRemarkKey(remarkKey);
        var planStatusFilter = RawMaterialLockMatrixRows.ToPlanStatuses(remarkKey);
        // 按量分流伪键：执行用料计划（未购 / 在途）+ 完善档「已计划」（两量之和）+ 完善档「部分采购」（仅成购）
        var isUnpurchasedRow = string.Equals(remarkKey, RawMaterialLockMatrixRows.ExecutePlanUnpurchased, StringComparison.Ordinal);
        var isInTransitRow = string.Equals(remarkKey, RawMaterialLockMatrixRows.ExecutePlanInTransit, StringComparison.Ordinal);
        var isPlannedRow = string.Equals(remarkKey, RawMaterialLockMatrixRows.ImprovePlanPlanned, StringComparison.Ordinal);
        var isPartialPurchaseRow = string.Equals(
            remarkKey, RawMaterialLockMatrixRows.ImprovePlanPartialPurchase, StringComparison.Ordinal);
        // 按量分流行**不排除**「单一成品采购」（其两量正是该行要表达的口径，且成购矩阵挂同一行键）
        var isQuantitySplitRow = isUnpurchasedRow || isInTransitRow || isPlannedRow || isPartialPurchaseRow;

        var execQuery = _context.Set<WorkOrderExecutionSummary>().AsNoTracking()
            .Where(e => e.ScheduleStage == 2 && e.RawMaterialLockRemark == actualRemarkKey);
        if (!string.IsNullOrEmpty(urgencyKey))
            execQuery = execQuery.Where(e => e.UrgencyLevel == urgencyKey);
        if (purchaseOnly)
            execQuery = execQuery.Where(e => e.FinishPlanWeight > 0);
        else if (!isQuantitySplitRow)
            execQuery = execQuery.Where(e => !(e.FinishPlanWeight > 0
                && e.PiercingPlanWeight <= 0 && e.SemiPlanWeight <= 0));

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
            // 「现用料计划」限定（完善档：未完整 = 未计划/部分，已计划 = 满足/超量；执行档 = null 不过滤）
            if (planStatusFilter != null && !planStatusFilter.Contains(planStatus))
                continue;

            // 「原料未至」五分解量（与矩阵格同源：同一批助手方法）
            var unpurchased = RawMaterialPendingHelper.CalcUnpurchasedWeight(r.e.PiercingPlanWeight, r.e.PiercingSubOutWeight,
                r.e.SemiPlanWeight, r.e.SemiOrderWeight, r.e.FinishPlanWeight, r.e.FinishOrderWeight);
            var finishUnpurchased = RawMaterialPendingHelper.CalcFinishUnpurchasedWeight(r.e.FinishPlanWeight, r.e.FinishOrderWeight);
            var finishInTransit = RawMaterialPendingHelper.CalcFinishInTransitWeight(r.e.FinishOrderWeight, r.e.FinishInWeight);
            // 原料侧未购量 = 未购量 − 成品未购量（成品档由成购矩阵表达，2026-09-17 修正；与矩阵格同口径）
            var rawUnpurchased = unpurchased - finishUnpurchased;
            var inTransit = RawMaterialPendingHelper.CalcInTransitWeight(
                RawMaterialPendingHelper.CalcPlanWeight(r.e.PiercingPlanWeight, r.e.SemiPlanWeight, r.e.FinishPlanWeight),
                RawMaterialPendingHelper.CalcAvailableWeight(r.e.PiercingSubInWeight, r.e.SemiInWeight, r.e.FinishInWeight),
                unpurchased, finishInTransit);

            // 拆行格：只列该格数值 > 0 的工单（与矩阵「N 工单」计数同口径）
            // ⚠️ 待投料侧「未购」一律取**原料侧**未购量（未购量 − 成品未购量），与矩阵格同口径（2026-09-17 修正）
            if (isUnpurchasedRow && !(purchaseOnly ? finishUnpurchased > 0m : rawUnpurchased > 0m)) continue;
            if (isInTransitRow && !(purchaseOnly ? finishInTransit > 0m : inTransit > 0m)) continue;
            // 完善·已计划（单行两量之和）：待投料侧 = 原料侧未购量 + 在途量、成购侧 = 成品未购量 + 成品在途量
            if (isPlannedRow && !(purchaseOnly
                    ? finishUnpurchased + finishInTransit > 0m
                    : rawUnpurchased + inTransit > 0m)) continue;
            // 完善·部分采购：仅成购口径（同「已计划」行）；该行待投料侧不存在（矩阵不渲染、格值恒 0）→ 一律不列
            if (isPartialPurchaseRow && !(purchaseOnly && finishUnpurchased + finishInTransit > 0m)) continue;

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
                // 理论补料量 = 本行**矩阵格同源**待投料量（质量补料行 = 按流转比缺口折算、不减已投料）
                TheoryReplenishWeight = ProductionSummaryHelper.CalcPending(
                    r.e.TotalWeight, r.e.FinishPlanWeight, r.e.FinishInWeight, r.e.InputWeight,
                    r.e.FlowOutputRatio, r.e.RawMaterialLockRemark, rawRatio),
                UnpurchasedWeight = rawUnpurchased,
                InTransitWeight = inTransit,
                FinishUnpurchasedWeight = finishUnpurchased,
                FinishInTransitWeight = finishInTransit,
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
}
