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

    // ========== 定尺（Fixed）= 按支数计算 ==========

    [Fact]
    public void ComputeWorkOrderRate_半成品采购定尺_按支数乘倍率计算()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 50, InputMultiple = 2, RequiredWeight = 5000m }, // 50*2=100 → 100/100*100=100%
            new() { RequiredPieces = 10, InputMultiple = 2, RequiredWeight = 1000m }, // 10*2=20 → +20% → 120% 总分
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        // (50*2 + 10*2) / 100 * 100 = 120
        rate.Should().Be(120);
        status.Should().Be((int)MaterialPlanStatus.Excess);
    }

    [Fact]
    public void ComputeWorkOrderRate_成品采购定尺_按支数直接计算()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 80, RequiredWeight = 8000m },
            new() { RequiredPiece = 20, RequiredWeight = 2000m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, [], finishPlans, []);

        // (80 + 20) / 100 * 100 = 100
        rate.Should().Be(100);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    [Fact]
    public void ComputeWorkOrderRate_圆棒穿孔定尺_按支数乘倍率计算()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var piercingPlans = new List<RoundBarPiercingPlan>
        {
            new() { RequiredPieces = 40, InputMultiple = 2, RequiredWeight = 4000m }, // 40*2=80 → 80/100*100=80%
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, [], [], piercingPlans);

        rate.Should().Be(80);
        status.Should().Be((int)MaterialPlanStatus.Partial);
    }

    // ========== 非定尺（非 Fixed）= 按重量计算 ==========

    [Fact]
    public void ComputeWorkOrderRate_半成品采购非定尺_按重量计算()
    {
        var wo = MakeWo(LengthStatus.Range, totalWeight: 10000m);

        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredWeight = 6000m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        // 6000 / 10000 * 100 = 60
        rate.Should().Be(60);
        status.Should().Be((int)MaterialPlanStatus.Partial);
    }

    // ========== 多种计划叠加 ==========

    [Fact]
    public void ComputeWorkOrderRate_多种计划叠加_满足率求和()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);

        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 50, InputMultiple = 1, RequiredWeight = 5000m }, // 50/100*100=50%
        };
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 30, RequiredWeight = 3000m }, // 30/100*100=30%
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

        // 每个计划给 500%，共 1500%，但上限 999
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 500, RequiredWeight = 50000m }, // 500%
        };
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 500, InputMultiple = 1, RequiredWeight = 50000m }, // 500%
        };
        var piercingPlans = new List<RoundBarPiercingPlan>
        {
            new() { RequiredPieces = 500, InputMultiple = 1, RequiredWeight = 50000m }, // 500%
        };
        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, finishPlans, piercingPlans);

        rate.Should().Be(999);
        status.Should().Be((int)MaterialPlanStatus.Excess);
    }

    // ========== 状态边界（Fixed） ==========

    [Theory]
    [InlineData(0, MaterialPlanStatus.NotPlanned)]     // =0
    [InlineData(99, MaterialPlanStatus.Partial)]        // <100
    [InlineData(100, MaterialPlanStatus.Satisfied)]     // 100-110
    [InlineData(101, MaterialPlanStatus.Satisfied)]     // 100-110
    [InlineData(102, MaterialPlanStatus.Satisfied)]     // 100-110
    [InlineData(110, MaterialPlanStatus.Satisfied)]     // 100-110
    [InlineData(111, MaterialPlanStatus.Excess)]        // >110
    public void CalculateOverallStatus_Fixed边界值(int totalRate, MaterialPlanStatus expected)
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

    // ========== 满足下限（含损耗折算；成品采购不折算） ==========

    [Theory]
    [InlineData(99, MaterialPlanStatus.Partial)]    // 99×100/102 = 97.06
    [InlineData(100, MaterialPlanStatus.Partial)]   // 100×100/102 = 98.04（损耗后不足）
    [InlineData(101, MaterialPlanStatus.Partial)]   // 101×100/102 = 99.02
    [InlineData(102, MaterialPlanStatus.Satisfied)] // 102×100/102 = 100
    [InlineData(110, MaterialPlanStatus.Satisfied)]
    [InlineData(111, MaterialPlanStatus.Excess)]
    public void ComputeWorkOrderRate_荒管采购定尺_满足下限102(int totalRate, MaterialPlanStatus expected)
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = totalRate, InputMultiple = 1, RequiredWeight = totalRate * 100m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(totalRate);
        status.Should().Be((int)expected);
    }

    // ========== 小批量（仅定尺按支数，支数 ≤ SmallBatchMaxQty）==========

    [Fact]
    public void ComputeWorkOrderRate_定尺20支小单_荒管100_不套损耗折算_满足()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 20);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 20, InputMultiple = 1, RequiredWeight = 2000m }, // 20/20 = 100%
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(100);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    [Fact]
    public void ComputeWorkOrderRate_定尺21支_超过小批量阈值_荒管100仍部分()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 21);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 21, InputMultiple = 1, RequiredWeight = 2100m }, // 100×100/102 = 98.04
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(100);
        status.Should().Be((int)MaterialPlanStatus.Partial);
    }

    [Fact]
    public void ComputeWorkOrderRate_小批量阈值可配_传0时禁用_荒管100转部分()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 20);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 20, InputMultiple = 1, RequiredWeight = 2000m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(
            wo, semiPlans, [], [], smallBatchMaxQty: 0m);

        rate.Should().Be(100);
        status.Should().Be((int)MaterialPlanStatus.Partial);
    }

    [Fact]
    public void ComputeWorkOrderRate_小批量满足率可配_传102时荒管100转部分()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 20);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 20, InputMultiple = 1, RequiredWeight = 2000m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(
            wo, semiPlans, [], [], smallBatchSatisfiedRate: 102m);

        rate.Should().Be(100);
        status.Should().Be((int)MaterialPlanStatus.Partial);
    }

    [Theory]
    [InlineData(104, MaterialPlanStatus.Partial)]   // 104×100/105 = 99.05
    [InlineData(105, MaterialPlanStatus.Satisfied)] // 105×100/105 = 100
    [InlineData(120, MaterialPlanStatus.Satisfied)]
    [InlineData(121, MaterialPlanStatus.Excess)]
    public void ComputeWorkOrderRate_荒管采购非定尺_满足下限105(int totalRate, MaterialPlanStatus expected)
    {
        var wo = MakeWo(LengthStatus.NonFixed, totalWeight: 10000m);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredWeight = totalRate * 100m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, [], []);

        rate.Should().Be(totalRate);
        status.Should().Be((int)expected);
    }

    [Fact]
    public void ComputeWorkOrderRate_纯成品采购定尺_100即满足_不套损耗折算()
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
    public void ComputeWorkOrderRate_外购成品下限可配_传103时100视作部分()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 100, RequiredWeight = 10000m },
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(
            wo, [], finishPlans, [], finishedPurchasePartial: 103m);

        // 100×100/103 = 97.09 → 部分（证明外购成品下限来自配置而非写死 100）
        rate.Should().Be(100);
        status.Should().Be((int)MaterialPlanStatus.Partial);
    }

    [Fact]
    public void ComputeWorkOrderRate_荒管50_成品52_混合_满足()
    {
        var wo = MakeWo(LengthStatus.Fixed, totalQty: 100);
        var semiPlans = new List<PurchaseSemiPlan>
        {
            new() { RequiredPieces = 50, InputMultiple = 1, RequiredWeight = 5000m }, // 生产侧 50%
        };
        var finishPlans = new List<PurchaseFinishedPlan>
        {
            new() { RequiredPiece = 52, RequiredWeight = 5200m },                     // 成品 52%
        };

        (decimal rate, int status) = PlanRateCalculator.ComputeWorkOrderRate(wo, semiPlans, finishPlans, []);

        // 52 + 50×100/102 = 101.02 → 满足
        rate.Should().Be(102);
        status.Should().Be((int)MaterialPlanStatus.Satisfied);
    }

    // ========== 状态边界（非 Fixed） ==========

    [Theory]
    [InlineData(0, MaterialPlanStatus.NotPlanned)]     // =0
    [InlineData(99, MaterialPlanStatus.Partial)]        // <100
    [InlineData(100, MaterialPlanStatus.Satisfied)]     // 100-120
    [InlineData(104, MaterialPlanStatus.Satisfied)]     // 100-120
    [InlineData(105, MaterialPlanStatus.Satisfied)]     // 100-120
    [InlineData(120, MaterialPlanStatus.Satisfied)]     // 100-120
    [InlineData(121, MaterialPlanStatus.Excess)]        // >120
    public void CalculateOverallStatus_非Fixed边界值(int totalRate, MaterialPlanStatus expected)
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
            new() { RequiredPieces = 20, InputMultiple = 2, RequiredWeight = 2000m }, // 20*2=40
        };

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

        // 33 + 12 + 41 = 86，拆分口径按左右两侧分别求和无损
        production.Should().Be(45);
        purchase.Should().Be(41);
        (production + purchase).Should().Be(rate);
    }

    // ========== 统一状态判定（用料计划状态 / 估算用料状态共用） ==========

    [Fact]
    public void EvaluateStatus_定尺小单_小批量满足率生效()
    {
        var status = PlanRateCalculator.EvaluateStatus(
            100m, 100m, 0m,
            isFixedFamily: true, totalQuantity: 20m,
            fixedSatisfied: 110m, nonFixedSatisfied: 120m,
            fixedPartial: 102m, nonFixedPartial: 105m, finishedPurchasePartial: 100m,
            smallBatchMaxQty: 20m, smallBatchSatisfiedRate: 100m);

        status.Should().Be(MaterialPlanStatus.Satisfied);
    }

    [Fact]
    public void EvaluateStatus_定尺超小批量阈值_按损耗下限判定部分()
    {
        var status = PlanRateCalculator.EvaluateStatus(
            100m, 100m, 0m,
            isFixedFamily: true, totalQuantity: 21m,
            fixedSatisfied: 110m, nonFixedSatisfied: 120m,
            fixedPartial: 102m, nonFixedPartial: 105m, finishedPurchasePartial: 100m,
            smallBatchMaxQty: 20m, smallBatchSatisfiedRate: 100m);

        status.Should().Be(MaterialPlanStatus.Partial);
    }

    [Fact]
    public void EvaluateStatus_纯外购_成品下限100即满足()
    {
        var status = PlanRateCalculator.EvaluateStatus(
            100m, 0m, 100m,
            isFixedFamily: true, totalQuantity: 100m,
            fixedSatisfied: 110m, nonFixedSatisfied: 120m,
            fixedPartial: 102m, nonFixedPartial: 105m, finishedPurchasePartial: 100m,
            smallBatchMaxQty: 20m, smallBatchSatisfiedRate: 100m);

        status.Should().Be(MaterialPlanStatus.Satisfied);
    }

    [Fact]
    public void EvaluateStatus_生产侧足额外购侧全缺_损耗折算后仍部分()
    {
        var status = PlanRateCalculator.EvaluateStatus(
            50m, 50m, 0m,
            isFixedFamily: true, totalQuantity: 100m,
            fixedSatisfied: 110m, nonFixedSatisfied: 120m,
            fixedPartial: 102m, nonFixedPartial: 105m, finishedPurchasePartial: 100m,
            smallBatchMaxQty: 20m, smallBatchSatisfiedRate: 100m);

        // 50 × 100 / 102 = 49.02 < 100
        status.Should().Be(MaterialPlanStatus.Partial);
    }

    [Fact]
    public void EvaluateStatus_零满足率_未计划()
    {
        var status = PlanRateCalculator.EvaluateStatus(
            0m, 0m, 0m,
            isFixedFamily: true, totalQuantity: 100m,
            fixedSatisfied: 110m, nonFixedSatisfied: 120m,
            fixedPartial: 102m, nonFixedPartial: 105m, finishedPurchasePartial: 100m,
            smallBatchMaxQty: 20m, smallBatchSatisfiedRate: 100m);

        status.Should().Be(MaterialPlanStatus.NotPlanned);
    }

    [Fact]
    public void EvaluateStatus_超过满足上限_超量()
    {
        var status = PlanRateCalculator.EvaluateStatus(
            111m, 111m, 0m,
            isFixedFamily: true, totalQuantity: 100m,
            fixedSatisfied: 110m, nonFixedSatisfied: 120m,
            fixedPartial: 102m, nonFixedPartial: 105m, finishedPurchasePartial: 100m,
            smallBatchMaxQty: 20m, smallBatchSatisfiedRate: 100m);

        status.Should().Be(MaterialPlanStatus.Excess);
    }
}
