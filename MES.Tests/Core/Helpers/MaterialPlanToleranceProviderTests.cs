using FluentAssertions;
using MES.Core.Helpers;
using Xunit;

namespace MES.Tests;

/// <summary>
/// 到料实投一致性容差静态快照测试：默认值、Apply 配置联动、null 保持。
/// </summary>
public class MaterialPlanToleranceProviderTests
{
    [Fact]
    public void 默认值_与MaterialPlanToleranceDefaults一致()
    {
        MaterialPlanToleranceProvider.InputConsistencyTolerance.Should().Be(0.03m);
        MaterialPlanToleranceProvider.InputConsistencyUpper.Should().Be(1.03m);
        MaterialPlanToleranceProvider.InputConsistencyLower.Should().Be(0.97m);
        MaterialPlanToleranceProvider.GapMinWeight.Should().Be(200m);
    }

    [Fact]
    public void Apply_配置值_上下界联动()
    {
        MaterialPlanToleranceProvider.Apply(0.03m);
        try
        {
            MaterialPlanToleranceProvider.Apply(0.05m);
            MaterialPlanToleranceProvider.InputConsistencyTolerance.Should().Be(0.05m);
            MaterialPlanToleranceProvider.InputConsistencyUpper.Should().Be(1.05m);
            MaterialPlanToleranceProvider.InputConsistencyLower.Should().Be(0.95m);
        }
        finally
        {
            MaterialPlanToleranceProvider.Apply(0.03m);
        }
    }

    [Fact]
    public void Apply_null_保持当前值()
    {
        MaterialPlanToleranceProvider.Apply(0.03m);
        try
        {
            MaterialPlanToleranceProvider.Apply(null);
            MaterialPlanToleranceProvider.InputConsistencyTolerance.Should().Be(0.03m);
        }
        finally
        {
            MaterialPlanToleranceProvider.Apply(0.03m);
        }
    }

    [Fact]
    public void Apply_GapMinWeight_独立生效且null保持()
    {
        try
        {
            MaterialPlanToleranceProvider.Apply(0.03m, 500m);
            MaterialPlanToleranceProvider.GapMinWeight.Should().Be(500m);

            // 只传比例容差：GapMinWeight 保持现值（可选参数不改）
            MaterialPlanToleranceProvider.Apply(0.04m);
            MaterialPlanToleranceProvider.GapMinWeight.Should().Be(500m);
            MaterialPlanToleranceProvider.InputConsistencyTolerance.Should().Be(0.04m);
        }
        finally
        {
            MaterialPlanToleranceProvider.Apply(0.03m, 200m);
        }
    }

    [Theory]
    // 忽略条件 = (缺口 ≤ 基准×3%) 且 (缺口 ≤ 200kg)；计入 = 任一超限（decimal 不能作特性参数，故走 double 转换）
    [InlineData(100d, 10000d, false)]   // 缺口 100 ≤ 300 且 ≤ 200 → 忽略
    [InlineData(200d, 10000d, false)]   // 边界：缺口 = 200 → 忽略（≤）
    [InlineData(200.01d, 10000d, true)] // 边界：缺口 > 200 → 计入
    [InlineData(2825d, 104025d, true)]  // 问题单：缺口 2825 ≤ 3%(3120.75) 但 > 200 → 计入（原口径被降噪归零）
    [InlineData(5000d, 10000d, true)]   // 缺口 > 3%(300) → 计入
    public void IsSignificantGap_两忽略条件取且(double gap, double basis, bool expected)
    {
        MaterialPlanToleranceProvider.Apply(0.03m, 200m);
        MaterialPlanToleranceProvider.IsSignificantGap((decimal)gap, (decimal)basis).Should().Be(expected);
    }
}
