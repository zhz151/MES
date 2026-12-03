using MES.Core.Enums;
using MES.Core.Helpers;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Materials;

namespace MES.Services;

/// <summary>
/// 用料计划满足率/状态计算（静态工具类，供 WorkOrderExecutionService / WorkOrderService 共用）
///
/// <para>
/// ⚠️ 2026-11-13 口径重构：满足率由「原料侧量 ÷ 工单需求」改为「<b>成品侧量</b> ÷ 工单需求」，
/// 与「工单投料比 / 流转成品比」成品口径完全一致：
/// </para>
/// <list type="bullet">
/// <item>定尺族（Fixed / MultiFixed，按支数）：<br/>
/// 可交付成品支 = ROUND(Σ原料支数 × 投料倍率 × 计划成品率, 0) + Σ成品采购支数；<br/>
/// 满足率 = 可交付成品支 ÷ 工单支数 × 100</item>
/// <item>非定尺 / 长度范围（按重量）：<br/>
/// 可交付成品重 = Σ原料重量 × 计划成品率 + Σ成品采购重量；<br/>
/// 满足率 = 可交付成品重 ÷ 工单总重 × 100</item>
/// </list>
/// <para>
/// 满足率一律取<b>整数百分比</b>；状态判定 <b>100% 即满足</b>（原 102%/105% 损耗折算与小批量特例已删除）。
/// 成品采购不乘成品率（直采成品、不经生产）。
/// </para>
/// </summary>
internal static class PlanRateCalculator
{
    /// <summary>满足率上限（防止极端计划量把比率撑爆）。</summary>
    private const decimal MaxRate = 999m;

    /// <summary>
    /// 生产侧可交付成品率：把「荒管采购 / 圆棒穿孔」的原料计划量折算到成品侧（与 <see cref="ComputePurchasePlanRate"/> 同基数）。
    /// </summary>
    public static decimal ComputeProductionPlanRate(
        WoEntity wo,
        List<PurchaseSemiPlan> semiPlans,
        List<RoundBarPiercingPlan> piercingPlans,
        decimal fixedYieldRate = 98m,
        decimal nonFixedYieldRate = 94m)
    {
        if (semiPlans.Count + piercingPlans.Count == 0) return 0m;

        if (wo.LengthStatus.IsFixedFamily())
        {
            if (wo.TotalQuantity <= 0) return 0m;
            var delivered = RoundToPieces(ComputeRawCapacity(semiPlans, piercingPlans)
                                          * GetYieldRatio(true, fixedYieldRate, nonFixedYieldRate));
            return Math.Round(delivered / wo.TotalQuantity * 100m, 0, MidpointRounding.AwayFromZero);
        }

        if (wo.TotalWeight <= 0) return 0m;
        var deliveredWeight = ComputeRawWeight(semiPlans, piercingPlans)
                              * GetYieldRatio(false, fixedYieldRate, nonFixedYieldRate);
        return Math.Round(deliveredWeight / wo.TotalWeight * 100m, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>外购成品侧满足率（直采成品、不经生产、不乘成品率）。</summary>
    public static decimal ComputePurchasePlanRate(
        WoEntity wo,
        List<PurchaseFinishedPlan> finishPlans)
    {
        if (finishPlans.Count == 0) return 0m;

        if (wo.LengthStatus.IsFixedFamily())
        {
            if (wo.TotalQuantity <= 0) return 0m;
            var pieces = finishPlans.Sum(p => (decimal)(p.RequiredPiece ?? 0));
            return Math.Round(pieces / wo.TotalQuantity * 100m, 0, MidpointRounding.AwayFromZero);
        }

        if (wo.TotalWeight <= 0) return 0m;
        var weight = finishPlans.Sum(p => p.RequiredWeight);
        return Math.Round(weight / wo.TotalWeight * 100m, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 从 3 种用料计划数据（荒管采购 / 成品采购 / 圆棒穿孔）计算工单级满足率 + 状态。
    /// </summary>
    public static (decimal rate, int status) ComputeWorkOrderRate(
        WoEntity wo,
        List<PurchaseSemiPlan> semiPlans,
        List<PurchaseFinishedPlan> finishPlans,
        List<RoundBarPiercingPlan> piercingPlans,
        decimal fixedYieldRate = 98m,
        decimal nonFixedYieldRate = 94m,
        decimal fixedSatisfied = 110m,
        decimal nonFixedSatisfied = 112m,
        decimal supplySatisfiedRate = 100m)
    {
        if (semiPlans.Count + finishPlans.Count + piercingPlans.Count == 0)
            return (0m, (int)MaterialPlanStatus.NotPlanned);

        var isFixedFamily = wo.LengthStatus.IsFixedFamily();
        decimal rate;

        if (isFixedFamily)
        {
            if (wo.TotalQuantity <= 0) return (0m, (int)MaterialPlanStatus.NotPlanned);

            // 生产侧与成品采购先合并再取整，避免多条计划分别取整产生 1 支误差
            var delivered = RoundToPieces(ComputeRawCapacity(semiPlans, piercingPlans)
                                          * GetYieldRatio(true, fixedYieldRate, nonFixedYieldRate))
                            + finishPlans.Sum(p => (decimal)(p.RequiredPiece ?? 0));
            rate = Math.Round(delivered / wo.TotalQuantity * 100m, 0, MidpointRounding.AwayFromZero);
        }
        else
        {
            if (wo.TotalWeight <= 0) return (0m, (int)MaterialPlanStatus.NotPlanned);

            var deliveredWeight = ComputeRawWeight(semiPlans, piercingPlans)
                                  * GetYieldRatio(false, fixedYieldRate, nonFixedYieldRate)
                                  + finishPlans.Sum(p => p.RequiredWeight);
            rate = Math.Round(deliveredWeight / wo.TotalWeight * 100m, 0, MidpointRounding.AwayFromZero);
        }

        if (rate < 0m) rate = 0m;
        if (rate > MaxRate) rate = MaxRate;

        var status = EvaluateStatus(rate, isFixedFamily, fixedSatisfied, nonFixedSatisfied, supplySatisfiedRate);
        return (rate, (int)status);
    }

    /// <summary>
    /// 统一状态判定：「用料计划状态」与「估算用料状态」共用。
    /// 满足率已是成品侧口径 → 直接与满足线比较，不再做损耗折算。
    /// </summary>
    /// <param name="totalRate">成品侧满足率（%）</param>
    /// <param name="isFixedFamily">是否定尺族</param>
    /// <param name="fixedSatisfied">定尺族超量上限（%）</param>
    /// <param name="nonFixedSatisfied">非定尺族超量上限（%）</param>
    /// <param name="supplySatisfiedRate">满足线（%，默认 100）</param>
    public static MaterialPlanStatus EvaluateStatus(
        decimal totalRate,
        bool isFixedFamily,
        decimal fixedSatisfied,
        decimal nonFixedSatisfied,
        decimal supplySatisfiedRate)
    {
        if (totalRate <= 0m) return MaterialPlanStatus.NotPlanned;

        var satisfiedUpper = isFixedFamily ? fixedSatisfied : nonFixedSatisfied;
        if (totalRate > satisfiedUpper) return MaterialPlanStatus.Excess;

        return totalRate >= supplySatisfiedRate ? MaterialPlanStatus.Satisfied : MaterialPlanStatus.Partial;
    }

    /// <summary>定尺族原料投料能力（支）= Σ(需求支数 × 投料倍率)，荒管采购 + 圆棒穿孔。</summary>
    private static decimal ComputeRawCapacity(
        List<PurchaseSemiPlan> semiPlans, List<RoundBarPiercingPlan> piercingPlans)
        => semiPlans.Sum(p => (decimal)(p.RequiredPieces ?? 0) * p.InputMultiple)
         + piercingPlans.Sum(p => (decimal)(p.RequiredPieces ?? 0) * p.InputMultiple);

    /// <summary>非定尺族原料重量（kg）= Σ需求重量，荒管采购 + 圆棒穿孔。</summary>
    private static decimal ComputeRawWeight(
        List<PurchaseSemiPlan> semiPlans, List<RoundBarPiercingPlan> piercingPlans)
        => semiPlans.Sum(p => p.RequiredWeight) + piercingPlans.Sum(p => p.RequiredWeight);

    private static decimal GetYieldRatio(bool isFixedFamily, decimal fixedYieldRate, decimal nonFixedYieldRate)
    {
        var rate = isFixedFamily ? fixedYieldRate : nonFixedYieldRate;
        return rate > 0m ? rate / 100m : 1m;
    }

    /// <summary>
    /// 成品按整支交付 → 折算结果四舍五入到整支（远离零）。
    /// 消除「整数需求支数 ROUND 反算 + 固定成品率」造成的满足率锯齿。
    /// </summary>
    private static decimal RoundToPieces(decimal value)
        => Math.Round(value, 0, MidpointRounding.AwayFromZero);
}
