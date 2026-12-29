using FluentAssertions;
using MES.Core.Enums;
using MES.Services;
using MES.Data.Entities.Materials;
using MES.Data.Entities.WorkOrder;

namespace MES.Tests.Services;

/// <summary>
/// 计划用料成品比/状态计算器测试
///
/// 2026-12-30 口径：「计划用料成品比」= <b>总可产成品量</b> ÷ 工单合同成品需求，按计划行自身成材率折算、<b>不乘正品率</b>
/// （正品率只在反算原料需求时除一次，否则精确测算恒为 100%）。
/// 定尺族 = Σ(原料需求支数×投料倍率) + Σ成品采购支数（原料支数已是反算的四舍五入整支，成材率/正品率不参与支数比）；
/// 非定尺 = Σ(原料重量×成材率%) + Σ成品采购重量（成材率 ≤ 0 未填按 100% 处理）；
/// 成品比取整百分比，100% 即满足，超量上限定尺/非定尺统一 112%。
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

    // ========== 定尺（Fixed / MultiFixed）= 支数口径，原料只乘投料倍率，不乘正品率 ==========

    [Fact]
    public void ComputeWorkOrderRate_半成品采购定尺_按支数乘倍率_不乘正品率()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 50, InputMultiple = 2, QualifiedRate = 98, RequiredWeight = 5000m }, // 100 支
            new() { RequiredPieces = 10, InputMultiple = 2, QualifiedRate = 98, RequiredWeight = 1000m }, // 20 支
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        // (100 + 20) = 120 → 120%（QualifiedRate 98 不参与——正品率已在反算原料支数时除过）
        rate.Should().Be(120);
        status.Should().Be((int)MaterialPlanStatus.Excess);
    }

    [Fact]
    public void ComputeWorkOrderRate_成品采购定尺_按支数直接计算_不乘率()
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
    public void ComputeWorkOrderRate_圆棒穿孔定尺_按支数乘倍率_不乘正品率()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var piercingPlans = new List<RoundBarPiercingPlan>
        {
            new() { RequiredPieces = 40, InputMultiple = 2, QualifiedRate = 98, RequiredWeight = 4000m }, // 80 支
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, [], [], piercingPlans);

        // 40 × 2 = 80 → 80%（QualifiedRate 98 不参与）
        rate.Should().Be(80);
        status.Should().Be((int)MaterialPlanStatus.Partial);
    }

    [Fact]
    public void ComputeWorkOrderRate_定尺_真库样本_正品率不参与支数比()
    {
        // 定尺 131#:1：需求 36 支，成材率 92%、正品率 94%、每支产成 4；
        // 原料需求支数 = 36 ÷ 4 ÷ 94% = 9.574 → 四舍五入 10 支；
        // 成品比 = 10 × 4 ÷ 36 = 111.1% → 111%（≈ 1/0.94 = 106.4% 因四舍五入偏向工单，用户已确认）
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 36);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 10, InputMultiple = 4, QualifiedRate = 94, YieldRate = 92, RequiredWeight = 800m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(111);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    // ========== 非定尺（NonFixed / Range）= 重量口径，原料只乘成材率，不乘正品率 ==========

    [Fact]
    public void ComputeWorkOrderRate_半成品采购非定尺_按重量乘成材率_不乘正品率()
    {
        var wo = MakeWo(LengthStatus.Range, totalWeight: 10000m);

        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { YieldRate = 94, QualifiedRate = 50, RequiredWeight = 6000m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        // 6000 × 94% = 5640 / 10000 = 56.4% → 取整 56（QualifiedRate 50 不参与）
        rate.Should().Be(56);
        status.Should().Be((int)MaterialPlanStatus.Partial);
    }

    [Fact]
    public void ComputeWorkOrderRate_非定尺_只乘成材率_正品率不参与()
    {
        // 152#:1 样本：成品 152kg，成材率 90%，正品率 95% → 原料需求 = 152/0.9/0.95 ≈ 178kg；
        // 成品比 = 178 × 90% ÷ 152 ≈ 105.4% → 105%（≈ 1/0.95，不是 100%）
        var wo = MakeWo(LengthStatus.NonFixed, totalWeight: 152m);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { YieldRate = 90, QualifiedRate = 95, RequiredWeight = 178m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(105);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    [Fact]
    public void ComputeWorkOrderRate_成材率未填_按100百分比处理不折算()
    {
        // 定尺：不乘任何率 → 100 支/100 = 100%
        var fixedWo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var fixedSemi = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 100, InputMultiple = 1, QualifiedRate = 0, YieldRate = 0, RequiredWeight = 10000m },
        };
        PlanRateCalculator.ComputeWorkOrderRate(fixedWo, fixedSemi, [], []).rate.Should().Be(100);

        // 非定尺：成材率 0（未填）按 100% → 10000/10000 = 100%
        var nonFixedWo = MakeWo(LengthStatus.NonFixed, totalWeight: 10000m);
        var nonFixedSemi = new List<PurchaseSemiPlan>
        {
            new() { YieldRate = 0, QualifiedRate = 0, RequiredWeight = 10000m },
        };
        PlanRateCalculator.ComputeWorkOrderRate(nonFixedWo, nonFixedSemi, [], []).rate.Should().Be(100);
    }

    // ========== 多种计划叠加 ==========

    [Fact]
    public void ComputeWorkOrderRate_多种计划叠加_成品比求和()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 50, InputMultiple = 1, QualifiedRate = 98, RequiredWeight = 5000m }, // 50（不乘率）
        };
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 30, RequiredWeight = 3000m }, // 成品 30（不折算）
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, finishPlans, []);

        // 50 + 30 = 80
        rate.Should().Be(80);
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
            new() { RequiredPieces = 500, InputMultiple = 1, QualifiedRate = 98, RequiredWeight = 50000m }, // 500
        };
        var piercingPlans = new List<RoundBarPiercingPlan>
        {
            new() { RequiredPieces = 500, InputMultiple = 1, QualifiedRate = 98, RequiredWeight = 50000m }, // 500
        };
        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, finishPlans, piercingPlans);

        // 原料 1000 支 + 成品 500 = 1500 → 上限 999
        rate.Should().Be(999);
        status.Should().Be((int)MaterialPlanStatus.Excess);
    }

    [Fact]
    public void ComputeWorkOrderRate_多条原料计划合并求和_不逐条折算()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 34);

        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 17, InputMultiple = 1, QualifiedRate = 98, RequiredWeight = 1700m },
            new() { RequiredPieces = 17, InputMultiple = 1, QualifiedRate = 98, RequiredWeight = 1700m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        // 17 + 17 = 34 → 34/34 = 100%（不乘正品率，无取整问题）
        rate.Should().Be(100);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    // ========== 状态边界（定尺，成品采购不折算；超量上限统一 112%） ==========

    [Theory]
    [InlineData(0, MaterialPlanStatus.NotPlanned)]     // =0
    [InlineData(99, MaterialPlanStatus.Partial)]        // <100
    [InlineData(100, MaterialPlanStatus.Satisfied)]     // 100-112
    [InlineData(110, MaterialPlanStatus.Satisfied)]     // 100-112（旧 110 上限已取消）
    [InlineData(112, MaterialPlanStatus.Satisfied)]     // =上限不超量
    [InlineData(113, MaterialPlanStatus.Excess)]        // >112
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

    // ========== 定尺原料侧状态边界（不乘正品率，QualifiedRate=98 仅作反例） ==========

    [Theory]
    [InlineData(99, MaterialPlanStatus.Partial)]        // 99 → 99%（若旧口径乘98%会掉到97）
    [InlineData(100, MaterialPlanStatus.Satisfied)]     // 100 → 100
    [InlineData(112, MaterialPlanStatus.Satisfied)]     // 112 → 112（=上限不超量）
    [InlineData(113, MaterialPlanStatus.Excess)]        // 113 → 113
    public void ComputeWorkOrderRate_荒管采购定尺_按支数不乘正品率(int requiredPieces, MaterialPlanStatus expected)
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = requiredPieces, InputMultiple = 1, QualifiedRate = 98, RequiredWeight = requiredPieces * 100m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(requiredPieces);
        status.Should().Be((int)expected);
    }

    [Fact]
    public void ComputeWorkOrderRate_定尺21支_原料21支即满足()
    {
        // 21 × 1 = 21 → 21/21 = 100%
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 21);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 21, InputMultiple = 1, QualifiedRate = 98, RequiredWeight = 2100m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(100);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    [Fact]
    public void ComputeWorkOrderRate_定尺50支_原料51支超量前满足()
    {
        // 51 × 1 = 51 → 51/50 = 102% → 满足（≤112% 不算超量）
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 50);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 51, InputMultiple = 1, QualifiedRate = 98, RequiredWeight = 5100m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(102);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    [Theory]
    [InlineData(10000, 94, MaterialPlanStatus.Partial)]    // 94
    [InlineData(10638, 100, MaterialPlanStatus.Satisfied)] // 9999.72 → 100
    [InlineData(11914, 112, MaterialPlanStatus.Satisfied)] // 11199.16 → 112（=上限不超量）
    [InlineData(12000, 113, MaterialPlanStatus.Excess)]    // 11280 → 113
    public void ComputeWorkOrderRate_荒管采购非定尺_按成材率94折算(decimal requiredWeight, int expectedRate, MaterialPlanStatus expected)
    {
        var wo = MakeWo(LengthStatus.NonFixed, totalWeight: 10000m);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { YieldRate = 94, QualifiedRate = 100, RequiredWeight = requiredWeight },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(expectedRate);
        status.Should().Be((int)expected);
    }

    [Fact]
    public void ComputeWorkOrderRate_纯成品采购定尺_100即满足_不乘率()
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
            new() { RequiredPieces = 50, InputMultiple = 1, QualifiedRate = 98, RequiredWeight = 5000m }, // 50
        };
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 52, RequiredWeight = 5200m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, finishPlans, []);

        // 50 + 52 = 102
        rate.Should().Be(102);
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

    // ========== 计划用料成品比拆分（生产侧 = 荒管采购 + 圆棒穿孔 / 外购侧 = 成品采购） ==========

    [Fact]
    public void ComputeProductionPlanRate_荒管与圆棒穿孔求和_不含成品采购()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 30, InputMultiple = 1, QualifiedRate = 98, RequiredWeight = 3000m }, // 30
        };
        var piercingPlans = new List<RoundBarPiercingPlan>
        {
            new() { RequiredPieces = 20, InputMultiple = 2, QualifiedRate = 98, RequiredWeight = 2000m }, // 40
        };

        // 30 + 40 = 70 → 70%
        PlanRateCalculator.ComputeProductionPlanRate(wo, semiPlans, piercingPlans).Should().Be(70);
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
    public void ComputeWorkOrderRate_生产与外购拆分之和等于总成品比()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 33, InputMultiple = 1, QualifiedRate = 98, RequiredWeight = 3300m },
        };
        var piercingPlans = new List<RoundBarPiercingPlan>
        {
            new() { RequiredPieces = 12, InputMultiple = 1, QualifiedRate = 98, RequiredWeight = 1200m },
        };
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 41, RequiredWeight = 4100m },
        };

        var production = PlanRateCalculator.ComputeProductionPlanRate(wo, semiPlans, piercingPlans);
        var purchase = PlanRateCalculator.ComputePurchasePlanRate(wo, finishPlans);
        (decimal rate, _) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, finishPlans, piercingPlans);

        // 原料 33 + 12 = 45；45 + 41 = 86
        production.Should().Be(45);
        purchase.Should().Be(41);
        (production + purchase).Should().Be(rate);
    }

    // ========== 分类料占比文本（成品侧口径，与成品比同基数） ==========

    [Fact]
    public void ComputeProportionText_定尺_按成品侧支数口径()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 50, InputMultiple = 2, QualifiedRate = 94, RequiredWeight = 5000m }, // 100（不乘正品率）
        };
        var piercingPlans = new List<RoundBarPiercingPlan>
        {
            new() { RequiredPieces = 10, InputMultiple = 2, QualifiedRate = 90, RequiredWeight = 1000m }, // 20
        };
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 5, RequiredWeight = 500m }, // 成品不折
        };

        PlanRateCalculator.ComputeProportionText(wo, semiPlans, finishPlans, piercingPlans)
            .Should().Be("穿20% 荒100% 成5%");
    }

    [Fact]
    public void ComputeProportionText_非定尺_按成品侧重量口径()
    {
        var wo = MakeWo(LengthStatus.NonFixed, totalWeight: 1000m);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { YieldRate = 90, QualifiedRate = 80, RequiredWeight = 1000m }, // 1000×90% = 900 → 90%（正品率不参与）
        };
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredWeight = 100m }, // 10%
        };

        PlanRateCalculator.ComputeProportionText(wo, semiPlans, finishPlans, [])
            .Should().Be("荒90% 成10%");
    }

    [Fact]
    public void ComputeProportionText_无计划_返回null()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        PlanRateCalculator.ComputeProportionText(wo, [], [], []).Should().BeNull();
    }

    // ========== 统一状态判定（用料计划状态 / 估算用料状态共用；超量上限统一 112%） ==========

    [Theory]
    [InlineData(0, true, MaterialPlanStatus.NotPlanned)]
    [InlineData(99, true, MaterialPlanStatus.Partial)]
    [InlineData(100, true, MaterialPlanStatus.Satisfied)]
    [InlineData(112, true, MaterialPlanStatus.Satisfied)]
    [InlineData(113, true, MaterialPlanStatus.Excess)]
    [InlineData(99, false, MaterialPlanStatus.Partial)]
    [InlineData(100, false, MaterialPlanStatus.Satisfied)]
    [InlineData(112, false, MaterialPlanStatus.Satisfied)]
    [InlineData(113, false, MaterialPlanStatus.Excess)]
    public void EvaluateStatus_按成品比与统一超量上限112判定(int rate, bool isFixedFamily, MaterialPlanStatus expected)
    {
        var status = PlanRateCalculator.EvaluateStatus(
            rate, isFixedFamily,
            fixedSatisfied: 112m, nonFixedSatisfied: 112m, supplySatisfiedRate: 100m);

        status.Should().Be(expected);
    }

    [Fact]
    public void EvaluateStatus_满足线可配_高于满足线即部分()
    {
        var status = PlanRateCalculator.EvaluateStatus(
            100m, isFixedFamily: true,
            fixedSatisfied: 112m, nonFixedSatisfied: 112m, supplySatisfiedRate: 102m);

        status.Should().Be(MaterialPlanStatus.Partial);
    }
}
