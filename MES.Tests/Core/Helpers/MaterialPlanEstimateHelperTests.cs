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
    public void ComputeUnplannedInputRate_定尺_开卡与拆分直接按支数折算()
    {
        // (10 + 5) = 15 → 整支 ROUND = 15 → 15 ÷ 100 × 100 = 15
        // （2026-12-30 起不再乘计划侧投料倍率：开卡/拆分支数已由服务层按工艺卡制成倍数折算）
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: true,
            totalQuantity: 100m,
            selfUsedQuantity: 10, splitQuantity: 5, unopenedQuantity: 0,
            totalWeight: 10000m, selfUsedWeight: 0m, splitInputWeight: 0m, unopenedWeight: 0m);

        rate.Should().Be(15m);
    }

    [Fact]
    public void ComputeUnplannedInputRate_定尺_库料未开卡按0点9折算()
    {
        // 单支重 = 10000 ÷ 100 = 100kg → 未开卡重 1000 ÷ 100 = 10 支 → 0.9 × 10 = 9 → 9 ÷ 100 × 100 = 9
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: true,
            totalQuantity: 100m,
            selfUsedQuantity: 0, splitQuantity: 0, unopenedQuantity: 10,
            totalWeight: 10000m, selfUsedWeight: 0m, splitInputWeight: 0m, unopenedWeight: 1000m);

        rate.Should().Be(9m);
    }

    [Fact]
    public void ComputeUnplannedInputRate_定尺_整支四舍五入远离零()
    {
        // 未开卡重 500 ÷ 单支重 100 = 5 支 → 10 + 0.9×5 = 14.5 → ROUND 远离零 = 15 → 15 ÷ 100 × 100 = 15
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: true,
            totalQuantity: 100m,
            selfUsedQuantity: 10, splitQuantity: 0, unopenedQuantity: 5,
            totalWeight: 10000m, selfUsedWeight: 0m, splitInputWeight: 0m, unopenedWeight: 500m);

        rate.Should().Be(15m);
    }

    [Fact]
    public void ComputeUnplannedInputRate_定尺_未开卡按重量折算为成品支数()
    {
        // 单支重 = 10000 ÷ 100 = 100kg → 未开卡重 5000 ÷ 100 = 50 支（不看原始出库支数 999）
        // 0.9 × 50 = 45 → ROUND(10 + 5 + 45) = 60 → 60 ÷ 100 × 100 = 60
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: true,
            totalQuantity: 100m,
            selfUsedQuantity: 10, splitQuantity: 5, unopenedQuantity: 999,
            totalWeight: 10000m, selfUsedWeight: 0m, splitInputWeight: 0m, unopenedWeight: 5000m);

        rate.Should().Be(60m);
    }

    [Fact]
    public void ComputeUnplannedInputRate_定尺_总重为0时未开卡回退出库支数()
    {
        // 总重异常 ≤ 0 → 未开卡回退原始出库支数 10 → 0.9 × 10 = 9 → 9 ÷ 100 × 100 = 9
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: true,
            totalQuantity: 100m,
            selfUsedQuantity: 0, splitQuantity: 0, unopenedQuantity: 10,
            totalWeight: 0m, selfUsedWeight: 0m, splitInputWeight: 0m, unopenedWeight: 1000m);

        rate.Should().Be(9m);
    }

    [Fact]
    public void ComputeUnplannedInputRate_非定尺_按重量折算且未开卡0点9()
    {
        // (1000 + 500 + 0.9×1000) ÷ 10000 × 100 = 24（2026-12-30：不再乘计划成品率）
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: false,
            totalQuantity: 100m,
            selfUsedQuantity: 0, splitQuantity: 0, unopenedQuantity: 0,
            totalWeight: 10000m, selfUsedWeight: 1000m, splitInputWeight: 500m, unopenedWeight: 1000m);

        rate.Should().Be(24m);
    }

    [Fact]
    public void ComputeUnplannedInputRate_定尺总支数为0_返回0()
    {
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: true,
            totalQuantity: 0m,
            selfUsedQuantity: 10, splitQuantity: 0, unopenedQuantity: 0,
            totalWeight: 10000m, selfUsedWeight: 0m, splitInputWeight: 0m, unopenedWeight: 0m);

        rate.Should().Be(0m);
    }

    [Fact]
    public void ComputeUnplannedInputRate_非定尺总重量为0_返回0()
    {
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: false,
            totalQuantity: 100m,
            selfUsedQuantity: 0, splitQuantity: 0, unopenedQuantity: 0,
            totalWeight: 0m, selfUsedWeight: 1000m, splitInputWeight: 0m, unopenedWeight: 0m);

        rate.Should().Be(0m);
    }

    // ========== 被挪用投料率（2026-12-30 起：被挪用量 ÷ 实购量 × 实购成品比） ==========

    [Fact]
    public void ComputeDivertedInputRate_按实购量与实购成品比折算()
    {
        // 100 ÷ 1000 × 80 = 8
        var rate = MaterialPlanEstimateHelper.ComputeDivertedInputRate(
            actualOrderWeight: 1000m, actualMaterialPlanRate: 80m, divertedWeight: 100m);

        rate.Should().Be(8m);
    }

    [Fact]
    public void ComputeDivertedInputRate_实购量为0_返回0()
    {
        var rate = MaterialPlanEstimateHelper.ComputeDivertedInputRate(
            actualOrderWeight: 0m, actualMaterialPlanRate: 80m, divertedWeight: 100m);

        rate.Should().Be(0m);
    }

    // ========== 已购未投料成品比（2026-12-30 起按三档实购基数反算） ==========

    [Fact]
    public void ComputePurchasedPendingMaterialPlanRate_未消耗_等于实购成品比()
    {
        // 700 ÷ 1000 × 100 = 70
        MaterialPlanEstimateHelper.ComputePurchasedPendingMaterialPlanRate(
            isFixedFamily: false, totalQuantity: 100m, totalWeight: 1000m,
            effectiveDelivered: 700m, actualOrderWeight: 455m, consumedWeight: 0m)
            .Should().Be(70m);
    }

    [Fact]
    public void ComputePurchasedPendingMaterialPlanRate_部分消耗_按折成品量扣除()
    {
        // consumedEq = 227.5 × 700 ÷ 455 = 350 → (700 − 350) ÷ 1000 × 100 = 35
        MaterialPlanEstimateHelper.ComputePurchasedPendingMaterialPlanRate(
            isFixedFamily: false, totalQuantity: 100m, totalWeight: 1000m,
            effectiveDelivered: 700m, actualOrderWeight: 455m, consumedWeight: 227.5m)
            .Should().Be(35m);
    }

    [Fact]
    public void ComputePurchasedPendingMaterialPlanRate_消耗超实购_返回0()
    {
        MaterialPlanEstimateHelper.ComputePurchasedPendingMaterialPlanRate(
            isFixedFamily: false, totalQuantity: 100m, totalWeight: 1000m,
            effectiveDelivered: 700m, actualOrderWeight: 455m, consumedWeight: 455m)
            .Should().Be(0m);
    }

    [Fact]
    public void ComputePurchasedPendingMaterialPlanRate_实购量为0_返回0()
    {
        MaterialPlanEstimateHelper.ComputePurchasedPendingMaterialPlanRate(
            isFixedFamily: false, totalQuantity: 100m, totalWeight: 1000m,
            effectiveDelivered: 700m, actualOrderWeight: 0m, consumedWeight: 0m)
            .Should().Be(0m);
    }

    [Fact]
    public void ComputeEstimatedPendingRate_两率相加且负值归零()
    {
        MaterialPlanEstimateHelper.ComputeEstimatedPendingRate(30m, 35m).Should().Be(65m);
        MaterialPlanEstimateHelper.ComputeEstimatedPendingRate(-5m, 35m).Should().Be(35m);
    }

    // ========== 未投料·计划外（库料未开卡 × 0.9 ÷ 工单总重，2026-12-30 起统一口径） ==========

    [Fact]
    public void ComputeUnopenedPendingRate_未开卡乘0点9除以工单重量()
    {
        // 11 × 0.9 ÷ 2500 × 100 = 0.396
        MaterialPlanEstimateHelper.ComputeUnopenedPendingRate(2500m, 11m).Should().Be(0.396m);
    }

    [Fact]
    public void ComputeUnopenedPendingRate_工单重量为0_返回0()
    {
        MaterialPlanEstimateHelper.ComputeUnopenedPendingRate(0m, 11m).Should().Be(0m);
    }

    // ========== 估算投料总比（已投料 + 未投料 + 有效委外制成比，含钳制） ==========

    [Fact]
    public void ComputeEstimatedInputRatio_已投加未投计划内加未投计划外()
    {
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(60m, 0m, 25m, 4m, 0m).Should().Be(89m);
    }

    [Fact]
    public void ComputeEstimatedInputRatio_已投料含免检转入比()
    {
        // 已投料 = 工单流转比 60 + 订单成品免检转入工单比 4 + 未投计划内 5 + 未投计划外 6 + 有效委外制成比 0 = 75
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(60m, 4m, 5m, 6m, 0m).Should().Be(75m);
    }

    [Fact]
    public void ComputeEstimatedInputRatio_计入有效委外制成比()
    {
        // 60 + 4 + 5 + 6 + 10 = 85
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(60m, 4m, 5m, 6m, 10m).Should().Be(85m);
    }

    [Fact]
    public void ComputeEstimatedInputRatio_负值钳制为0()
    {
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(-10m, 0m, 0m, 5m, 0m).Should().Be(0m);
    }

    [Fact]
    public void ComputeEstimatedInputRatio_超过999钳制为999()
    {
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(900m, 0m, 200m, 0m, 0m).Should().Be(999m);
    }

    [Fact]
    public void ComputeEstimatedInputRatio_无未投料时等于工单流转比()
    {
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(87.5m, 0m, 0m, 0m, 0m).Should().Be(87.5m);
    }

}
