using MES.Core.Enums;

namespace MES.Core.Helpers;

/// <summary>
/// 采购订单 / 圆棒穿孔「加工要求明细」的「用料成品比」口径（不落库，按行实时计算）。
/// <para>
/// 定尺族（Fixed / MultiFixed）：支数 × 投料倍率 ÷ 工单支数 × 100；
/// 非定尺：重量 × 成材率% ÷ 工单总重 × 100（成材率 ≤ 0 按 100% 处理；成品采购默认成材率 100%）。
/// </para>
/// <para>
/// 取整（远离零）、钳制 [0, 999]；无来源工单 / 分母 ≤ 0 / 必填值缺失 → null（前端显示「-」）。
/// ⚠️ 与计划侧 <c>PlanRateCalculator</c>「计划用料成品比」同一成品侧口径（不乘正品率，成品采购不折）。
/// </para>
/// </summary>
public static class PurchasePlanRatioHelper
{
    public const decimal MaxRate = 999m;

    /// <summary>定尺族「投料制成倍」默认值。</summary>
    public const int DefaultInputMultiple = 1;

    /// <summary>非定尺族「成材率(%)」默认值（成品采购 / 首行默认）。</summary>
    public const decimal DefaultYieldRate = 100m;

    public static decimal? ComputeMaterialPlanRate(
        decimal? pieces,
        decimal? weight,
        int? inputMultiple,
        decimal? yieldRate,
        LengthStatus? woLengthStatus,
        int? woTotalQuantity,
        decimal? woTotalWeight)
    {
        if (!woLengthStatus.HasValue) return null;

        if (woLengthStatus.Value.IsFixedFamily())
        {
            if (!pieces.HasValue || !inputMultiple.HasValue || !woTotalQuantity.HasValue || woTotalQuantity.Value <= 0)
                return null;
            var delivered = pieces.Value * inputMultiple.Value;
            return Clamp(Math.Round(delivered / woTotalQuantity.Value * 100m, 0, MidpointRounding.AwayFromZero));
        }

        if (!weight.HasValue || !woTotalWeight.HasValue || woTotalWeight.Value <= 0) return null;
        var ratio = yieldRate.HasValue && yieldRate.Value > 0m ? yieldRate.Value / 100m : 1m;
        return Clamp(Math.Round(weight.Value * ratio / woTotalWeight.Value * 100m, 0, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// 多行合并口径「实购成品比」：定尺族 = Σ(支数×投料倍率) ÷ 工单支数 × 100；
    /// 非定尺 = Σ(重量 × 成材率%) ÷ 工单总重 × 100（成材率空或 ≤0 按 100%）；只 Round/Clamp 一次。
    /// </summary>
    public static decimal? ComputeMergedMaterialPlanRate(
        IReadOnlyCollection<(decimal? Pieces, decimal? Weight, int? InputMultiple, decimal? YieldRate)> lines,
        LengthStatus? woLengthStatus,
        int? woTotalQuantity,
        decimal? woTotalWeight)
    {
        if (!woLengthStatus.HasValue || lines.Count == 0) return null;

        if (woLengthStatus.Value.IsFixedFamily())
        {
            if (!woTotalQuantity.HasValue || woTotalQuantity.Value <= 0) return null;
            var delivered = lines.Sum(l => (l.Pieces ?? 0m) * (l.InputMultiple ?? DefaultInputMultiple));
            return Clamp(Math.Round(delivered / woTotalQuantity.Value * 100m, 0, MidpointRounding.AwayFromZero));
        }

        if (!woTotalWeight.HasValue || woTotalWeight.Value <= 0) return null;
        var effectiveWeight = lines.Sum(l =>
        {
            var ratio = l.YieldRate.HasValue && l.YieldRate.Value > 0m ? l.YieldRate.Value / 100m : 1m;
            return (l.Weight ?? 0m) * ratio;
        });
        return Clamp(Math.Round(effectiveWeight / woTotalWeight.Value * 100m, 0, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// 合并口径的<b>未取整</b>基数（2026-12-30 新增，供 G4「估算投料总比」反算未购量/未购料成品比使用）。
    /// <para>定尺族：<see cref="EffectiveDelivered"/> = Σ(支数 × 投料倍率)，<see cref="TotalWeight"/> = Σ重量，<see cref="TotalPieces"/> = Σ支数；
    /// 非定尺：<see cref="EffectiveDelivered"/> = Σ(重量 × 成材率%)（成材率空或 ≤0 按 100%），其余同。</para>
    /// <para>⚠️ 与 <see cref="ComputeMergedMaterialPlanRate"/> 同一未取整分子；无 LengthStatus 或 lines 为空 → null。</para>
    /// </summary>
    public readonly record struct MergedRatioBase(
        decimal EffectiveDelivered, decimal TotalWeight, decimal TotalPieces);

    /// <summary>三档采购行合并基数（未取整）。见 <see cref="MergedRatioBase"/>。</summary>
    public static MergedRatioBase? ComputeMergedRatioBase(
        IReadOnlyCollection<(decimal? Pieces, decimal? Weight, int? InputMultiple, decimal? YieldRate)> lines,
        LengthStatus? woLengthStatus)
    {
        if (!woLengthStatus.HasValue || lines.Count == 0) return null;

        if (woLengthStatus.Value.IsFixedFamily())
        {
            var delivered = lines.Sum(l => (l.Pieces ?? 0m) * (l.InputMultiple ?? DefaultInputMultiple));
            return new MergedRatioBase(delivered,
                lines.Sum(l => l.Weight ?? 0m),
                lines.Sum(l => l.Pieces ?? 0m));
        }

        var effectiveWeight = lines.Sum(l =>
        {
            var ratio = l.YieldRate.HasValue && l.YieldRate.Value > 0m ? l.YieldRate.Value / 100m : 1m;
            return (l.Weight ?? 0m) * ratio;
        });
        return new MergedRatioBase(effectiveWeight,
            lines.Sum(l => l.Weight ?? 0m),
            lines.Sum(l => l.Pieces ?? 0m));
    }

    private static decimal Clamp(decimal value)
    {
        if (value < 0m) return 0m;
        return value > MaxRate ? MaxRate : value;
    }
}
