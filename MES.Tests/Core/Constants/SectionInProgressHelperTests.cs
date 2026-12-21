using FluentAssertions;
using MES.Core.Constants;

namespace MES.Tests;

public class SectionInProgressHelperTests
{
    [Theory]
    [InlineData(SectionKeys.ColdRolling)]
    [InlineData(SectionKeys.ColdDraw)]
    [InlineData(SectionKeys.OtherDeformation)]
    [InlineData(SectionKeys.Degrease)]
    [InlineData(SectionKeys.Pickle)]
    public void SupportsInProgress_变形三工段与去油酸洗_返回True(string sectionKey)
    {
        SectionInProgressHelper.SupportsInProgress(sectionKey).Should().BeTrue();
    }

    [Theory]
    [InlineData(SectionKeys.OuterPolish)]
    [InlineData(SectionKeys.CutToLength)]
    [InlineData(SectionKeys.Packing)]
    [InlineData(SectionKeys.Warehouse)]
    [InlineData(SectionKeys.Inspection)]
    [InlineData(SectionKeys.PMIInspection)]
    [InlineData(SectionKeys.Solution)]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("不存在的工段")]
    public void SupportsInProgress_其它工段或空值_返回False(string? section)
    {
        SectionInProgressHelper.SupportsInProgress(section).Should().BeFalse();
    }

    [Fact]
    public void SupportsInProgress_中文工段名_归一后判定()
    {
        SectionInProgressHelper.SupportsInProgress("冷轧").Should().BeTrue();
        SectionInProgressHelper.SupportsInProgress("去油").Should().BeTrue();
        SectionInProgressHelper.SupportsInProgress("酸洗").Should().BeTrue();
        SectionInProgressHelper.SupportsInProgress("外抛").Should().BeFalse();
        SectionInProgressHelper.SupportsInProgress("包装").Should().BeFalse();
    }

    [Fact]
    public void SupportedSections_全部为合法工段Key()
    {
        SectionInProgressHelper.SupportedSections.Should().HaveCount(5);
        SectionInProgressHelper.SupportedSections.Should().OnlyContain(k => SectionKeys.IsKey(k));
    }
}
