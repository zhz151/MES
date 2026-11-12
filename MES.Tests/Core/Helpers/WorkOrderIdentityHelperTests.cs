using FluentAssertions;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// 工单标识派生 Helper 测试：合项次压缩/解析往返。
/// </summary>
public class WorkOrderIdentityHelperTests
{
    // ==================== FormatCombinedItemNos ====================

    [Fact]
    public void Format_单个项次_原样输出()
    {
        WorkOrderIdentityHelper.FormatCombinedItemNos(new[] { 2 }).Should().Be("2");
    }

    [Fact]
    public void Format_连续段_用波浪号压缩()
    {
        WorkOrderIdentityHelper.FormatCombinedItemNos(new[] { 1, 2, 3 }).Should().Be("1~3");
    }

    [Fact]
    public void Format_不连续_用逗号分隔()
    {
        WorkOrderIdentityHelper.FormatCombinedItemNos(new[] { 1, 3, 5 }).Should().Be("1,3,5");
    }

    [Fact]
    public void Format_混合_前段压缩后段单值()
    {
        WorkOrderIdentityHelper.FormatCombinedItemNos(new[] { 11, 14, 15 }).Should().Be("11,14~15");
    }

    [Fact]
    public void Format_乱序重复_升序去重后压缩()
    {
        WorkOrderIdentityHelper.FormatCombinedItemNos(new[] { 3, 1, 2, 2, 1 }).Should().Be("1~3");
    }

    [Fact]
    public void Format_两个连续段()
    {
        WorkOrderIdentityHelper.FormatCombinedItemNos(new[] { 1, 2, 3, 7, 8, 9 }).Should().Be("1~3,7~9");
    }

    [Fact]
    public void Format_空集合_返回空串()
    {
        WorkOrderIdentityHelper.FormatCombinedItemNos(Array.Empty<int>()).Should().Be(string.Empty);
    }

    [Fact]
    public void Format_忽略非正数()
    {
        WorkOrderIdentityHelper.FormatCombinedItemNos(new[] { 0, -1, 4, 5 }).Should().Be("4~5");
    }

    // ==================== ParseCombinedItemNos ====================

    [Fact]
    public void Parse_单值()
    {
        WorkOrderIdentityHelper.ParseCombinedItemNos("7").Should().Equal(7);
    }

    [Fact]
    public void Parse_区间_展开为逐个项次()
    {
        WorkOrderIdentityHelper.ParseCombinedItemNos("1~3").Should().Equal(1, 2, 3);
    }

    [Fact]
    public void Parse_混合形态()
    {
        WorkOrderIdentityHelper.ParseCombinedItemNos("11,14~15").Should().Equal(11, 14, 15);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_空值_返回空列表(string? input)
    {
        WorkOrderIdentityHelper.ParseCombinedItemNos(input).Should().BeEmpty();
    }

    [Fact]
    public void Parse_合法段与非法段混排_只取合法段()
    {
        WorkOrderIdentityHelper.ParseCombinedItemNos("abc,3,~,5~4").Should().Equal(3);
    }

    // ==================== 往返一致性 ====================

    [Theory]
    [InlineData(new[] { 1 })]
    [InlineData(new[] { 1, 2, 3 })]
    [InlineData(new[] { 1, 3, 5, 9, 10 })]
    [InlineData(new[] { 11, 14, 15, 16, 20 })]
    public void 往返_解析压缩结果等于原始序列(int[] sequences)
    {
        var compressed = WorkOrderIdentityHelper.FormatCombinedItemNos(sequences);
        WorkOrderIdentityHelper.ParseCombinedItemNos(compressed)
            .Should().Equal(sequences.OrderBy(x => x));
    }

}
