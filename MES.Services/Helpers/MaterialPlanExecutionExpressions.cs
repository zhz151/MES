using System.Linq.Expressions;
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

    /// <summary>到料-未出库 = 三档计划未出库量之和</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> ArrivedPendingOutWeight =
        x => x.PiercingPendingOutWeight + x.SemiPendingOutWeight + x.FinishPendingOutWeight;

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

    /// <summary>计划外投料率(%)：定尺族按支数×投料倍率，非定尺按重量；库料未开卡统一×0.9</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> UnplannedInputRate =
        x => (x.LengthStatus == "Fixed" || x.LengthStatus == "MultiFixed")
            ? (x.TotalQuantity > 0
                ? (((decimal)x.InventoryOutSelfUsedQuantity + x.SplitInputQuantity + 0.9m * x.InventoryOutUnopenedQuantity)
                   * (x.InputMultiple > 0 ? x.InputMultiple : 1)
                   / x.TotalQuantity * 100m)
                : 0m)
            : (x.TotalWeight > 0m
                ? ((x.InventoryOutSelfUsedWeight + x.SplitInputWeight + 0.9m * x.InventoryOutUnopenedWeight)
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

    /// <summary>估算投料总比(%) = 工单满足率 + 计划外投料率 − 被挪用投料率，钳制到 [0, 999]</summary>
    public static readonly Expression<Func<WorkOrderExecutionSummary, decimal>> EstimatedInputRatio =
        ComposeEstimatedInputRatio();

    // ===== 内存回填用编译委托（与上方表达式树同源，杜绝两套公式漂移） =====

    public static readonly Func<WorkOrderExecutionSummary, decimal> PlanUnpurchasedWeightFunc = PlanUnpurchasedWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> OrderedPendingWeightFunc = OrderedPendingWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> ArrivedPendingBatchWeightFunc = ArrivedPendingBatchWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> DivertedPlanWeightFunc = DivertedPlanWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> UnplannedUsedWeightFunc = UnplannedUsedWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> UnplannedPendingWeightFunc = UnplannedPendingWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> PendingInputTotalWeightFunc = PendingInputTotalWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> TotalBatchInputWeightFunc = TotalBatchInputWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> PlanMaterialInputWeightFunc = OutSelfUsedTotalWeight.Compile();
    public static readonly Func<WorkOrderExecutionSummary, decimal> EstimatedInputRatioFunc = EstimatedInputRatio.Compile();

    /// <summary>
    /// 用同一参数实例拼装「估算投料总比」表达式（EF 不支持带局部变量的 BlockExpression，
    /// 故以参数替换方式复用计划外/被挪用两个子表达式，保持与 DTO 计算属性逐位同口径）。
    /// </summary>
    public static Expression<Func<WorkOrderExecutionSummary, decimal>> ComposeEstimatedInputRatio()
    {
        var param = Expression.Parameter(typeof(WorkOrderExecutionSummary), "x");
        var unplanned = ReplaceParameter(UnplannedInputRate, param);
        var diverted = ReplaceParameter(DivertedInputRate, param);
        var value = Expression.Subtract(
            Expression.Add(
                Expression.Property(param, nameof(WorkOrderExecutionSummary.MaterialPlanRate)),
                unplanned),
            diverted);
        var body = Expression.Condition(
            Expression.GreaterThan(value, Expression.Constant(999m)),
            Expression.Constant(999m),
            Expression.Condition(
                Expression.LessThan(value, Expression.Constant(0m)),
                Expression.Constant(0m),
                value));
        return Expression.Lambda<Func<WorkOrderExecutionSummary, decimal>>(body, param);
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
