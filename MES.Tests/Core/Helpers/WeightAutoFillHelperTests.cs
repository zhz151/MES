using FluentAssertions;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// 断切/定尺「整数倍切分」重量单测（2026-12-14）：
/// N = max(1, round(切后支数 ÷ 切前支数))，切后单支重 = 切前单支重 ÷ N，重量 = 切后支数 × 切后单支重。
/// </summary>
public class WeightAutoFillHelperTests
{
    [Fact]
    public void SplitBranchWeight_例_50支1000kg切成90支_N为2且重量900()
    {
        // 切前 50 支 / 1000kg → 单支重 20；90÷50=1.8 取整 2 → 单支重 10 → 90×10=900
        var (weight, unitWeight, segments) =
            WeightAutoFillHelper.SplitBranchWeight(90, 50, 1000m);

        segments.Should().Be(2);
        unitWeight.Should().Be(10m);
        weight.Should().Be(900m);
    }

    [Fact]
    public void SplitBranchWeight_整数倍300支_N为6且重量1000()
    {
        // 50 支 / 1000kg（单支重 20），倍率 6 → 300 支，N=6 → 单支重 20/6 → 300×20/6=1000
        var (weight, unitWeight, segments) =
            WeightAutoFillHelper.SplitBranchWeight(300, 50, 1000m);

        segments.Should().Be(6);
        unitWeight.Should().Be(20m / 6m);
        weight.Should().Be(1000m);
    }

    [Fact]
    public void SplitBranchWeight_支数不变_N为1重量不变()
    {
        var (weight, unitWeight, segments) =
            WeightAutoFillHelper.SplitBranchWeight(50, 50, 1000m);

        segments.Should().Be(1);
        unitWeight.Should().Be(20m);
        weight.Should().Be(1000m);
    }

    [Fact]
    public void SplitBranchWeight_支数减少_N仍为1重量按单支重下降()
    {
        // 40÷50=0.8 取整 1 → 单支重不变 20 → 40×20=800
        var (weight, unitWeight, segments) =
            WeightAutoFillHelper.SplitBranchWeight(40, 50, 1000m);

        segments.Should().Be(1);
        unitWeight.Should().Be(20m);
        weight.Should().Be(800m);
    }

    [Fact]
    public void SplitBranchWeight_半数用四舍五入远离零()
    {
        // 75÷50=1.5 → AwayFromZero → 2（银行家舍入会得 2 也相同，用 2.5 场景更明确）
        // 125÷50=2.5 → AwayFromZero → 3
        var (_, _, segments) = WeightAutoFillHelper.SplitBranchWeight(125, 50, 1000m);

        segments.Should().Be(3);
    }

    [Fact]
    public void SplitBranchWeight_重量收敛到一位小数()
    {
        // 切前 3 支 / 30kg（单支重 10）；切后 10 支：10÷3=3.33→3 → 单支重 10/3 → 10×10/3=33.3
        var (weight, unitWeight, segments) =
            WeightAutoFillHelper.SplitBranchWeight(10, 3, 30m);

        segments.Should().Be(3);
        unitWeight.Should().Be(10m / 3m);
        weight.Should().Be(33.3m);
    }

    [Theory]
    [InlineData(0, 50, 1000)]     // 切后支数无效
    [InlineData(null, 50, 1000)]
    [InlineData(90, 0, 1000)]     // 切前支数无效
    [InlineData(90, null, 1000)]
    public void SplitBranchWeight_切前信息不足返回null(int? postQuantity, int? preQuantity, decimal preWeight)
    {
        var (weight, unitWeight, segments) =
            WeightAutoFillHelper.SplitBranchWeight(postQuantity, preQuantity, preWeight);

        weight.Should().BeNull();
        unitWeight.Should().BeNull();
        segments.Should().BeNull();
    }

    [Fact]
    public void SplitBranchWeight_切前重量为空返回null()
    {
        var (weight, unitWeight, segments) =
            WeightAutoFillHelper.SplitBranchWeight(90, 50, null);

        weight.Should().BeNull();
        unitWeight.Should().BeNull();
        segments.Should().BeNull();
    }
}
