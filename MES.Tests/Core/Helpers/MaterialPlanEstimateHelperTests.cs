using FluentAssertions;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// G4「估算用料」三率收口测试：计划外投料率 / 被挪用投料率 / 估算投料总比。
/// </summary>
public class MaterialPlanEstimateHelperTests
{
    // ========== 计划外投料率 ==========

    [Fact]
    public void ComputeUnplannedInputRate_定尺_开卡与拆分按投料倍率折算()
    {
        // (10 + 5) × 2 ÷ 100 × 100 = 30
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: true,
            totalQuantity: 100m, inputMultiple: 2,
            selfUsedQuantity: 10, splitQuantity: 5, unopenedQuantity: 0,
            totalWeight: 10000m, selfUsedWeight: 0m, splitInputWeight: 0m, unopenedWeight: 0m);

        rate.Should().Be(30m);
    }

    [Fact]
    public void ComputeUnplannedInputRate_定尺_库料未开卡按0点9折算()
    {
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: true,
            totalQuantity: 100m, inputMultiple: 1,
            selfUsedQuantity: 0, splitQuantity: 0, unopenedQuantity: 10,
            totalWeight: 10000m, selfUsedWeight: 0m, splitInputWeight: 0m, unopenedWeight: 0m);

        rate.Should().Be(9m);
    }

    [Fact]
    public void ComputeUnplannedInputRate_定尺_投料倍率为0按1处理()
    {
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: true,
            totalQuantity: 100m, inputMultiple: 0,
            selfUsedQuantity: 10, splitQuantity: 0, unopenedQuantity: 0,
            totalWeight: 10000m, selfUsedWeight: 0m, splitInputWeight: 0m, unopenedWeight: 0m);

        rate.Should().Be(10m);
    }

    [Fact]
    public void ComputeUnplannedInputRate_非定尺_按重量折算且未开卡0点9()
    {
        // (1000 + 500 + 0.9×1000) ÷ 10000 × 100 = 24
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: false,
            totalQuantity: 100m, inputMultiple: 1,
            selfUsedQuantity: 0, splitQuantity: 0, unopenedQuantity: 0,
            totalWeight: 10000m, selfUsedWeight: 1000m, splitInputWeight: 500m, unopenedWeight: 1000m);

        rate.Should().Be(24m);
    }

    [Fact]
    public void ComputeUnplannedInputRate_定尺总支数为0_返回0()
    {
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: true,
            totalQuantity: 0m, inputMultiple: 1,
            selfUsedQuantity: 10, splitQuantity: 0, unopenedQuantity: 0,
            totalWeight: 10000m, selfUsedWeight: 0m, splitInputWeight: 0m, unopenedWeight: 0m);

        rate.Should().Be(0m);
    }

    [Fact]
    public void ComputeUnplannedInputRate_非定尺总重量为0_返回0()
    {
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: false,
            totalQuantity: 100m, inputMultiple: 1,
            selfUsedQuantity: 0, splitQuantity: 0, unopenedQuantity: 0,
            totalWeight: 0m, selfUsedWeight: 1000m, splitInputWeight: 0m, unopenedWeight: 0m);

        rate.Should().Be(0m);
    }

    // ========== 被挪用投料率 ==========

    [Fact]
    public void ComputeDivertedInputRate_生产侧与外购侧各自按计划重量折算()
    {
        // 生产：100 ÷ 1000 × 100 = 10；外购：50 ÷ 500 × 50 = 5
        var rate = MaterialPlanEstimateHelper.ComputeDivertedInputRate(
            productionPlanRate: 100m, purchasePlanRate: 50m,
            productionPlanWeight: 1000m, purchasePlanWeight: 500m,
            productionDivertedWeight: 100m, purchaseDivertedWeight: 50m);

        rate.Should().Be(15m);
    }

    [Fact]
    public void ComputeDivertedInputRate_某侧计划重量为0_该侧不计挪用()
    {
        var rate = MaterialPlanEstimateHelper.ComputeDivertedInputRate(
            productionPlanRate: 100m, purchasePlanRate: 50m,
            productionPlanWeight: 0m, purchasePlanWeight: 500m,
            productionDivertedWeight: 100m, purchaseDivertedWeight: 50m);

        rate.Should().Be(5m);
    }

    // ========== 估算总比拆分 ==========

    [Fact]
    public void ComputeEstimatedSplit_计划外只加在生产侧()
    {
        var (production, purchase) = MaterialPlanEstimateHelper.ComputeEstimatedSplit(
            productionPlanRate: 100m, purchasePlanRate: 50m,
            productionPlanWeight: 1000m, purchasePlanWeight: 500m,
            productionDivertedWeight: 100m, purchaseDivertedWeight: 50m,
            unplannedInputRate: 20m);

        // 生产 = 100 − 10 + 20 = 110；外购 = 50 − 5 = 45
        production.Should().Be(110m);
        purchase.Should().Be(45m);
    }

    [Fact]
    public void ComputeEstimatedSplit_无挪用时等于计划率加计划外()
    {
        var (production, purchase) = MaterialPlanEstimateHelper.ComputeEstimatedSplit(
            productionPlanRate: 100m, purchasePlanRate: 50m,
            productionPlanWeight: 1000m, purchasePlanWeight: 500m,
            productionDivertedWeight: 0m, purchaseDivertedWeight: 0m,
            unplannedInputRate: 20m);

        production.Should().Be(120m);
        purchase.Should().Be(50m);
    }

    // ========== 估算投料总比（含钳制） ==========

    [Fact]
    public void ComputeEstimatedInputRatio_满足率加计划外减被挪用()
    {
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(100m, 20m, 10m).Should().Be(110m);
    }

    [Fact]
    public void ComputeEstimatedInputRatio_负值钳制为0()
    {
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(10m, 0m, 50m).Should().Be(0m);
    }

    [Fact]
    public void ComputeEstimatedInputRatio_超过999钳制为999()
    {
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(900m, 200m, 0m).Should().Be(999m);
    }

    [Fact]
    public void ComputeEstimatedInputRatio_无任何量_等于满足率()
    {
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(80m, 0m, 0m).Should().Be(80m);
    }
}
