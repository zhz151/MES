using System.Linq.Expressions;
using MES.Core.Enums;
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

    /// <summary>计划-已购量 = 三档已下单量之和（穿孔委外量 + 荒管采购量 + 成品采购量）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> PlanOrderedWeight =
        x => x.PiercingSubOutWeight + x.SemiOrderWeight + x.FinishOrderWeight;

    /// <summary>已购-到料 = 三档到货量之和</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> ArrivedTotalWeight =
        x => x.PiercingSubInWeight + x.SemiInWeight + x.FinishInWeight;

    /// <summary>计划-未购量（kg）= 三档 Max(0, 计划 − 已委外/已采购)（**不门控**，与 WorkOrderExecutionSummaryDto.UnpurchasedWeight 同口径）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> PlanUnpurchasedWeight =
        x => (x.PiercingPlanWeight - x.PiercingSubOutWeight > 0m
                ? x.PiercingPlanWeight - x.PiercingSubOutWeight : 0m)
            + (x.SemiPlanWeight - x.SemiOrderWeight > 0m
                ? x.SemiPlanWeight - x.SemiOrderWeight : 0m)
            + (x.FinishPlanWeight - x.FinishOrderWeight > 0m
                ? x.FinishPlanWeight - x.FinishOrderWeight : 0m);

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
    /// 计划外投料率(%)：定尺族按支数×投料倍率、成品侧按整支 ROUND，非定尺按重量；库料未开卡统一×0.9。
    /// ⚠️ 2026-11-13 起满足率改「成品侧 ÷ 工单需求」→ 本率同乘计划成品率（定尺 98 / 非定尺 94，与
    /// <see cref="MaterialPlanEstimateHelper.ComputeUnplannedInputRate"/> 代码默认值一致）。
    /// ⚠️ 表达式树读不到配置表，只能取默认常量；配置值与默认值不同时排序/筛选与内存值会有微小差异（已知）。
    /// ⚠️ 整支取整用 <c>Math.Floor(v + 0.5m)</c>（EF→SQL FLOOR，恒远离零），禁 <c>Math.Round(v, 0)</c>（.5 中点 C#/SQL 舍入方向不一致）。
    /// </summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> UnplannedInputRate =
        x => (x.LengthStatus == "Fixed" || x.LengthStatus == "MultiFixed")
            ? (x.TotalQuantity > 0
                ? (Math.Floor(
                        ((decimal)x.InventoryOutSelfUsedQuantity + x.SplitInputQuantity + 0.9m * x.InventoryOutUnopenedQuantity)
                        * (x.InputMultiple > 0 ? x.InputMultiple : 1)
                        * (MaterialPlanEstimateHelper.DefaultFixedYieldRate / 100m)
                        + 0.5m)
                   / x.TotalQuantity * 100m)
                : 0m)
            : (x.TotalWeight > 0m
                ? ((x.InventoryOutSelfUsedWeight + x.SplitInputWeight + 0.9m * x.InventoryOutUnopenedWeight)
                   * (MaterialPlanEstimateHelper.DefaultNonFixedYieldRate / 100m)
                   / x.TotalWeight * 100m)
                : 0m);

    /// <summary>被挪用投料率(%) = 生产侧 + 外购侧（各自计划重量为分母、各自满足率为乘数；计划重量≤0 该侧记 0）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> DivertedInputRate =
        x => ((x.PiercingPlanWeight + x.SemiPlanWeight) > 0m
                ? ((x.PiercingOutOtherUnopenedWeight + x.PiercingOutOtherUsedWeight
                    + x.SemiOutOtherUnopenedWeight + x.SemiOutOtherUsedWeight)
                   / (x.PiercingPlanWeight + x.SemiPlanWeight) * x.ProductionPlanRate)
                : 0m)
            + (x.FinishPlanWeight > 0m
                ? ((x.FinishOutOtherUnopenedWeight + x.FinishOutOtherUsedWeight)
                   / x.FinishPlanWeight * x.PurchasePlanRate)
                : 0m);

    /// <summary>
    /// 计划-剩余未投重量（kg）= Σ 三档 Max(0, 计划 − 本工单已开卡 − 挪用未开卡 − 挪用已开卡 − 非生产领用出库)。
    /// 三档 = 穿孔委外 / 荒管采购 / 成品采购。
    /// ⚠️ 2026-12-05：只扣「非生产领用出库」（<c>XxxNonPickOutWeight</c> 全部量）。
    /// 「委外已发原料」(<c>SubcontractManufacturingOut</c>) 本身就是非生产领用出库的一个分支，
    /// 再单独扣 <c>XxxSubMfgRawWeight</c> 会重复扣减，故不扣；它仍用于「已投料」侧
    /// (<see cref="NonBatchInputWeight"/>) 与 D 项 <see cref="SubProdUnopenedMadeRatio"/>。
    /// </summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> RemainingPlanWeight =
        x =>
            ((x.PiercingPlanWeight - x.PiercingOutSelfUsedWeight - x.PiercingOutOtherUnopenedWeight - x.PiercingOutOtherUsedWeight - x.PiercingNonPickOutWeight) > 0m
                ? (x.PiercingPlanWeight - x.PiercingOutSelfUsedWeight - x.PiercingOutOtherUnopenedWeight - x.PiercingOutOtherUsedWeight - x.PiercingNonPickOutWeight)
                : 0m)
            + ((x.SemiPlanWeight - x.SemiOutSelfUsedWeight - x.SemiOutOtherUnopenedWeight - x.SemiOutOtherUsedWeight - x.SemiNonPickOutWeight) > 0m
                ? (x.SemiPlanWeight - x.SemiOutSelfUsedWeight - x.SemiOutOtherUnopenedWeight - x.SemiOutOtherUsedWeight - x.SemiNonPickOutWeight)
                : 0m)
            + ((x.FinishPlanWeight - x.FinishOutSelfUsedWeight - x.FinishOutOtherUnopenedWeight - x.FinishOutOtherUsedWeight - x.FinishNonPickOutWeight) > 0m
                ? (x.FinishPlanWeight - x.FinishOutSelfUsedWeight - x.FinishOutOtherUnopenedWeight - x.FinishOutOtherUsedWeight - x.FinishNonPickOutWeight)
                : 0m);

    /// <summary>未投料·计划外折算率(%) = 库料未开卡重量 × 0.9 ÷ 工单总重量 × 100（工单总重量 ≤ 0 → 0）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> UnopenedPendingRate =
        x => x.TotalWeight > 0m
            ? x.InventoryOutUnopenedWeight * MaterialPlanEstimateHelper.UnopenedConfidenceFactor / x.TotalWeight * 100m
            : 0m;

    /// <summary>
    /// 未开卡委外制成比(%) = 「有效委外制成比」− 开卡委外制成比 <c>SubProdOpenedMadeRatio</c>，钳制 ≥ 0；无委外制成品单 → 0。
    /// 有效委外制成比按回收状态二分：回收未结束用计划 <c>SubProdMadeRatio</c>（可空→0）；
    /// 回收已结束（已完成/超量回收）用实际回收量 ÷ 工单需求替换（定尺族按回收成支 ÷ 工单支数，非定尺按回收成重 ÷ 工单总重）。
    /// ⚠️ 被减数是生产侧委外回厂批被本厂生产批次领用的开卡比（可空→0），不是整个工单流转比（后者含自产，用它减会低估混合工单）。
    /// 与 <see cref="MaterialPlanEstimateHelper.ComputeSubProdUnopenedMadeRatio"/> 逐位同口径。
    /// </summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> SubProdUnopenedMadeRatio =
        ComposeSubProdUnopenedMadeRatio();

    /// <summary>已投量-非批次（kg）= 订单成品免检转入重量 <c>OrderExemptTransferWeight</c> + 委外制成品已发原料重（三档 <c>XxxSubMfgRawWeight</c> 之和）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> NonBatchInputWeight =
        ComposeNonBatchInputWeight();

    /// <summary>已投料总量（kg）= 有批次计划内(到料出库已开卡) + 有批次非计划(库料开卡+批次拆分) + 非批次(订单成品免检转入重+委外已发原料重)</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> TotalInputWeight =
        Add(Add(OutSelfUsedTotalWeight, UnplannedUsedWeight), NonBatchInputWeight);

    /// <summary>非批次料流转比(%) = 未开卡委外制成比(D) + 订单成品免检转入工单比(S)（已投料流转比的非批次分量）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> NonBatchFlowRatio =
        ComposeNonBatchFlowRatio();

    /// <summary>已投料流转比(%) = 批次料流转比(工单流转比 F) + 非批次料流转比(D+S)</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> InputFlowRatio =
        ComposeInputFlowRatio();

    /// <summary>待投料流转比(%) = 剩余计划折算率(R) + 库料未开卡折算率(U)（= 估算投料总比 − 已投料流转比，恒 ≥ 0）</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> PendingFlowRatio =
        ComposePendingFlowRatio();

    /// <summary>
    /// 估算投料总比(%) = 工单流转比 + 未投料计划内折算率 + 未投料计划外折算率 + 未开卡委外制成比，钳制到 [0, 999]。
    /// ⚠️ 2026-11-13 第二轮改为「已投料比 + 未投料比」；计划外投料率 / 被挪用投料率仍为独立展示列，不参与本式。
    /// ⚠️ 2026-12-05：B 的剩余计划只扣「非生产领用出库」；委外已发原料是其中分支，不再重复扣 SubMfgRaw。
    /// D = 未开卡委外制成比单独计入；A 不含委外制成比，回收后开卡经工单流转比计一次，避免重复计量。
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
    public static readonly Func<WorkOrderExecutionSummary, decimal> FinishOrderedPendingWeightFunc = FinishOrderedPendingWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> FinishArrivedPendingOutWeightFunc = FinishArrivedPendingOutWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> FinishOutSelfUnopenedWeightFunc = FinishOutSelfUnopenedWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> PlanMaterialInputWeightFunc = OutSelfUsedTotalWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> SubProdUnopenedMadeRatioFunc = SubProdUnopenedMadeRatio.Compile();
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
    /// 语义等价于「粗略补料量 &gt; 0」（工单总重&gt;0、投料倍率&gt;0 时，Max(0, 上限 − 估算比/100) &gt; 0 ⟺ 估算比 &lt; 上限×100）。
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
    ///        + (剩余计划 ÷ 计划总重量 × 满足率，计划总量≤0→0) + 计划外未开卡率 + 未开卡委外制成比。
    /// ⚠️ 2026-12-05：B 的剩余计划只扣「非生产领用出库」（委外已发原料是其中分支，不再重复扣 SubMfgRaw）；
    /// 未开卡委外制成品仍由 D 项单独计入。A 仍不含「委外制成比」（回收后开卡经工单流转比计一次）。
    /// </summary>
    public static Expression<Func<WorkOrderExecutionSummary, decimal>> ComposeEstimatedInputRatio()
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var planTotal = ReplaceParameter(PlanTotalWeight, param);
        var remaining = ReplaceParameter(RemainingPlanWeight, param);
        var remainingPlanRate = Expression.Condition(
            Expression.GreaterThan(planTotal, Expression.Constant(0m)),
            Expression.Multiply(
                Expression.Divide(remaining, planTotal),
                Expression.Property(param, nameof(WorkOrderExecutionSummary.MaterialPlanRate))),
            Expression.Constant(0m));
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
            ReplaceParameter(SubProdUnopenedMadeRatio, param));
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
    /// 用同一参数实例拼装「未开卡委外制成比」表达式（EF 可翻译；禁 <c>Math.Max</c> / 模式匹配 / <c>Expression.Invoke</c>）。
    /// = Max(0, 有效制成比 − 开卡委外制成比)；有效制成比按回收状态二分：回收未结束用计划 <c>SubProdMadeRatio</c>（可空→0），
    /// 回收已结束用实际回收量 ÷ 工单需求（定尺族按支、非定尺按重）。被减数 <c>SubProdOpenedMadeRatio</c> 可空→0。
    /// 与 DTO 计算属性逐位同口径。
    /// </summary>
    public static Expression<Func<WorkOrderExecutionSummary, decimal>> ComposeSubProdUnopenedMadeRatio()
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");

        // 有效制成比（madeValueOrZero）
        var madeValueOrZero = BuildEffectiveMadeRatio(param);

        // Max(0, 有效制成比 − 开卡委外制成比)（被减数可空→0，生产侧回厂批被生产批次领用的量）
        var diff = Expression.Subtract(
            madeValueOrZero,
            NullableDecimalAsZero(param, nameof(WorkOrderExecutionSummary.SubProdOpenedMadeRatio)));
        var body = Expression.Condition(
            Expression.GreaterThan(diff, Expression.Constant(0m)),
            diff,
            Expression.Constant(0m));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, decimal>>(body, param);
    }

    /// <summary>
    /// 有效制成比(E)：回收已结束 ? (定尺族 ? 回收成支/工单支数×100 : 回收成重/工单总重×100) : 计划制成比（可空→0）。
    /// 与 <see cref="ComposeSubProdUnopenedMadeRatio"/> 内部同源。
    /// </summary>
    public static Expression<Func<WorkOrderExecutionSummary, decimal>> ComposeEffectiveSubProdMadeRatio()
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        return Expression.Lambda<Func<WorkOrderExecutionSummary, decimal>>(BuildEffectiveMadeRatio(param), param);
    }

    /// <summary>
    /// 已投量-非批次（kg）= 订单成品免检转入重量 <c>OrderExemptTransferWeight</c> + 委外制成品已发原料重（三档之和）。
    /// 免检转入 = 备料成品区/外来成品待分流区的成品免检转入订单成品区，视为直接交付本工单、未经生产批次投料。
    /// 「未开卡委外制成重」取发出原料实物重（投入口径）：仓库来料有归属工单、以
    /// <c>SubcontractManufacturingOut</c> 出库生产但不开卡。回收成品再投料开卡的部分**不计**，避免重复投料。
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

    /// <summary>非批次料流转比(%) = 未开卡委外制成比(D) + 订单成品免检转入工单比(S)（S 可空→0）。</summary>
    public static Expression<Func<WorkOrderExecutionSummary, decimal>> ComposeNonBatchFlowRatio()
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var d = ReplaceParameter(SubProdUnopenedMadeRatio, param);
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
        var planTotal = ReplaceParameter(PlanTotalWeight, param);
        var remaining = ReplaceParameter(RemainingPlanWeight, param);
        var remainingPlanRate = Expression.Condition(
            Expression.GreaterThan(planTotal, Expression.Constant(0m)),
            Expression.Multiply(
                Expression.Divide(remaining, planTotal),
                Expression.Property(param, nameof(WorkOrderExecutionSummary.MaterialPlanRate))),
            Expression.Constant(0m));
        var body = Expression.Add(remainingPlanRate, ReplaceParameter(UnopenedPendingRate, param));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, decimal>>(body, param);
    }

    /// <summary>有效制成比(madeValueOrZero)：被 <see cref="ComposeSubProdUnopenedMadeRatio"/> 与 <see cref="ComposeEffectiveSubProdMadeRatio"/> 共用。</summary>
    private static Expression BuildEffectiveMadeRatio(ParameterExpression param)
    {
        // 计划制成比（decimal?）：无值整体记 0
        var madeRatio = Expression.Property(param, nameof(WorkOrderExecutionSummary.SubProdMadeRatio));
        var madeHasValue = Expression.Property(madeRatio, nameof(Nullable<decimal>.HasValue));
        var madeValue = Expression.Property(madeRatio, nameof(Nullable<decimal>.Value));

        // 回收已结束 = 状态 ∈ {已完成, 超量回收}
        var status = Expression.Property(param, nameof(WorkOrderExecutionSummary.SubProdRecoveryStatus));
        var recoveryFinished = Expression.OrElse(
            Expression.Equal(status, Expression.Constant(SubcontractOrderStatus.Completed, typeof(SubcontractOrderStatus?))),
            Expression.Equal(status, Expression.Constant(SubcontractOrderStatus.OverReceived, typeof(SubcontractOrderStatus?))));

        // 定尺族 = LengthStatus ∈ {Fixed, MultiFixed}
        var lengthStatus = Expression.Property(param, nameof(WorkOrderExecutionSummary.LengthStatus));
        var fixedFamily = Expression.OrElse(
            Expression.Equal(lengthStatus, Expression.Constant("Fixed")),
            Expression.Equal(lengthStatus, Expression.Constant("MultiFixed")));

        // 定尺实际回收比 = 回收成支 × 100 ÷ 工单支数（工单支数 > 0 且回收支有值）
        var totalQty = Expression.Property(param, nameof(WorkOrderExecutionSummary.TotalQuantity));
        var recQty = Expression.Property(param, nameof(WorkOrderExecutionSummary.SubProdRecoveredQty));
        var recQtyHasValue = Expression.Property(recQty, nameof(Nullable<int>.HasValue));
        var recQtyValue = Expression.Property(recQty, nameof(Nullable<int>.Value));
        var fixedEffective = Expression.Condition(
            Expression.AndAlso(
                Expression.GreaterThan(totalQty, Expression.Constant(0)),
                recQtyHasValue),
            Expression.Divide(
                Expression.Multiply(Expression.Convert(recQtyValue, typeof(decimal)), Expression.Constant(100m)),
                Expression.Convert(totalQty, typeof(decimal))),
            Expression.Constant(0m));

        // 非定尺实际回收比 = 回收成重 ÷ 工单总重 × 100（工单总重 > 0 且回收重有值）
        var totalWt = Expression.Property(param, nameof(WorkOrderExecutionSummary.TotalWeight));
        var recWt = Expression.Property(param, nameof(WorkOrderExecutionSummary.SubProdRecoveredWeight));
        var recWtHasValue = Expression.Property(recWt, nameof(Nullable<decimal>.HasValue));
        var recWtValue = Expression.Property(recWt, nameof(Nullable<decimal>.Value));
        var nonFixedEffective = Expression.Condition(
            Expression.AndAlso(
                Expression.GreaterThan(totalWt, Expression.Constant(0m)),
                recWtHasValue),
            Expression.Divide(
                Expression.Multiply(recWtValue, Expression.Constant(100m)),
                totalWt),
            Expression.Constant(0m));

        // 有效制成比 = 回收已结束 ? (定尺族 ? 支比 : 重比) : 计划制成比
        var effective = Expression.Condition(
            recoveryFinished,
            Expression.Condition(fixedFamily, fixedEffective, nonFixedEffective),
            madeValue);
        return Expression.Condition(madeHasValue, effective, Expression.Constant(0m));
    }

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
