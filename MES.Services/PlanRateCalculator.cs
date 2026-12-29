using MES.Core.Helpers;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Materials;

namespace MES.Services;

/// <summary>
/// 计划用料成品比/状态计算（静态工具类，供 WorkOrderExecutionService / WorkOrderService 共用）
///
/// <para>
/// ⚠️ 2026-11-13 口径重构：满足率由「原料侧量 ÷ 工单需求」改为「<b>成品侧量</b> ÷ 工单需求」；
/// ⚠️ 2026-12-30 二次重构：删除全局计划成品率（原 FixedYieldRate 98 / NonFixedYieldRate 94），
/// 「计划用料成品比」= <b>总可产成品量 ÷ 工单合同成品需求</b>（与用料测算同口径）：
/// </para>
/// <list type="bullet">
/// <item>定尺族（Fixed / MultiFixed，按支数）：<br/>
/// 总可产成品支 = Σ(原料需求支数 × 投料倍率) + Σ成品采购支数；<br/>
/// 成品比 = 总可产成品支 ÷ 工单支数 × 100<br/>
/// （原料需求支数已是反算时四舍五入后的整支，成材率不参与支数比）</item>
/// <item>非定尺 / 长度范围（按重量）：<br/>
/// 总可产成品重 = Σ(原料需求重量 × 成材率%) + Σ成品采购重量；<br/>
/// 成品比 = 总可产成品重 ÷ 工单总重 × 100</item>
/// </list>
/// <para>
/// ⚠️ <b>正品率只在反算原料需求时除一次</b>（原料需求 = 合同成品量 ÷ 成材率 ÷ 正品率），
/// 成品比里不再乘正品率——否则精确测算恒为 100%（如 152kg 成品、成材率 90%、正品率 95%：
/// 原料需求 178kg → 成品比 = 178 × 90% ÷ 152 = 105%，而非 100%）。
/// 计划行成材率 ≤ 0（未填）按 100% 处理（不折算）。
/// 成品比一律取<b>整数百分比</b>；状态判定 <b>100% 即满足</b>，<b>超量上限定尺/非定尺统一 112%</b>。
/// 成品采购不乘率（直采成品、不经生产）。
/// 「分类料占比」与本类成品比共用同一折算口径（见 <see cref="ComputeProportionText"/>）。
/// </para>
/// </summary>
internal static class PlanRateCalculator
{
    /// <summary>成品比上限（防止极端计划量把比率撑爆）。</summary>
    private const decimal MaxRate = 999m;

    /// <summary>
    /// 生产侧可交付成品比：把「荒管采购 / 圆棒穿孔」的原料计划量按物理折率折算到成品侧（与 <see cref="ComputePurchasePlanRate"/> 同基数）。
    /// </summary>
    public static decimal ComputeProductionPlanRate(
        WoEntity wo,
        List<PurchaseSemiPlan> semiPlans,
        List<RoundBarPiercingPlan> piercingPlans)
    {
        if (semiPlans.Count + piercingPlans.Count == 0) return 0m;

        if (wo.LengthStatus.IsFixedFamily())
        {
            if (wo.TotalQuantity <= 0) return 0m;
            var delivered = ComputeDeliveredPieces(semiPlans) + ComputeDeliveredPieces(piercingPlans);
            return Math.Round(delivered / wo.TotalQuantity * 100m, 0, MidpointRounding.AwayFromZero);
        }

        if (wo.TotalWeight <= 0) return 0m;
        var deliveredWeight = ComputeDeliveredWeight(semiPlans) + ComputeDeliveredWeight(piercingPlans);
        return Math.Round(deliveredWeight / wo.TotalWeight * 100m, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>外购成品侧成品比（直采成品、不经生产、不乘率）。</summary>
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
    /// 从 3 种用料计划数据（荒管采购 / 成品采购 / 圆棒穿孔）计算工单级计划用料成品比 + 状态。
    /// </summary>
    public static (decimal rate, int status) ComputeWorkOrderRate(
        WoEntity wo,
        List<PurchaseSemiPlan> semiPlans,
        List<PurchaseFinishedPlan> finishPlans,
        List<RoundBarPiercingPlan> piercingPlans,
        decimal fixedSatisfied = 112m,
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

            // 总可产成品支 = Σ(原料需求支数 × 投料倍率) + Σ成品采购支（不乘正品率：正品率已在反算原料需求时除过）
            var delivered = ComputeDeliveredPieces(semiPlans) + ComputeDeliveredPieces(piercingPlans)
                            + finishPlans.Sum(p => (decimal)(p.RequiredPiece ?? 0));
            rate = Math.Round(delivered / wo.TotalQuantity * 100m, 0, MidpointRounding.AwayFromZero);
        }
        else
        {
            if (wo.TotalWeight <= 0) return (0m, (int)MaterialPlanStatus.NotPlanned);

            var deliveredWeight = ComputeDeliveredWeight(semiPlans) + ComputeDeliveredWeight(piercingPlans)
                                  + finishPlans.Sum(p => p.RequiredWeight);
            rate = Math.Round(deliveredWeight / wo.TotalWeight * 100m, 0, MidpointRounding.AwayFromZero);
        }

        if (rate < 0m) rate = 0m;
        if (rate > MaxRate) rate = MaxRate;

        var status = EvaluateStatus(rate, isFixedFamily, fixedSatisfied, nonFixedSatisfied, supplySatisfiedRate);
        return (rate, (int)status);
    }

    /// <summary>
    /// 分类料占比文本（如 "穿105% 荒160% 成20%"），顺序 穿→荒→成，只列 &gt; 0 的分类。
    /// 与成品比<b>同一成品侧口径</b>（不乘正品率）：
    /// 定尺族 穿/荒 = Σ(原料需求支数 × 投料倍率) ÷ 工单支数 × 100，成 = Σ成品采购支 ÷ 工单支数 × 100；
    /// 非定尺 穿/荒 = Σ(原料需求重量 × 成材率%) ÷ 工单总重 × 100，成 = Σ成品采购重 ÷ 工单总重 × 100。
    /// </summary>
    public static string? ComputeProportionText(
        WoEntity wo,
        List<PurchaseSemiPlan> semiPlans,
        List<PurchaseFinishedPlan> finishPlans,
        List<RoundBarPiercingPlan> piercingPlans)
    {
        var parts = new List<string>();

        if (wo.LengthStatus.IsFixedFamily())
        {
            var totalQty = wo.TotalQuantity;
            if (totalQty <= 0) return null;

            var piercingPieces = ComputeDeliveredPieces(piercingPlans);
            if (piercingPieces > 0)
                parts.Add($"穿{piercingPieces / (decimal)totalQty * 100:F0}%");

            var semiPieces = ComputeDeliveredPieces(semiPlans);
            if (semiPieces > 0)
                parts.Add($"荒{semiPieces / (decimal)totalQty * 100:F0}%");

            var finishPieces = finishPlans.Sum(p => (decimal)(p.RequiredPiece ?? 0));
            if (finishPieces > 0)
                parts.Add($"成{finishPieces / (decimal)totalQty * 100:F0}%");
        }
        else
        {
            var totalWt = wo.TotalWeight;
            if (totalWt <= 0) return null;

            var piercingWt = ComputeDeliveredWeight(piercingPlans);
            if (piercingWt > 0)
                parts.Add($"穿{piercingWt / totalWt * 100:F0}%");

            var semiWt = ComputeDeliveredWeight(semiPlans);
            if (semiWt > 0)
                parts.Add($"荒{semiWt / totalWt * 100:F0}%");

            var finishWt = finishPlans.Sum(p => p.RequiredWeight);
            if (finishWt > 0)
                parts.Add($"成{finishWt / totalWt * 100:F0}%");
        }

        return parts.Any() ? string.Join(" ", parts) : null;
    }

    /// <summary>
    /// 统一状态判定：「用料计划状态」与「估算用料状态」共用。
    /// 成品比已是成品侧口径 → 直接与满足线比较，不再做损耗折算。
    /// </summary>
    /// <param name="totalRate">成品侧成品比（%）</param>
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

    /// <summary>定尺族原料侧总可产成品支 = Σ(需求支数 × 投料倍率)，荒管采购（需求支数已是反算的整支，不乘正品率）。</summary>
    private static decimal ComputeDeliveredPieces(List<PurchaseSemiPlan> semiPlans)
        => semiPlans.Sum(p => (decimal)(p.RequiredPieces ?? 0) * p.InputMultiple);

    /// <summary>定尺族原料侧总可产成品支 = Σ(需求支数 × 投料倍率)，圆棒穿孔（需求支数已是反算的整支，不乘正品率）。</summary>
    private static decimal ComputeDeliveredPieces(List<RoundBarPiercingPlan> piercingPlans)
        => piercingPlans.Sum(p => (decimal)(p.RequiredPieces ?? 0) * p.InputMultiple);

    /// <summary>非定尺族原料侧总可产成品重量（kg）= Σ(需求重量 × 成材率%)，荒管采购（正品率不乘）。</summary>
    private static decimal ComputeDeliveredWeight(List<PurchaseSemiPlan> semiPlans)
        => semiPlans.Sum(p => p.RequiredWeight * GetRateRatio(p.YieldRate));

    /// <summary>非定尺族原料侧总可产成品重量（kg）= Σ(需求重量 × 成材率%)，圆棒穿孔（正品率不乘）。</summary>
    private static decimal ComputeDeliveredWeight(List<RoundBarPiercingPlan> piercingPlans)
        => piercingPlans.Sum(p => p.RequiredWeight * GetRateRatio(p.YieldRate));

    /// <summary>率值(%)→比值：≤ 0（未填）按 100%（不折算）。</summary>
    private static decimal GetRateRatio(decimal rate)
        => rate > 0m ? rate / 100m : 1m;
}
