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
        // (10 + 5) × 2 = 30 → ×98% = 29.4 → 整支 ROUND = 29 → 29 ÷ 100 × 100 = 29
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: true,
            totalQuantity: 100m, inputMultiple: 2,
            selfUsedQuantity: 10, splitQuantity: 5, unopenedQuantity: 0,
            totalWeight: 10000m, selfUsedWeight: 0m, splitInputWeight: 0m, unopenedWeight: 0m);

        rate.Should().Be(29m);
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
        // (1000 + 500 + 0.9×1000) × 94% ÷ 10000 × 100 = 22.56
        var rate = MaterialPlanEstimateHelper.ComputeUnplannedInputRate(
            isFixedFamily: false,
            totalQuantity: 100m, inputMultiple: 1,
            selfUsedQuantity: 0, splitQuantity: 0, unopenedQuantity: 0,
            totalWeight: 10000m, selfUsedWeight: 1000m, splitInputWeight: 500m, unopenedWeight: 1000m);

        rate.Should().Be(22.56m);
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

    // ========== 未投料·计划内（剩余计划比例法） ==========

    [Fact]
    public void ComputeRemainingPlanWeight_逐档扣已开卡与挪用且负值归零()
    {
        // 穿孔 2000−500−100−50=1350；荒管 1000−1200 归零；成品 800−700−300 归零
        var weight = MaterialPlanEstimateHelper.ComputeRemainingPlanWeight(
            piercingPlan: 2000m, piercingSelfUsed: 500m, piercingDiverted: 150m,
            semiPlan: 1000m, semiSelfUsed: 1200m, semiDiverted: 0m,
            finishPlan: 800m, finishSelfUsed: 700m, finishDiverted: 300m,
            piercingNonPickOut: 0m, semiNonPickOut: 0m, finishNonPickOut: 0m);

        weight.Should().Be(1350m);
    }

    [Fact]
    public void ComputeRemainingPlanWeight_三档独立归零不互相外溢()
    {
        // 荒管档：计划 1000 − 已开卡 0 = 1000；成品档：计划 500 − 已开卡 0 = 500（两档合计，不互相影响）
        var weight = MaterialPlanEstimateHelper.ComputeRemainingPlanWeight(
            piercingPlan: 0m, piercingSelfUsed: 0m, piercingDiverted: 0m,
            semiPlan: 1000m, semiSelfUsed: 0m, semiDiverted: 0m,
            finishPlan: 500m, finishSelfUsed: 0m, finishDiverted: 0m,
            piercingNonPickOut: 0m, semiNonPickOut: 0m, finishNonPickOut: 0m);

        weight.Should().Be(1500m);
    }

    [Fact]
    public void ComputeRemainingPlanWeight_扣非生产领用出库_已离开到料批的量从剩余计划排除()
    {
        // 2026-12-05：非生产领用出库全部量从各档剩余计划扣减。
        // 穿孔 2000 − 已开卡 500 − 非生产出库 300 = 1200；荒管 1000 − 非生产出库 800 = 200；成品 500 − 非生产出库 600 → 归零
        var weight = MaterialPlanEstimateHelper.ComputeRemainingPlanWeight(
            piercingPlan: 2000m, piercingSelfUsed: 500m, piercingDiverted: 0m,
            semiPlan: 1000m, semiSelfUsed: 0m, semiDiverted: 0m,
            finishPlan: 500m, finishSelfUsed: 0m, finishDiverted: 0m,
            piercingNonPickOut: 300m, semiNonPickOut: 800m, finishNonPickOut: 600m);

        weight.Should().Be(1400m);
    }

    [Fact]
    public void ComputeRemainingPlanRate_按剩余占计划比例乘满足率()
    {
        // 剩余 1000 ÷ 计划 4000 × 满足率 80 = 20
        MaterialPlanEstimateHelper.ComputeRemainingPlanRate(4000m, 1000m, 80m).Should().Be(20m);
    }

    [Fact]
    public void ComputeRemainingPlanRate_计划总重量为0_返回0()
    {
        MaterialPlanEstimateHelper.ComputeRemainingPlanRate(0m, 0m, 80m).Should().Be(0m);
    }

    // ========== 未投料·计划外（库料未开卡 × 0.9） ==========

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

    // ========== 估算投料总比（已投料 + 未投料 + 未开卡委外制成比，含钳制） ==========

    [Fact]
    public void ComputeEstimatedInputRatio_已投加未投计划内加未投计划外()
    {
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(60m, 0m, 25m, 4m, 0m).Should().Be(89m);
    }

    [Fact]
    public void ComputeEstimatedInputRatio_已投料含免检转入比()
    {
        // 已投料 = 工单流转比 60 + 订单成品免检转入工单比 4 + 未投计划内 5 + 未投计划外 6 + 未开卡委外制成比 0 = 75
        MaterialPlanEstimateHelper.ComputeEstimatedInputRatio(60m, 4m, 5m, 6m, 0m).Should().Be(75m);
    }

    [Fact]
    public void ComputeEstimatedInputRatio_计入未开卡委外制成比()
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

    // ========== 未开卡委外制成比（有效制成比 − 开卡委外制成比，含回收状态二分） ==========

    [Fact]
    public void ComputeSubProdUnopenedMadeRatio_无委外制成单_返回0()
    {
        MaterialPlanEstimateHelper.ComputeSubProdUnopenedMadeRatio(
            isFixedFamily: true, subProdMadeRatio: null, recoveryFinished: false,
            recoveredQty: null, totalQuantity: 100, recoveredWeight: null, totalWeight: 10000m,
            openedMadeRatio: 30m).Should().Be(0m);
    }

    [Fact]
    public void ComputeSubProdUnopenedMadeRatio_回收未结束_用计划制成比减开卡比()
    {
        // 计划制成比 120 − 开卡委外制成比 30 = 90
        MaterialPlanEstimateHelper.ComputeSubProdUnopenedMadeRatio(
            isFixedFamily: true, subProdMadeRatio: 120m, recoveryFinished: false,
            recoveredQty: 1, totalQuantity: 100, recoveredWeight: null, totalWeight: 10000m,
            openedMadeRatio: 30m).Should().Be(90m);
    }

    [Fact]
    public void ComputeSubProdUnopenedMadeRatio_委外尚未开卡_全额计入()
    {
        // 开卡委外制成比 0（委外回厂未开卡）→ 未开卡部分 = 有效制成比 120 全额计入，不被自产流转侵蚀
        MaterialPlanEstimateHelper.ComputeSubProdUnopenedMadeRatio(
            isFixedFamily: true, subProdMadeRatio: 120m, recoveryFinished: false,
            recoveredQty: null, totalQuantity: 100, recoveredWeight: null, totalWeight: 10000m,
            openedMadeRatio: 0m).Should().Be(120m);
    }

    [Fact]
    public void ComputeSubProdUnopenedMadeRatio_回收已结束_定尺按回收支比替换()
    {
        // 实际回收比 = 95 ÷ 100 × 100 = 95；95 − 40 = 55
        MaterialPlanEstimateHelper.ComputeSubProdUnopenedMadeRatio(
            isFixedFamily: true, subProdMadeRatio: 100m, recoveryFinished: true,
            recoveredQty: 95, totalQuantity: 100, recoveredWeight: null, totalWeight: 10000m,
            openedMadeRatio: 40m).Should().Be(55m);
    }

    [Fact]
    public void ComputeSubProdUnopenedMadeRatio_回收已结束_非定尺按回收重比替换()
    {
        // 实际回收比 = 9500 ÷ 10000 × 100 = 95；95 − 40 = 55
        MaterialPlanEstimateHelper.ComputeSubProdUnopenedMadeRatio(
            isFixedFamily: false, subProdMadeRatio: 100m, recoveryFinished: true,
            recoveredQty: null, totalQuantity: 100, recoveredWeight: 9500m, totalWeight: 10000m,
            openedMadeRatio: 40m).Should().Be(55m);
    }

    [Fact]
    public void ComputeSubProdUnopenedMadeRatio_开卡比大于有效制成比_钳制为零()
    {
        MaterialPlanEstimateHelper.ComputeSubProdUnopenedMadeRatio(
            isFixedFamily: true, subProdMadeRatio: 100m, recoveryFinished: true,
            recoveredQty: 80, totalQuantity: 100, recoveredWeight: null, totalWeight: 10000m,
            openedMadeRatio: 120m).Should().Be(0m);
    }

    [Fact]
    public void ComputeSubProdUnopenedMadeRatio_回收已结束但回收量缺失_实际比记零()
    {
        MaterialPlanEstimateHelper.ComputeSubProdUnopenedMadeRatio(
            isFixedFamily: true, subProdMadeRatio: 100m, recoveryFinished: true,
            recoveredQty: null, totalQuantity: 100, recoveredWeight: null, totalWeight: 10000m,
            openedMadeRatio: 10m).Should().Be(0m);
    }
}
