using System.Linq.Expressions;
using MES.Core.Helpers;
using MES.Data.Entities.WorkOrder;

namespace MES.Services.Helpers;

/// <summary>
/// 「投料执行实况」口径表达式的唯一实现（2026-11-10 由 <c>WorkOrderExecutionService</c> G4 抽为共享）。
///
/// 消费方：
/// · <c>WorkOrderExecutionService</c>（查询工单执行 G4 明细列排序/三率筛选）；
/// · <c>WorkOrderService</c>（工单用料页 11 列排序 + 内存回填）。
///
/// ⚠️ 全部为实体列求和/内联三元，EF 可翻译；**禁用 <c>Math.Max</c>、<c>Expression.Invoke</c>、BlockExpression**。
/// ⚠️ 修改公式时两侧（排序表达式 + 内存 <c>*Func</c>）自动同步（同一表达式树），无需再手工对齐。
/// ⚠️ 与 <c>WorkOrderExecutionSummaryDto</c> 的计算属性保持同口径；与 <c>WorkOrderListDto.UnpurchasedWeight</c>
///    的「显著门控」口径**有意不同**（后者供用料矩阵，勿互改）。
/// </summary>
public static class MaterialPlanExecutionExpressions
{
    /// <summary>计划-投料总重 = 穿孔 + 荒管 + 成品 三档计划量之和</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> PlanTotalWeight =
        x => x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight;

    /// <summary>计划-已购量 = 三档已下单量之和（穿孔委外量 + 荒管采购量 + 成品采购量）；
    /// 2026-12-30 补：无用料计划（三档计划量之和 ≤ 0）时置 0（同 DTO.PlanOrderedWeight）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> PlanOrderedWeight =
        x => x.PiercingPlanWeight + x.SemiPlanWeight + x.FinishPlanWeight > 0m
            ? x.PiercingSubOutWeight + x.SemiOrderWeight + x.FinishOrderWeight
            : 0m;

    /// <summary>实购量 = 三档实购重量之和（2026-12-30 起，与用料计划无关；同 DTO.ActualOrderWeight）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> ActualOrderWeight =
        x => x.PiercingActualOrderWeight + x.SemiActualOrderWeight + x.FinishActualOrderWeight;

    /// <summary>已购-到料 = 三档到货量之和</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> ArrivedTotalWeight =
        x => x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight;

    /// <summary>未购量（kg）= 服务端落库的 <c>UnpurchasedWeight</c>（2026-12-31 起按计划口径：Σ三档 Max0(计划重量 − 已购重量)，无计划为 0；同 DTO.UnpurchasedWeight）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> PlanUnpurchasedWeight =
        x => x.UnpurchasedWeight;

    /// <summary>已购-未到 = 三档待回收/未到货量之和</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> OrderedPendingWeight =
        x => x.PiercingSubPendingWeight + x.SemiPendingWeight + x.FinishPendingWeight;

    /// <summary>生产领用-到料未出库 = 三档计划未出库量之和（2026-11-25 起各档 = 到料批在库剩余重量）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> ArrivedPendingOutWeight =
        x => x.PiercingPendingOutWeight + x.SemiPendingOutWeight + x.FinishPendingOutWeight;

    /// <summary>非生产领用出库 = 三档「到料批上除生产领料外的出库」之和（销售/退货/委外/其它）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> NonPickOutTotalWeight =
        x => x.PiercingNonPickOutWeight + x.SemiNonPickOutWeight + x.FinishNonPickOutWeight;

    /// <summary>到料出库-未开卡 = 三档本工单未开卡之和</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> OutSelfUnopenedTotalWeight =
        x => x.PiercingOutSelfUnopenedWeight + x.SemiOutSelfUnopenedWeight + x.FinishOutSelfUnopenedWeight;

    /// <summary>到料出库-未开卡被挪用 = 三档挪用其它未开卡之和</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> OutOtherUnopenedTotalWeight =
        x => x.PiercingOutOtherUnopenedWeight + x.SemiOutOtherUnopenedWeight + x.FinishOutOtherUnopenedWeight;

    /// <summary>到料出库-已开卡 = 三档本工单已开卡使用之和</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> OutSelfUsedTotalWeight =
        x => x.PiercingOutSelfUsedWeight + x.SemiOutSelfUsedWeight + x.FinishOutSelfUsedWeight;

    /// <summary>到料出库-开卡被挪用 = 三档挪用其它已开卡之和</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> OutOtherUsedTotalWeight =
        x => x.PiercingOutOtherUsedWeight + x.SemiOutOtherUsedWeight + x.FinishOutOtherUsedWeight;

    /// <summary>其它投料-库料未开卡</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> InventoryUnopenedWeight =
        x => x.InventoryOutUnopenedWeight;

    /// <summary>其它投料-库料开卡</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> InventoryUsedWeight =
        x => x.InventoryOutSelfUsedWeight;

    /// <summary>其它投料-批次拆分</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> SplitInputWeight =
        x => x.SplitInputWeight;

    /// <summary>到料-未至批次 = 到料未出库 + 到料出库未开卡</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> ArrivedPendingBatchWeight =
        Add(ArrivedPendingOutWeight, OutSelfUnopenedTotalWeight);

    /// <summary>计划料-被挪用 = 未开卡被挪用 + 已开卡被挪用</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> DivertedPlanWeight =
        Add(OutOtherUnopenedTotalWeight, OutOtherUsedTotalWeight);

    /// <summary>附加-计划外已投 = 库料开卡 + 批次拆分（属「总量-批次已投」的子项）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> UnplannedUsedWeight =
        Add(InventoryUsedWeight, SplitInputWeight);

    /// <summary>附加-计划外待投 = 库料未开卡（属「总量-待投计划料」的子项）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> UnplannedPendingWeight =
        InventoryUnopenedWeight;

    /// <summary>总量-待投料 = 计划未购 + 已购未到 + 到料未出库 + 到料出库未开卡 + 库料未开卡</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> PendingInputTotalWeight =
        Add(Add(Add(Add(PlanUnpurchasedWeight, OrderedPendingWeight), ArrivedPendingOutWeight),
                OutSelfUnopenedTotalWeight), InventoryUnopenedWeight);

    /// <summary>总量-批次已投料 = 到料出库已开卡 + 库料开卡 + 批次拆分</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> TotalBatchInputWeight =
        Add(Add(OutSelfUsedTotalWeight, InventoryUsedWeight), SplitInputWeight);

    // ===== 「执行用料」5 阶段（原料侧 = 穿孔 + 荒管两档；剔除成品采购档，避免与成购块重复计量） =====

    /// <summary>阶段①计划料未购 = Max(0, 穿孔计划 − 已委外) + Max(0, 荒管计划 − 已采购)（**不门控**）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> RawPlanUnpurchasedWeight =
        x => (x.PiercingPlanWeight - x.PiercingSubOutWeight > 0m
                ? x.PiercingPlanWeight - x.PiercingSubOutWeight : 0m)
            + (x.SemiPlanWeight - x.SemiOrderWeight > 0m
                ? x.SemiPlanWeight - x.SemiOrderWeight : 0m);

    /// <summary>阶段②计划料已购未至 = 穿孔委外待回收 + 荒管采购未到货</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> RawOrderedPendingWeight =
        x => x.PiercingSubPendingWeight + x.SemiPendingWeight;

    /// <summary>阶段③计划料已至在库 = 穿孔到料未出库 + 荒管到料未出库</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> RawArrivedPendingOutWeight =
        x => x.PiercingPendingOutWeight + x.SemiPendingOutWeight;

    /// <summary>阶段④计划料已出库未开卡 = 穿孔出库未开卡 + 荒管出库未开卡（本工单）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> RawOutSelfUnopenedWeight =
        x => x.PiercingOutSelfUnopenedWeight + x.SemiOutSelfUnopenedWeight;

    /// <summary>
    /// 阶段⑤非计划料 = 库料未开卡 + 库料本工单使用（2026-12 起）。
    /// 无计划工单从采购直接投料，库料出库（含已开卡）即其来源；有计划工单自有批已在 G7 排除，口径不变。
    /// </summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> ExecutePlanUnplannedWeight =
        Add(InventoryUnopenedWeight, InventoryUsedWeight);

    // ===== 「成购（外购成品）」4 阶段（2026-12 用户决策：对齐原料侧四档流转；仅执行用料档工单） =====

    /// <summary>
    /// 成购阶段②成品已购未至 = 采购单已下未到货（<c>FinishPendingWeight</c>）。
    /// ⚠️ 阶段①未购沿用门控公式（见 <c>RawMaterialPendingHelper.CalcFinishUnpurchasedWeight</c>），
    ///    以维持「原料侧未购 + 在途 + 成品未购 + 成品在途 ≡ 原料未至」守恒不变式。
    /// </summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> FinishOrderedPendingWeight =
        x => x.FinishPendingWeight;

    /// <summary>成购阶段③成品已至在库 = 到料批在库剩余（<c>FinishPendingOutWeight</c>）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> FinishArrivedPendingOutWeight =
        x => x.FinishPendingOutWeight;

    /// <summary>
    /// 成购阶段④成品已出库未开卡 = 本工单生产领用未开卡（<c>FinishOutSelfUnopenedWeight</c>）。
    /// ⚠️ 只计生产领用出库（<c>OutboundType.ProductionPick</c>），销售/退货/委外/其它出库不计 → 「直接销售出库」天然排除。
    /// </summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> FinishOutSelfUnopenedWeight =
        x => x.FinishOutSelfUnopenedWeight;

    /// <summary>
    /// 计划外投料率(%)：定尺族按支数、整支 ROUND，非定尺按重量；库料未开卡统一×0.9。
    /// 开卡/拆分支数在服务层已按工艺卡制成倍数折算；未开卡无工艺卡按重量折算
    /// （未开卡重量 × 总支数 ÷ 总重，总重 ≤ 0 兜底回退出库支数）——与用料计划表无关。
    /// ⚠️ 2026-12-30：全局计划成品率两键已删，不再折算（与 <see cref="MaterialPlanEstimateHelper.ComputeUnplannedInputRate"/> 同口径）。
    /// ⚠️ 整支取整用 <c>Math.Floor(v + 0.5m)</c>（EF→SQL FLOOR，恒远离零），禁 <c>Math.Round(v, 0)</c>（.5 中点 C#/SQL 舍入方向不一致）。
    /// </summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> UnplannedInputRate =
        x => (x.LengthStatus == "Fixed" || x.LengthStatus == "MultiFixed")
            ? (x.TotalQuantity > 0
                ? (Math.Floor(
                        (decimal)x.InventoryOutSelfUsedQuantity + x.SplitInputQuantity
                        + 0.9m * (x.TotalWeight > 0m
                            ? x.InventoryOutUnopenedWeight * (decimal)x.TotalQuantity / x.TotalWeight
                            : (decimal)x.InventoryOutUnopenedQuantity)
                        + 0.5m)
                   / x.TotalQuantity * 100m)
                : 0m)
            : (x.TotalWeight > 0m
                ? ((x.InventoryOutSelfUsedWeight + x.SplitInputWeight + 0.9m * x.InventoryOutUnopenedWeight)
                   / x.TotalWeight * 100m)
                : 0m);

    /// <summary>
    /// 被挪用投料率(%) = 被挪用的重量 ÷ 实购量(kg) × 实购成品比（2026-12-30 起）；
    /// 实购量 ≤ 0 → 0。与 <see cref="MaterialPlanEstimateHelper.ComputeDivertedInputRate"/> 同口径。
    /// </summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> DivertedInputRate =
        x => (x.PiercingActualOrderWeight + x.SemiActualOrderWeight + x.FinishActualOrderWeight) > 0m
            ? ((x.PiercingOutOtherUnopenedWeight + x.PiercingOutOtherUsedWeight
                + x.SemiOutOtherUnopenedWeight + x.SemiOutOtherUsedWeight
                + x.FinishOutOtherUnopenedWeight + x.FinishOutOtherUsedWeight)
               / (x.PiercingActualOrderWeight + x.SemiActualOrderWeight + x.FinishActualOrderWeight)
               * (x.ActualMaterialPlanRate ?? 0m))
            : 0m;

    /// <summary>
    /// 未投料·计划外折算率(%)（工单总重量 ≤ 0 → 0）：库料未开卡重量 × 0.9 ÷ 工单总重量 × 100
    /// （2026-12-30 起统一重量口径；与 <see cref="MaterialPlanEstimateHelper.ComputeUnopenedPendingRate"/> 同口径）。
    /// </summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> UnopenedPendingRate =
        x => x.TotalWeight > 0m
            ? x.InventoryOutUnopenedWeight * MaterialPlanEstimateHelper.UnopenedConfidenceFactor
              / x.TotalWeight * 100m
            : 0m;

    /// <summary>
    /// 委外制成比(%) 单值 = 生产侧 <c>SubProdMadeRatio</c>，无生产侧取检验侧 <c>SubInspMadeRatio</c>（链源头单），均可空→0。
    /// 未完成时取计划目标量、完成后取实际回收合格量（已在服务端落库时替换）；单值不求和，避免多单累加超 100%。
    /// ⚠️ 2026-12-08：删除「未开卡委外制成比(D)」与「开卡委外制成比」——委外增值只经本单值计一次，
    /// 批次侧「委外制成品为前端」的批次工单流转比已在服务端整批跳过，天然不重复。
    /// </summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> EffectiveSubProdMadeRatio =
        ComposeEffectiveSubProdMadeRatio();

    /// <summary>已投量-非批次（kg）= 订单成品免检转入重量 <c>OrderExemptTransferWeight</c> + 委外制成品已发原料重（三档 <c>XxxSubMfgRawWeight</c> 之和）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> NonBatchInputWeight =
        ComposeNonBatchInputWeight();

    /// <summary>已投料总量（kg）= 有批次计划内(到料出库已开卡) + 有批次非计划(库料开卡+批次拆分) + 非批次(订单成品免检转入重+委外已发原料重)</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> TotalInputWeight =
        Add(Add(OutSelfUsedTotalWeight, UnplannedUsedWeight), NonBatchInputWeight);

    /// <summary>非批次料流转比(%) = 委外制成比(E) + 订单成品免检转入工单比(S)（已投料流转比的非批次分量）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> NonBatchFlowRatio =
        ComposeNonBatchFlowRatio();

    /// <summary>已投料流转比(%) = 批次料流转比(工单流转比 F) + 非批次料流转比(E+S)</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> InputFlowRatio =
        ComposeInputFlowRatio();

    /// <summary>待投料流转比(%) = 未投料·计划内折算率(R) + 库料未开卡折算率(U)</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> PendingFlowRatio =
        ComposePendingFlowRatio();

    /// <summary>
    /// 估算投料总比(%) = 工单流转比 + 订单成品免检转入工单比(S) + 未投料·计划内折算率(R) + 未投料·计划外折算率(U) + 委外制成比(E)，钳制到 [0, 999]。
    /// 组合实现见 <see cref="ComposeEstimatedInputRatio"/>。
    /// ⚠️ 2026-11-13 第二轮改为「已投料比 + 未投料比」；计划外投料率 / 被挪用投料率仍为独立展示列，不参与本式。
    /// ⚠️ 2026-12-05：B 的剩余计划只扣「非生产领用出库」；委外已发原料是其中分支，不再重复扣 SubMfgRaw。
    /// ⚠️ 2026-12-08：委外制成比单值计入；工单流转比已剔除委外前链批次产出，委外增值只计一次。
    /// </summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> EstimatedInputRatio =
        ComposeEstimatedInputRatio();

    /// <summary>
    /// 用投料核查（0 =「-」正常，1 = 疑问）：<see cref="PendingInputTotalWeight"/> &gt; 0 且
    /// （工单流转状态 = 满足(2)/超量(3) 或 工单关注 = 工单完成(1)）→ 1，否则 0。
    /// 语义：账上还挂着未投完的料，但生产侧已宣称不再需要投料 → 数据矛盾，需人工核查。
    /// ⚠️ 与 <c>WorkOrderExecutionSummaryDto.PlanInputConsistency</c> 计算属性同口径。
    /// </summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, int>> PlanInputConsistency =
        ComposePlanInputConsistency();

    // ===== 内存回填用编译委托（与上方表达式树同源，杜绝两套公式漂移） =====

    public static readonly Func<WorkOrderExecutionSummary, decimal> PlanUnpurchasedWeightFunc = PlanUnpurchasedWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> ActualOrderWeightFunc = ActualOrderWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> OrderedPendingWeightFunc = OrderedPendingWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> ArrivedPendingBatchWeightFunc = ArrivedPendingBatchWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> ArrivedPendingOutWeightFunc = ArrivedPendingOutWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> OutSelfUnopenedTotalWeightFunc = OutSelfUnopenedTotalWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> DivertedPlanWeightFunc = DivertedPlanWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> OutOtherUnopenedTotalWeightFunc = OutOtherUnopenedTotalWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> OutOtherUsedTotalWeightFunc = OutOtherUsedTotalWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> UnplannedUsedWeightFunc = UnplannedUsedWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> UnplannedPendingWeightFunc = UnplannedPendingWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> PendingInputTotalWeightFunc = PendingInputTotalWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> TotalBatchInputWeightFunc = TotalBatchInputWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> InventoryUnopenedWeightFunc = InventoryUnopenedWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> RawPlanUnpurchasedWeightFunc = RawPlanUnpurchasedWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> RawOrderedPendingWeightFunc = RawOrderedPendingWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> RawArrivedPendingOutWeightFunc = RawArrivedPendingOutWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> RawOutSelfUnopenedWeightFunc = RawOutSelfUnopenedWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> ExecutePlanUnplannedWeightFunc = ExecutePlanUnplannedWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> FinishOrderedPendingWeightFunc = FinishOrderedPendingWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> FinishArrivedPendingOutWeightFunc = FinishArrivedPendingOutWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> FinishOutSelfUnopenedWeightFunc = FinishOutSelfUnopenedWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> PlanMaterialInputWeightFunc = OutSelfUsedTotalWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> EffectiveSubProdMadeRatioFunc = EffectiveSubProdMadeRatio.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> NonBatchInputWeightFunc = NonBatchInputWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> TotalInputWeightFunc = TotalInputWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> InputFlowRatioFunc = InputFlowRatio.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> PendingFlowRatioFunc = PendingFlowRatio.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> EstimatedInputRatioFunc = EstimatedInputRatio.Compile();
    public static readonly Func<WorkOrderExecutionSummary, int> PlanInputConsistencyFunc = PlanInputConsistency.Compile();

    /// <summary>用同一参数实例拼装「用投料核查」表达式（复用 <see cref="PendingInputTotalWeight"/> 子表达式）。</summary>
    public static Expression<Func<WorkOrderExecutionSummary, int>> ComposePlanInputConsistency()
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var pending = ReplaceParameter(PendingInputTotalWeight, param);
        var flowStatus = Expression.Property(param, nameof(WorkOrderExecutionSummary.FlowStatus));
        var scheduleStage = Expression.Property(param, nameof(WorkOrderExecutionSummary.ScheduleStage));
        // ⚠️ 表达式树不支持模式匹配（is 2 or 3），一律用 == 短路或；禁 Math.Max
        var body = Expression.Condition(
            Expression.AndAlso(
                Expression.GreaterThan(pending, Expression.Constant(0m)),
                Expression.OrElse(
                    Expression.OrElse(
                        Expression.Equal(flowStatus, Expression.Constant(2)),
                        Expression.Equal(flowStatus, Expression.Constant(3))),
                    Expression.Equal(scheduleStage, Expression.Constant(1)))),
            Expression.Constant(1),
            Expression.Constant(0));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, int>>(body, param);
    }

    /// <summary>
    /// 用投料核查筛选谓词（EF 可翻译）：<c>PlanInputConsistency == value</c>。
    /// 供 <c>WorkOrderService</c> 关联子查询筛选使用（表达式树作为 lambda 常量传入 <c>Queryable.Where</c>）。
    /// </summary>
    public static Expression<Func<WorkOrderExecutionSummary, bool>> PlanInputConsistencyIs(int value)
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var body = Expression.Equal(ReplaceParameter(PlanInputConsistency, param), Expression.Constant(value));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, bool>>(body, param);
    }

    /// <summary>
    /// 「估算投料总比 &lt; 阈值」筛选谓词（EF 可翻译）：供「完善用料 / 质量补料」列表联动使用。
    /// 语义等价于「粗略补料量 &gt; 0」（工单总重&gt;0、投料倍率&gt;0 时，Max(0, 1 − 估算比/100) &gt; 0 ⟺ 估算比 &lt; 100）。
    /// </summary>
    public static Expression<Func<WorkOrderExecutionSummary, bool>> EstimatedInputRatioBelow(decimal threshold)
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var body = Expression.LessThan(
            ReplaceParameter(EstimatedInputRatio, param),
            Expression.Constant(threshold));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, bool>>(body, param);
    }

    /// <summary>
    /// 「重量表达式 &gt; 0」筛选谓词（EF 可翻译）：供「执行用料 5 阶段」列表联动使用。
    /// 把阶段量表达式（如 <see cref="RawPlanUnpurchasedWeight"/>）转为「该阶段量 &gt; 0」的布尔谓词，
    /// 与矩阵格「取量 &gt; 0 才计入」的判定严格同源。
    /// </summary>
    public static Expression<Func<WorkOrderExecutionSummary, bool>> WeightGreaterThanZero(
        Expression<Func<WorkOrderExecutionSummary, decimal>> weightExpression)
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var body = Expression.GreaterThan(
            ReplaceParameter(weightExpression, param), Expression.Constant(0m));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, bool>>(body, param);
    }

    /// <summary>
    /// 用同一参数实例拼装「估算投料总比」表达式（EF 不支持带局部变量的 BlockExpression，
    /// 故以参数替换方式复用剩余计划 / 计划外 / 委外制成三个子表达式，保持与 DTO 计算属性逐位同口径）。
    /// 公式 = 工单流转比 + 订单成品免检转入工单比(可空→0)
    ///        + 未投料·计划内折算率(R) + 计划外未开卡率 + 委外制成比(E)。
    /// R 见 <see cref="BuildRemainingPlanRate"/>：未购料成品比 + 已购未投料成品比（两落库列之和）。
    /// ⚠️ 2026-12-05：B 的剩余计划只扣「非生产领用出库」（委外已发原料是其中分支，不再重复扣 SubMfgRaw）。
    /// ⚠️ 2026-12-08：委外制成比单值计入；工单流转比已剔除委外前链批次产出，委外增值只计一次。
    /// </summary>
    public static Expression<Func<WorkOrderExecutionSummary, decimal>> ComposeEstimatedInputRatio()
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var remainingPlanRate = BuildRemainingPlanRate(param);
        // decimal? → 0m：HasValue ? Value : 0m（禁 Expression.Invoke，EF 无法翻译）
        var exemptTransferRatio = NullableDecimalAsZero(param, nameof(WorkOrderExecutionSummary.OrderExemptTransferRatio));
        var value = Expression.Add(
            Expression.Add(
                Expression.Add(
                    Expression.Add(
                        Expression.Property(param, nameof(WorkOrderExecutionSummary.FlowOutputRatio)),
                        exemptTransferRatio),
                    remainingPlanRate),
                ReplaceParameter(UnopenedPendingRate, param)),
            ReplaceParameter(EffectiveSubProdMadeRatio, param));
        var body = Expression.Condition(
            Expression.GreaterThan(value, Expression.Constant(999m)),
            Expression.Constant(999m),
            Expression.Condition(
                Expression.LessThan(value, Expression.Constant(0m)),
                Expression.Constant(0m),
                value));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, decimal>>(body, param);
    }

    /// <summary>
    /// 委外制成比(%) 单值表达式（EF 可翻译）= 生产侧 <c>SubProdMadeRatio</c>（有值优先），
    /// 否则检验侧 <c>SubInspMadeRatio</c>；均可空→0。
    /// 完成态「实际回收量替换计划量」已在服务端落库时写入字段，本表达式不再按回收状态重算（防多单求和超 100%）。
    /// </summary>
    public static Expression<Func<WorkOrderExecutionSummary, decimal>> ComposeEffectiveSubProdMadeRatio()
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var prodProp = Expression.Property(param, nameof(WorkOrderExecutionSummary.SubProdMadeRatio));
        var prodHasValue = Expression.Property(prodProp, nameof(Nullable<decimal>.HasValue));
        var prod = NullableDecimalAsZero(param, nameof(WorkOrderExecutionSummary.SubProdMadeRatio));
        var insp = NullableDecimalAsZero(param, nameof(WorkOrderExecutionSummary.SubInspMadeRatio));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, decimal>>(
            Expression.Condition(prodHasValue, prod, insp), param);
    }

    /// <summary>
    /// 已投量-非批次（kg）= 订单成品免检转入重量 <c>OrderExemptTransferWeight</c> + 委外制成品已发原料重（三档之和）。
    /// 免检转入 = 备料成品区/外来成品待分流区的成品免检转入订单成品区，视为直接交付本工单、未经生产批次投料。
    /// 委外制成品已发原料重取发出原料实物重（投入口径）：仓库来料有归属工单、以
    /// <c>SubcontractManufacturingOut</c> 出库生产但不开卡。源批本身是委外回收批的按链去重**不计**，
    /// 回收成品再投料开卡的部分**不计**，避免重复计量。
    /// </summary>
    public static Expression<Func<WorkOrderExecutionSummary, decimal>> ComposeNonBatchInputWeight()
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var exemptTransfer = Expression.Property(param, nameof(WorkOrderExecutionSummary.OrderExemptTransferWeight));
        var subMfgRaw = Expression.Add(
            Expression.Add(
                Expression.Property(param, nameof(WorkOrderExecutionSummary.PiercingSubMfgRawWeight)),
                Expression.Property(param, nameof(WorkOrderExecutionSummary.SemiSubMfgRawWeight))),
            Expression.Property(param, nameof(WorkOrderExecutionSummary.FinishSubMfgRawWeight)));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, decimal>>(
            Expression.Add(exemptTransfer, subMfgRaw), param);
    }

    /// <summary>非批次料流转比(%) = 委外制成比(E) + 订单成品免检转入工单比(S)（S 可空→0）。</summary>
    public static Expression<Func<WorkOrderExecutionSummary, decimal>> ComposeNonBatchFlowRatio()
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var d = ReplaceParameter(EffectiveSubProdMadeRatio, param);
        var s = NullableDecimalAsZero(param, nameof(WorkOrderExecutionSummary.OrderExemptTransferRatio));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, decimal>>(Expression.Add(d, s), param);
    }

    /// <summary>已投料流转比(%) = 批次料流转比(工单流转比 F) + 非批次料流转比(D+S)。</summary>
    public static Expression<Func<WorkOrderExecutionSummary, decimal>> ComposeInputFlowRatio()
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var f = Expression.Property(param, nameof(WorkOrderExecutionSummary.FlowOutputRatio));
        var nonBatch = ReplaceParameter(NonBatchFlowRatio, param);
        return Expression.Lambda<Func<WorkOrderExecutionSummary, decimal>>(Expression.Add(f, nonBatch), param);
    }

    /// <summary>待投料流转比(%) = 剩余计划折算率(R) + 库料未开卡折算率(U)。</summary>
    public static Expression<Func<WorkOrderExecutionSummary, decimal>> ComposePendingFlowRatio()
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var body = Expression.Add(BuildRemainingPlanRate(param), ReplaceParameter(UnopenedPendingRate, param));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, decimal>>(body, param);
    }

    /// <summary>
    /// 未投料·计划内折算率(R) 表达式（2026-12-31 计划口径定案，与 <see cref="MaterialPlanEstimateHelper.ComputeEstimatedPendingRate"/> 同口径）：
    /// 两落库列之和 = 未购料成品比(<c>UnpurchasedMaterialPlanRate</c>) + 已购未投料成品比(<c>PurchasedPendingMaterialPlanRate</c>)。
    /// 前者计划口径（Max0(计划用料成品比 − 实购成品比)）、后者三档实购基数，均由服务端落库；本表达式只做求和。
    /// </summary>
    private static Expression BuildRemainingPlanRate(ParameterExpression param)
        => Expression.Add(
            Expression.Property(param, nameof(WorkOrderExecutionSummary.UnpurchasedMaterialPlanRate)),
            Expression.Property(param, nameof(WorkOrderExecutionSummary.PurchasedPendingMaterialPlanRate)));

    /// <summary>构造「decimal? 属性 → 有值取 Value、否则取 0m」表达式（EF 可翻译，等价 <c>x.Prop ?? 0m</c>）。</summary>
    private static Expression NullableDecimalAsZero(ParameterExpression param, string propertyName)
    {
        var prop = Expression.Property(param, propertyName);
        return Expression.Condition(
            Expression.Property(prop, nameof(Nullable<decimal>.HasValue)),
            Expression.Property(prop, nameof(Nullable<decimal>.Value)),
            Expression.Constant(0m));
    }

    /// <summary>把两个 decimal 表达式相加（参数替换后 Add，单参数实例）。</summary>
    private static Expression<Func<WorkOrderExecutionSummary, decimal>> Add(
        Expression<Func<WorkOrderExecutionSummary, decimal>> left,
        Expression<Func<WorkOrderExecutionSummary, decimal>> right)
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var body = Expression.Add(ReplaceParameter(left, param), ReplaceParameter(right, param));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, decimal>>(body, param);
    }

    private static Expression ReplaceParameter(LambdaExpression lambda, ParameterExpression target)
        => new ParameterReplacer(lambda.Parameters[0], target).Visit(lambda.Body);

    private sealed class ParameterReplacer : ExpressionVisitor
    {
        private readonly ParameterExpression _from;
        private readonly ParameterExpression _to;

        public ParameterReplacer(ParameterExpression from, ParameterExpression to)
        {
            _from = from;
            _to = to;
        }

        protected override Expression VisitParameter(ParameterExpression node)
            => node == _from ? _to : base.VisitParameter(node);
    }
}
