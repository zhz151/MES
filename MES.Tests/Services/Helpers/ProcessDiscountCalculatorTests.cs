using FluentAssertions;
using MES.Core.Constants;
using MES.Data.Entities.Batch;
using MES.Services.Helpers;

namespace MES.Tests;

/// <summary>
/// 加工损耗率递减层计算器单测：第 1 道不扣 / 第 i 道扣 (i−1) 次 /
/// 附加成检计入道次并冻结其后道 / 在制检与工段全空不计道次 / 四舍五入取整。
/// </summary>
public class ProcessDiscountCalculatorTests
{
    private const decimal Rate = 0.025m;

    private static ProcessGroup Pg(int id, string name, int seq, bool withSection = true)
        => new()
        {
            Id = id,
            ProcessName = name,
            SequenceNumber = seq,
            // 任一工段有值即视为「工段非空」
            ColdRolling = withSection ? 1 : null
        };

    [Fact]
    public void Compute_第1道不扣减()
    {
        var steps = ProcessDiscountCalculator.Compute(
            new[] { Pg(1, ProcessKeys.RoughTubeProcessing, 1) }, 10000, Rate);

        steps.Should().HaveCount(1);
        steps[0].TheoreticalWeight.Should().Be(10000);
        steps[0].IsFrozen.Should().BeFalse();
    }

    [Fact]
    public void Compute_第2道扣1次_第3道扣2次()
    {
        var steps = ProcessDiscountCalculator.Compute(new[]
        {
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.ColdRoll60, 2),
            Pg(3, ProcessKeys.ColdDraw, 3)
        }, 10000, Rate);

        steps.Select(s => s.TheoreticalWeight).Should().Equal(10000, 9750, 9500);
    }

    [Fact]
    public void Compute_在制检不计道次_后续工序道次前移()
    {
        var steps = ProcessDiscountCalculator.Compute(new[]
        {
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.InProcessRepair, 2),
            Pg(3, ProcessKeys.ColdRoll60, 3)
        }, 10000, Rate);

        steps.Should().HaveCount(2);
        steps.Select(s => s.ProcessGroupId).Should().Equal(1, 3);
        // 冷轧成为第 2 道 → 9750
        steps[1].TheoreticalWeight.Should().Be(9750);
    }

    [Fact]
    public void Compute_工段全空的生产模式不计道次()
    {
        var steps = ProcessDiscountCalculator.Compute(new[]
        {
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.ColdRoll60, 2, withSection: false),
            Pg(3, ProcessKeys.ColdDraw, 3)
        }, 10000, Rate);

        steps.Should().HaveCount(2);
        steps.Select(s => s.ProcessGroupId).Should().Equal(1, 3);
        steps[1].TheoreticalWeight.Should().Be(9750);
    }

    [Fact]
    public void Compute_附加成检计入道次_其后道冻结为成检重量()
    {
        var steps = ProcessDiscountCalculator.Compute(new[]
        {
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.AdditionalFinalInspection, 2),
            Pg(3, ProcessKeys.ColdDraw, 3)
        }, 10000, Rate);

        // 成检是第 2 道 → 9750；其后道沿用 9750
        steps.Select(s => s.TheoreticalWeight).Should().Equal(10000, 9750, 9750);
        steps[1].IsFrozen.Should().BeFalse();
        steps[2].IsFrozen.Should().BeTrue();
    }

    [Fact]
    public void Compute_附加成检为末道_最终理论重量等于成检重量()
    {
        var steps = ProcessDiscountCalculator.Compute(new[]
        {
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.ColdRoll60, 2),
            Pg(3, ProcessKeys.AdditionalFinalInspection, 3)
        }, 10000, Rate);

        steps.Select(s => s.TheoreticalWeight).Should().Equal(10000, 9750, 9500);
        ProcessDiscountCalculator.GetFinalWeight(steps).Should().Be(9500);
    }

    [Fact]
    public void Compute_无成检_最终理论重量为有效道次数减1层()
    {
        var steps = ProcessDiscountCalculator.Compute(new[]
        {
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.ColdRoll60, 2),
            Pg(3, ProcessKeys.ColdDraw, 3)
        }, 10000, Rate);

        // 旧口径为 3 层全扣 = 9250；新口径为 (3−1) 层 = 9500
        ProcessDiscountCalculator.GetFinalWeight(steps).Should().Be(9500);
    }

    [Fact]
    public void Compute_取整用四舍五入远离零_不是银行家舍入()
    {
        // 101 × 0.5 = 50.5 → AwayFromZero = 51（银行家舍入为 50）
        var steps = ProcessDiscountCalculator.Compute(new[]
        {
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.ColdDraw, 2)
        }, 101, 0.5m);

        steps[1].TheoreticalWeight.Should().Be(51);
    }

    [Fact]
    public void Compute_无有效道次时返回空列表且最终值为null()
    {
        var steps = ProcessDiscountCalculator.Compute(
            new[] { Pg(1, ProcessKeys.InProcessRepair, 1) }, 10000, Rate);

        steps.Should().BeEmpty();
        ProcessDiscountCalculator.GetFinalWeight(steps).Should().BeNull();
    }

    [Fact]
    public void Compute_按生产模式序号升序计算_与传入顺序无关()
    {
        var steps = ProcessDiscountCalculator.Compute(new[]
        {
            Pg(3, ProcessKeys.ColdDraw, 3),
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.ColdRoll60, 2)
        }, 10000, Rate);

        steps.Select(s => s.SequenceNumber).Should().Equal(1, 2, 3);
        steps.Select(s => s.TheoreticalWeight).Should().Equal(10000, 9750, 9500);
    }

    // ── 检验记录口径（做完后重量，2026-11-06）────────────────────────────

    [Fact]
    public void ComputeCompletedWeights_取本道次做完后的重量_比投入值多扣一道()
    {
        var map = ProcessDiscountCalculator.ComputeCompletedWeights(new[]
        {
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.ColdRoll60, 2),
            Pg(3, ProcessKeys.ColdDraw, 3)
        }, 10000, Rate);

        // 做完后：第 1 道扣 1 次、第 2 道扣 2 次、第 3 道扣 3 次
        map[1].Should().Be(9750);
        map[2].Should().Be(9500);
        map[3].Should().Be(9250);
    }

    [Fact]
    public void ComputeCompletedWeights_在制检占道次但不扣自身损耗()
    {
        var map = ProcessDiscountCalculator.ComputeCompletedWeights(new[]
        {
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.InProcessRepair, 2),
            Pg(3, ProcessKeys.ColdRoll60, 3)
        }, 10000, Rate);

        map[1].Should().Be(9750);
        // 在制检不扣自身损耗 → 与上游做完后相同
        map[2].Should().Be(9750);
        // 下游从在制检的重量继续往下扣一道
        map[3].Should().Be(9500);
    }

    [Fact]
    public void ComputeCompletedWeights_附加成检后冻结为其做完后的重量()
    {
        var map = ProcessDiscountCalculator.ComputeCompletedWeights(new[]
        {
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.AdditionalFinalInspection, 2),
            Pg(3, ProcessKeys.ColdDraw, 3)
        }, 10000, Rate);

        map[1].Should().Be(9750);
        map[2].Should().Be(9500);   // 成检做完后 = 扣 2 次
        map[3].Should().Be(9500);   // 其后道冻结
    }

    [Fact]
    public void ComputeCompletedWeights_工段全空的生产模式不参与()
    {
        var map = ProcessDiscountCalculator.ComputeCompletedWeights(new[]
        {
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.ColdRoll60, 2, withSection: false),
            Pg(3, ProcessKeys.ColdDraw, 3)
        }, 10000, Rate);

        map.Should().HaveCount(2);
        map.ContainsKey(2).Should().BeFalse();
        map[3].Should().Be(9500);
    }

    [Fact]
    public void ComputeCompletedWeights_末道扣减到负数时归零()
    {
        var map = ProcessDiscountCalculator.ComputeCompletedWeights(new[]
        {
            Pg(1, ProcessKeys.RoughTubeProcessing, 1),
            Pg(2, ProcessKeys.ColdRoll60, 2),
            Pg(3, ProcessKeys.ColdDraw, 3)
        }, 1000, 0.5m);

        map[1].Should().Be(500);
        map[2].Should().Be(0);
        map[3].Should().Be(0);
    }

    // ── 工段自动回填支数已迁移至 QuantityAnchorResolver（2026-12-13）──

    [Fact]
    public void ComputeTheoreticalQuantity_在制检断切倍率参与累乘()
    {
        var groups = new[]
        {
            new ProcessGroup { Id = 1, ProcessName = ProcessKeys.RoughTubeProcessing, SequenceNumber = 1, ColdRolling = 1, CuttingTreatment = 1 },
            new ProcessGroup { Id = 2, ProcessName = ProcessKeys.InProcessRepair, SequenceNumber = 2, ColdRolling = 1, CuttingTreatment = 2 },
            new ProcessGroup { Id = 3, ProcessName = ProcessKeys.ColdDraw, SequenceNumber = 3, ColdRolling = 1 }
        };

        // 目标第 3 道；之前含在制检，其断切倍率 2 参与累乘 → 100 × 1 × 2 = 200
        ProcessDiscountCalculator.ComputeTheoreticalQuantity(groups, groups[2], 100)
            .Should().Be(200);
    }

    // ── 配置显示名双口径（2026-12-29）────────────────────────────

    private static void RegisterConfigDisplayNames()
        => ProcessKeys.RegisterDisplayNames(new[]
        {
            new KeyValuePair<string, string>(ProcessKeys.RoughTubeProcessing, "荒抛检"),
            new KeyValuePair<string, string>(ProcessKeys.InProcessRepair, "在制检"),
            new KeyValuePair<string, string>(ProcessKeys.ColdRoll60, "LG60"),
            new KeyValuePair<string, string>(ProcessKeys.ColdRoll50, "LG50"),
            new KeyValuePair<string, string>(ProcessKeys.ColdRoll30, "LG30"),
            new KeyValuePair<string, string>(ProcessKeys.ColdRoll20, "LG15"),
            new KeyValuePair<string, string>(ProcessKeys.ThreeRollColdRoll, "LD30"),
            new KeyValuePair<string, string>(ProcessKeys.ColdDraw, "拉机"),
            new KeyValuePair<string, string>(ProcessKeys.AdditionalFinalInspection, "成检"),
        });

    [Fact]
    public void Compute_配置显示名_在制检不计道次_后续工序道次前移()
    {
        RegisterConfigDisplayNames();
        var steps = ProcessDiscountCalculator.Compute(new[]
        {
            Pg(1, "荒抛检", 1),
            Pg(2, "在制检", 2),
            Pg(3, "LG60", 3)
        }, 10000, Rate);

        steps.Should().HaveCount(2);
        steps.Select(s => s.ProcessGroupId).Should().Equal(1, 3);
        steps[1].TheoreticalWeight.Should().Be(9750);
    }

    [Fact]
    public void Compute_配置显示名_成检计入道次_其后道冻结()
    {
        RegisterConfigDisplayNames();
        var steps = ProcessDiscountCalculator.Compute(new[]
        {
            Pg(1, "荒抛检", 1),
            Pg(2, "成检", 2),
            Pg(3, "拉机", 3)
        }, 10000, Rate);

        steps.Select(s => s.TheoreticalWeight).Should().Equal(10000, 9750, 9750);
        steps[2].IsFrozen.Should().BeTrue();
    }

    [Fact]
    public void ComputeCompletedWeights_配置显示名_在制检不扣自身损耗()
    {
        RegisterConfigDisplayNames();
        var map = ProcessDiscountCalculator.ComputeCompletedWeights(new[]
        {
            Pg(1, "荒抛检", 1),
            Pg(2, "在制检", 2),
            Pg(3, "LG60", 3)
        }, 10000, Rate);

        map[1].Should().Be(9750);
        map[2].Should().Be(9750);
        map[3].Should().Be(9500);
    }
}
