using MES.Core.Enums;

namespace MES.Core.Helpers;

/// <summary>
/// 物料计价口径（采购/委外唯一事实源）。
/// 单价一律由人工填写，不自动带出任何默认价（2026-11-05 起）。
/// </summary>
public static class MaterialPricingDefaults
{
    /// <summary>采购/委外默认计价单位：元/Kg</summary>
    public const PricingUnit DefaultPricingUnit = PricingUnit.PerKg;

    /// <summary>
    /// 按计价单位自动计算总价（元，保留 2 位小数）：PerKg→kg、PerPiece→支、PerMeter→米。
    /// 单价或对应取量为空返回 null；采购无米数时 PerMeter 亦返回 null（按实收走前端/服务端留待人工）。
    /// </summary>
    public static decimal? ComputeTotal(PricingUnit unit, decimal? unitPrice, decimal? weightKg, int? qty, decimal? meters)
    {
        if (unitPrice == null) return null;

        decimal? amount = unit switch
        {
            PricingUnit.PerKg => weightKg,
            PricingUnit.PerPiece => qty,
            PricingUnit.PerMeter => meters,
            _ => null
        };
        if (amount == null) return null;

        return decimal.Round(unitPrice.Value * amount.Value, 2, MidpointRounding.AwayFromZero);
    }
}
