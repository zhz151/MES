using FluentAssertions;
using MES.Blazor.Helpers;
using MES.Core.Constants;

namespace MES.Tests;

/// <summary>
/// 扫码页 / PC 生产记录页共用的「定尺明细」文本解析（2026-12-11）：
/// 切后支数须与服务端同口径（必须大于 0），避免前端放行 0 后被服务端拒绝。
/// </summary>
public class CutLinesTextParserTests
{
    [Fact]
    public void TryParse_正常明细_含预成切与多种分隔符()
    {
        var ok = CutLinesTextParser.TryParse("14415×12、14328×14(预)，12000*3", SectionKeys.CutToLength,
            out var lines, out var error);

        ok.Should().BeTrue();
        error.Should().BeEmpty();
        lines.Should().HaveCount(3);
        lines[0].FinishedCutLength.Should().Be(14415m);
        lines[0].PostCutQuantity.Should().Be(12);
        lines[1].IsPreCut.Should().BeTrue();
        lines[2].FinishedCutLength.Should().Be(12000m);
        lines.Select(l => l.SortOrder).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void TryParse_切后支数为0_拒绝并与服务端文案一致()
    {
        var ok = CutLinesTextParser.TryParse("14415×0", SectionKeys.CutToLength,
            out var lines, out var error);

        ok.Should().BeFalse();
        lines.Should().BeEmpty();
        error.Should().Contain("切后支数必须大于 0");
    }

    [Fact]
    public void TryParse_非定尺工段_拒绝()
    {
        var ok = CutLinesTextParser.TryParse("14415×12", SectionKeys.ColdRolling,
            out _, out var error);

        ok.Should().BeFalse();
        error.Should().Contain("只有「定尺」工段");
    }

    [Fact]
    public void TryParse_同一长度重复_拒绝()
    {
        var ok = CutLinesTextParser.TryParse("14415×12、14415×6", SectionKeys.CutToLength,
            out _, out var error);

        ok.Should().BeFalse();
        error.Should().Contain("重复");
    }
}
