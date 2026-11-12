using FluentAssertions;
using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// 定尺切割长度匹配标识纯函数测试：
/// 1) Match：命中工单号集合→完全匹配；长度空/≤0/未命中→null；
/// 2) GetText：完全匹配/空白 两态中文。
/// </summary>
public class CutLengthMatchHelperTests
{
    private static readonly HashSet<decimal> WorkOrderLengths = new() { 4000m, 8000m };

    // ========== Match 纯判定 ==========

    [Fact]
    public void Match_长度命中工单号集合_完全匹配()
    {
        CutLengthMatchHelper.Match(WorkOrderLengths, 4000m)
            .Should().Be(CutLengthMatchType.FullMatch);
    }

    [Fact]
    public void Match_长度为空_返回null()
    {
        CutLengthMatchHelper.Match(WorkOrderLengths, null)
            .Should().BeNull();
    }

    [Fact]
    public void Match_长度为零_返回null()
    {
        CutLengthMatchHelper.Match(WorkOrderLengths, 0m)
            .Should().BeNull();
    }

    [Fact]
    public void Match_长度为负_返回null()
    {
        CutLengthMatchHelper.Match(WorkOrderLengths, -100m)
            .Should().BeNull();
    }

    [Fact]
    public void Match_未命中_返回null()
    {
        CutLengthMatchHelper.Match(WorkOrderLengths, 12000m)
            .Should().BeNull();
    }

    [Fact]
    public void Match_集合为null_返回null()
    {
        CutLengthMatchHelper.Match(null, 4000m)
            .Should().BeNull();
    }

    // ========== GetText 中文映射 ==========

    [Fact]
    public void GetText_完全匹配()
    {
        CutLengthMatchHelper.GetText(CutLengthMatchType.FullMatch).Should().Be("完全匹配");
    }

    [Fact]
    public void GetText_空值_返回空串()
    {
        CutLengthMatchHelper.GetText(null).Should().BeEmpty();
    }
}
