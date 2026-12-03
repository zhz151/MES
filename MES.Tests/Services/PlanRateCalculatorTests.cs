using FluentAssertions;
using MES.Core.Enums;
using MES.Data.Entities;
using MES.Services;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.WorkOrder;

namespace MES.Tests.Services;

/// <summary>
/// 用料计划满足率/状态计算器测试
///
/// 2026-11-13 口径：满足率 = <b>成品侧可交付量</b> ÷ 工单需求。
/// 定尺族 = ROUND(Σ原料支数×投料倍率×计划成品率98%, 0) + Σ成品采购支数；
/// 非定尺 = Σ原料重量×计划成品率94% + Σ成品采购重量；
/// 满足率一律取整百分比，状态 100% 即满足（超量上限 定尺 110 / 非定尺 112）。
/// </summary>
public class PlanRateCalculatorTests
{
    // ========== Helper：快速构建 WorkOrder ==========

    private static MES.Data.Entities.WorkOrder.WorkOrder MakeWo(LengthStatus lengthStatus, int totalQty = 100, decimal totalWeight = 10000m)
    {
        return new MES.Data.Entities.WorkOrder.WorkOrder
        {
            WorkOrderNo = "WO-TEST",
            LengthStatus = lengthStatus,
            TotalQuantity = totalQty,
            TotalWeight = totalWeight,
            RowVersion = new byte[8],
            CreatedBy = "tester",
        };
    }

    // ========== 无计划 ==========

    [Fact]
    public void ComputeWorkOrderRate_空计划_返回NotPlanned()
    {
        var wo = MakeWo(LengthStatus.Fixed);

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, [], [], []);

        rate.Should().Be(0);
        status.Should().Be((int)MaterialPlanStatus.NotPlanned);
    }

    // ========== 定尺（Fixed / MultiFixed）= 支数口径，原料乘计划成品率 ==========

    [Fact]
    public void ComputeWorkOrderRate_半成品采购定尺_按支数乘倍率再乘计划成品率()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 50, InputMultiple = 2, RequiredWeight = 5000m }, // 100 支
            new() { RequiredPieces = 10, InputMultiple = 2, RequiredWeight = 1000m }, // 20 支
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        // (100 + 20) × 98% = 117.6 → 整支 ROUND 118 → 118/100 = 118%
        rate.Should().Be(118);
        status.Should().Be((int)MaterialPlanStatus.Excess);
    }

    [Fact]
    public void ComputeWorkOrderRate_成品采购定尺_按支数直接计算_不乘计划成品率()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 80, RequiredWeight = 8000m },
            new() { RequiredPiece = 20, RequiredWeight = 2000m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, [], finishPlans, []);

        // 成品直采不经生产：(80 + 20) / 100 = 100%
        rate.Should().Be(100);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    [Fact]
    public void ComputeWorkOrderRate_圆棒穿孔定尺_按支数乘倍率再乘计划成品率()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var piercingPlans = new List<RoundBarPiercingPlan>
        {
            new() { RequiredPieces = 40, InputMultiple = 2, RequiredWeight = 4000m }, // 80 支
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, [], [], piercingPlans);

        // 80 × 98% = 78.4 → 整支 ROUND 78 → 78%
        rate.Should().Be(78);
        status.Should().Be((int)MaterialPlanStatus.Partial);
    }

    // ========== 非定尺（NonFixed / Range）= 重量口径，原料乘计划成品率 ==========

    [Fact]
    public void ComputeWorkOrderRate_半成品采购非定尺_按重量乘计划成品率()
    {
        var wo = MakeWo(LengthStatus.Range, totalWeight: 10000m);

        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredWeight = 6000m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        // 6000 × 94% = 5640 / 10000 = 56.4% → 取整 56
        rate.Should().Be(56);
        status.Should().Be((int)MaterialPlanStatus.Partial);
    }

    // ========== 多种计划叠加 ==========

    [Fact]
    public void ComputeWorkOrderRate_多种计划叠加_满足率求和()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 50, InputMultiple = 1, RequiredWeight = 5000m }, // 50 → 49
        };
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 30, RequiredWeight = 3000m }, // 成品 30（不折算）
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, finishPlans, []);

        // 50×98% = 49 → ROUND 49；49 + 30 = 79
        rate.Should().Be(79);
        status.Should().Be((int)MaterialPlanStatus.Partial);
    }

    [Fact]
    public void ComputeWorkOrderRate_多种计划叠加_上限999()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 500, RequiredWeight = 50000m }, // 500
        };
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 500, InputMultiple = 1, RequiredWeight = 50000m }, // 500
        };
        var piercingPlans = new List<RoundBarPiercingPlan>
        {
            new() { RequiredPieces = 500, InputMultiple = 1, RequiredWeight = 50000m }, // 500
        };
        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, finishPlans, piercingPlans);

        // 原料 1000 支 × 98% = 980（先合并再取整）+ 成品 500 = 1480 → 上限 999
        rate.Should().Be(999);
        status.Should().Be((int)MaterialPlanStatus.Excess);
    }

    [Fact]
    public void ComputeWorkOrderRate_多条原料计划先合并再取整_避免逐条取整多算支数()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 34);

        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 17, InputMultiple = 1, RequiredWeight = 1700m },
            new() { RequiredPieces = 17, InputMultiple = 1, RequiredWeight = 1700m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        // 合并后 34 × 98% = 33.32 → ROUND 33 → 33/34 = 97.06 → 97%
        // （若逐条取整：ROUND(16.66)=17 ×2 = 34 → 100%，会虚高 1 支）
        rate.Should().Be(97);
        status.Should().Be((int)MaterialPlanStatus.Partial);
    }

    // ========== 状态边界（定尺，成品采购不折算） ==========

    [Theory]
    [InlineData(0, MaterialPlanStatus.NotPlanned)]     // =0
    [InlineData(99, MaterialPlanStatus.Partial)]        // <100
    [InlineData(100, MaterialPlanStatus.Satisfied)]     // 100-110
    [InlineData(101, MaterialPlanStatus.Satisfied)]     // 100-110
    [InlineData(102, MaterialPlanStatus.Satisfied)]     // 100-110
    [InlineData(110, MaterialPlanStatus.Satisfied)]     // 100-110
    [InlineData(111, MaterialPlanStatus.Excess)]        // >110
    public void ComputeWorkOrderRate_定尺状态边界_成品采购(int totalRate, MaterialPlanStatus expected)
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = totalRate, RequiredWeight = totalRate * 100m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, [], finishPlans, []);

        rate.Should().Be(totalRate);
        status.Should().Be((int)expected);
    }

    // ========== 计划成品率折算后的状态边界 ==========

    [Theory]
    [InlineData(100, 98, MaterialPlanStatus.Partial)]    // 98
    [InlineData(102, 100, MaterialPlanStatus.Satisfied)] // 99.96 → 100
    [InlineData(112, 110, MaterialPlanStatus.Satisfied)] // 109.76 → 110（=上限不超量）
    [InlineData(113, 111, MaterialPlanStatus.Excess)]    // 110.74 → 111
    public void ComputeWorkOrderRate_荒管采购定尺_按计划成品率98折算(int requiredPieces, int expectedRate, MaterialPlanStatus expected)
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = requiredPieces, InputMultiple = 1, RequiredWeight = requiredPieces * 100m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(expectedRate);
        status.Should().Be((int)expected);
    }

    [Fact]
    public void ComputeWorkOrderRate_定尺21支_原料21支整支取整后满足()
    {
        // 21 × 98% = 20.58 → ROUND 21 → 21/21 = 100%（小批量特例已随整支取整失效，无需配置）
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 21);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 21, InputMultiple = 1, RequiredWeight = 2100m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(100);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    [Fact]
    public void ComputeWorkOrderRate_定尺50支_原料51支整支取整后满足()
    {
        // 51 × 98% = 49.98 → ROUND 50 → 50/50 = 100%（原口径会掉到 99.96% 判部分）
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 50);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 51, InputMultiple = 1, RequiredWeight = 5100m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(100);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    [Theory]
    [InlineData(10000, 94, MaterialPlanStatus.Partial)]    // 94
    [InlineData(10638, 100, MaterialPlanStatus.Satisfied)] // 9999.72 → 100
    [InlineData(11914, 112, MaterialPlanStatus.Satisfied)] // 11199.16 → 112（=上限不超量）
    [InlineData(12000, 113, MaterialPlanStatus.Excess)]    // 11280 → 113
    public void ComputeWorkOrderRate_荒管采购非定尺_按计划成品率94折算(decimal requiredWeight, int expectedRate, MaterialPlanStatus expected)
    {
        var wo = MakeWo(LengthStatus.NonFixed, totalWeight: 10000m);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredWeight = requiredWeight },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(expectedRate);
        status.Should().Be((int)expected);
    }

    [Fact]
    public void ComputeWorkOrderRate_纯成品采购定尺_100即满足_不乘计划成品率()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 100, RequiredWeight = 10000m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, [], finishPlans, []);

        rate.Should().Be(100);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    [Fact]
    public void ComputeWorkOrderRate_荒管50_成品52_混合_满足()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 50, InputMultiple = 1, RequiredWeight = 5000m }, // 50 × 98% = 49
        };
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 52, RequiredWeight = 5200m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, finishPlans, []);

        // 49 + 52 = 101
        rate.Should().Be(101);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    // ========== 状态边界（非定尺，成品采购不折算） ==========

    [Theory]
    [InlineData(0, MaterialPlanStatus.NotPlanned)]     // =0
    [InlineData(99, MaterialPlanStatus.Partial)]        // <100
    [InlineData(100, MaterialPlanStatus.Satisfied)]     // 100-112
    [InlineData(104, MaterialPlanStatus.Satisfied)]     // 100-112
    [InlineData(105, MaterialPlanStatus.Satisfied)]     // 100-112
    [InlineData(112, MaterialPlanStatus.Satisfied)]     // 100-112（=上限不超量）
    [InlineData(113, MaterialPlanStatus.Excess)]        // >112
    public void ComputeWorkOrderRate_非定尺状态边界_成品采购(int totalRate, MaterialPlanStatus expected)
    {
        var wo = MakeWo(LengthStatus.NonFixed, totalQty: 100);

        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = totalRate, RequiredWeight = totalRate * 100m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, [], finishPlans, []);

        rate.Should().Be(totalRate);
        status.Should().Be((int)expected);
    }

    // ========== 零值保护 ==========

    [Fact]
    public void ComputeWorkOrderRate_工单数量为0_返回0()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 0);

        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 50, RequiredWeight = 5000m },
        };

        (decimal rate, _) = PlanRateCalculator.ComputeWorkOrderRate(wo, [], finishPlans, []);

        rate.Should().Be(0);
    }

    // ========== 满足率拆分（生产侧 = 荒管采购 + 圆棒穿孔 / 外购侧 = 成品采购） ==========

    [Fact]
    public void ComputeProductionPlanRate_荒管与圆棒穿孔求和_不含成品采购()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 30, InputMultiple = 1, RequiredWeight = 3000m }, // 30
        };
        var piercingPlans = new List<RoundBarPiercingPlan>
        {
            new() { RequiredPieces = 20, InputMultiple = 2, RequiredWeight = 2000m }, // 40
        };

        // (30 + 40) × 98% = 68.6 → ROUND 69 → 69%
        PlanRateCalculator.ComputeProductionPlanRate(wo, semiPlans, piercingPlans).Should().Be(69);
        PlanRateCalculator.ComputePurchasePlanRate(wo, []).Should().Be(0);
    }

    [Fact]
    public void ComputePurchasePlanRate_成品采购按支数直接计算_不进入生产侧()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 80, RequiredWeight = 8000m },
        };

        PlanRateCalculator.ComputePurchasePlanRate(wo, finishPlans).Should().Be(80);
        PlanRateCalculator.ComputeProductionPlanRate(wo, [], []).Should().Be(0);
    }

    [Fact]
    public void ComputeWorkOrderRate_生产与外购拆分之和等于总满足率()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 33, InputMultiple = 1, RequiredWeight = 3300m },
        };
        var piercingPlans = new List<RoundBarPiercingPlan>
        {
            new() { RequiredPieces = 12, InputMultiple = 1, RequiredWeight = 1200m },
        };
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 41, RequiredWeight = 4100m },
        };

        var production = PlanRateCalculator.ComputeProductionPlanRate(wo, semiPlans, piercingPlans);
        var purchase = PlanRateCalculator.ComputePurchasePlanRate(wo, finishPlans);
        (decimal rate, _) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, finishPlans, piercingPlans);

        // 原料 45 × 98% = 44.1 → ROUND 44；44 + 41 = 85（两路径同为「先合并再取整」）
        production.Should().Be(44);
        purchase.Should().Be(41);
        (production + purchase).Should().Be(rate);
    }

    // ========== 统一状态判定（用料计划状态 / 估算用料状态共用） ==========

    [Theory]
    [InlineData(0, true, MaterialPlanStatus.NotPlanned)]
    [InlineData(99, true, MaterialPlanStatus.Partial)]
    [InlineData(100, true, MaterialPlanStatus.Satisfied)]
    [InlineData(110, true, MaterialPlanStatus.Satisfied)]
    [InlineData(111, true, MaterialPlanStatus.Excess)]
    [InlineData(99, false, MaterialPlanStatus.Partial)]
    [InlineData(100, false, MaterialPlanStatus.Satisfied)]
    [InlineData(112, false, MaterialPlanStatus.Satisfied)]
    [InlineData(113, false, MaterialPlanStatus.Excess)]
    public void EvaluateStatus_按成品侧满足率与超量上限判定(int rate, bool isFixedFamily, MaterialPlanStatus expected)
    {
        var status = PlanRateCalculator.EvaluateStatus(
            rate, isFixedFamily,
            fixedSatisfied: 110m, nonFixedSatisfied: 112m, supplySatisfiedRate: 100m);

        status.Should().Be(expected);
    }

    [Fact]
    public void EvaluateStatus_满足线可配_高于满足线即部分()
    {
        var status = PlanRateCalculator.EvaluateStatus(
            100m, isFixedFamily: true,
            fixedSatisfied: 110m, nonFixedSatisfied: 112m, supplySatisfiedRate: 102m);

        status.Should().Be(MaterialPlanStatus.Partial);
    }
}
