using FluentAssertions;
using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// 物料计价口径（MaterialPricingDefaults）纯函数测试：
/// 默认计价单位 = 元/Kg；单价一律人工填写不提供默认价；ComputeTotal 按计价单位三分支取量与保留 2 位。
/// </summary>
public class MaterialPricingDefaultsTests
{
    // ========== 默认计价单位 ==========

    [Fact]
    public void DefaultPricingUnit_默认元每千克()
    {
        MaterialPricingDefaults.DefaultPricingUnit.Should().Be(PricingUnit.PerKg);
    }

    // ========== ComputeTotal ==========

    [Fact]
    public void ComputeTotal_PerKg_按重量算_保留2位()
    {
        // 手填单价 1.2 × 100kg = 120.00
        MaterialPricingDefaults.ComputeTotal(PricingUnit.PerKg, 1.2m, 100m, null, null).Should().Be(120.00m);
        // 手填单价 18 × 12.5kg = 225.00
        MaterialPricingDefaults.ComputeTotal(PricingUnit.PerKg, 18m, 12.5m, 30, null).Should().Be(225.00m);
        // 重量为 null → 无法计算
        MaterialPricingDefaults.ComputeTotal(PricingUnit.PerKg, 18m, null, 30, null).Should().BeNull();
    }

    [Fact]
    public void ComputeTotal_PerPiece_按支数算()
    {
        MaterialPricingDefaults.ComputeTotal(PricingUnit.PerPiece, 26m, null, 3, null).Should().Be(78.00m);
        MaterialPricingDefaults.ComputeTotal(PricingUnit.PerPiece, 26m, 100m, null, null).Should().BeNull();
    }

    [Fact]
    public void ComputeTotal_PerMeter_按米数算()
    {
        MaterialPricingDefaults.ComputeTotal(PricingUnit.PerMeter, 10m, null, null, 5.5m).Should().Be(55.00m);
        MaterialPricingDefaults.ComputeTotal(PricingUnit.PerMeter, 10m, null, null, null).Should().BeNull();
    }

    [Fact]
    public void ComputeTotal_单价为空_返回空()
    {
        MaterialPricingDefaults.ComputeTotal(PricingUnit.PerKg, null, 100m, null, null).Should().BeNull();
    }
}
