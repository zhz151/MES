namespace MES.Core.Helpers;

/// <summary>
/// 「加工重量」自动填充换算 —— 生产记录新建页与扫码报工共用同一口径（2026-12-13）。
/// <para>
/// 口径来源：2026-11-06 确定「生产过程与检验过程均不称重」，真实重量只有仓库入库与「轧拉坯称重」；
/// 自动值用于界面建议，最终以用户可手动修正后的值为准。
/// </para>
/// </summary>
public static class WeightAutoFillHelper
{
    /// <summary>
    /// 按支数换算重量：当前支数等于自动档支数时原样返回整包值（避免除法往返误差），
    /// 否则按「自动档单支重 × 当前支数」等比缩放；结果收敛到 1 位小数（四舍五入远离零，项目规范）。
    /// </summary>
    public static decimal ScaleWeightByQuantity(decimal autoWeight, int? autoQuantity, int? quantity)
    {
        if (autoQuantity is not > 0 || quantity is not > 0 || quantity.Value == autoQuantity.Value)
            return autoWeight;

        return WeightRoundingHelper.Round(autoWeight / autoQuantity.Value * quantity.Value);
    }

    /// <summary>
    /// 断切 / 定尺「整数倍切分」重量（2026-12-14 用户拍板，全仓唯一口径）。
    /// <para>
    /// 一根长管切成整数段 N（极少数为定尺分段），切后单支重 = 切前单支重 ÷ N，
    /// 切后重量 = 切后支数 × 切后单支重。
    /// </para>
    /// <para>
    /// N = max(1, round(切后支数 ÷ 切前支数))，必须是整数倍；切损/余料等减少的重量
    /// 仅体现在本次报工值，不改批次现有效重量（因此不做质量守恒）。
    /// </para>
    /// <para>
    /// ⚠️ 生产模式级的 <c>CuttingTreatment</c> 是单一倍率，无法区分同模式内「断切 / 定尺」各自的
    /// 实际段数，故 N 一律用<b>实际支数</b>反算，配置倍率仅作预填建议值。
    /// </para>
    /// </summary>
    /// <param name="postQuantity">切后支数（当前实际录入值）</param>
    /// <param name="preQuantity">切前支数（前序锚点支数）</param>
    /// <param name="preWeight">切前重量（前序锚点重量，kg）</param>
    /// <returns>切后重量 / 切后单支重 / 切分段数 N；切前信息不足时三者均为 null。</returns>
    public static (decimal? Weight, decimal? UnitWeight, int? Segments) SplitBranchWeight(
        int? postQuantity, int? preQuantity, decimal? preWeight)
    {
        if (postQuantity is not > 0 || preQuantity is not > 0 || preWeight is not > 0)
            return (null, null, null);

        var preUnitWeight = preWeight.Value / preQuantity.Value;
        var segments = (int)Math.Round(
            (decimal)postQuantity.Value / preQuantity.Value, MidpointRounding.AwayFromZero);
        if (segments < 1) segments = 1;

        var postUnitWeight = preUnitWeight / segments;
        var weight = WeightRoundingHelper.Round(postQuantity.Value * postUnitWeight);
        return (weight, postUnitWeight, segments);
    }
}
