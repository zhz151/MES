using FluentAssertions;
using MES.Core.Constants;
using MES.Services.Printing;

namespace MES.Tests;

/// <summary>
/// 打印布局静态快照测试（「系统-打印配置」→ 统一页脚/列表打印约定）：
/// 默认值与 PrintLayoutDefaults 一致、Update 全量生效、方向归一、字号 Clamp 7~12、Reset 复原。
/// </summary>
[Collection("PrintTitleConfig")]
public class PrintLayoutResolverTests : IDisposable
{
    public void Dispose() => PrintLayoutResolver.Reset();

    [Fact]
    public void 默认快照_与PrintLayoutDefaults一致()
    {
        PrintLayoutResolver.Reset();

        PrintLayoutResolver.FooterShowOperator.Should().Be(PrintLayoutDefaults.FooterShowOperator);
        PrintLayoutResolver.FooterShowPrintTime.Should().Be(PrintLayoutDefaults.FooterShowPrintTime);
        PrintLayoutResolver.FooterShowPageNumber.Should().Be(PrintLayoutDefaults.FooterShowPageNumber);
        PrintLayoutResolver.IsPortrait.Should().BeFalse();
        PrintLayoutResolver.ListMinFontSize.Should().Be(PrintLayoutDefaults.ListMinFontSize);
        PrintLayoutResolver.ListShowSequenceColumn.Should().Be(PrintLayoutDefaults.ListShowSequenceColumn);
        PrintLayoutResolver.ListTitleFontSize.Should().Be(PrintLayoutDefaults.ListTitleFontSize);
        PrintLayoutResolver.ListHeaderFontSize.Should().Be(PrintLayoutDefaults.ListHeaderFontSize);
        PrintLayoutResolver.ListDataFontSize.Should().Be(PrintLayoutDefaults.ListDataFontSize);
        PrintLayoutResolver.ListHeaderAlign.Should().Be(PrintLayoutDefaults.ListHeaderAlign);
        PrintLayoutResolver.ListDataAlign.Should().Be(PrintLayoutDefaults.ListDataAlign);
        PrintLayoutResolver.ListFontFamily.Should().Be(PrintLayoutDefaults.ListFontFamily);
        PrintLayoutResolver.ListPageMargin.Should().Be(PrintLayoutDefaults.ListPageMargin);
        PrintLayoutResolver.ListNullDisplayText.Should().Be(PrintLayoutDefaults.ListNullDisplayText);
    }

    [Fact]
    public void Update_更新全部开关与布局()
    {
        PrintLayoutResolver.Update(false, false, false, "Portrait", 10, false);

        PrintLayoutResolver.FooterShowOperator.Should().BeFalse();
        PrintLayoutResolver.FooterShowPrintTime.Should().BeFalse();
        PrintLayoutResolver.FooterShowPageNumber.Should().BeFalse();
        PrintLayoutResolver.IsPortrait.Should().BeTrue();
        PrintLayoutResolver.ListMinFontSize.Should().Be(10);
        PrintLayoutResolver.ListShowSequenceColumn.Should().BeFalse();
    }

    [Fact]
    public void Update_方向归一_非法值回落横向_大小写不敏感()
    {
        PrintLayoutResolver.Update(true, true, true, "bogus", 8, true);
        PrintLayoutResolver.IsPortrait.Should().BeFalse();

        PrintLayoutResolver.Update(true, true, true, null, 8, true);
        PrintLayoutResolver.IsPortrait.Should().BeFalse();

        PrintLayoutResolver.Update(true, true, true, "portrait", 8, true);
        PrintLayoutResolver.IsPortrait.Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 7)]
    [InlineData(6, 7)]
    [InlineData(7, 7)]
    [InlineData(12, 12)]
    [InlineData(13, 12)]
    [InlineData(99, 12)]
    public void Update_最小字号Clamp到7至12(int input, int expected)
    {
        PrintLayoutResolver.Update(true, true, true, "Landscape", input, true);

        PrintLayoutResolver.ListMinFontSize.Should().Be(expected);
    }

    [Fact]
    public void Reset_恢复默认快照()
    {
        PrintLayoutResolver.Update(false, false, false, "Portrait", 12, false,
            listTitleFontSize: 22, listHeaderFontSize: 13, listDataFontSize: 12,
            listHeaderAlign: PrintHeaderAligns.Right, listDataAlign: PrintDataAligns.Center,
            listFontFamily: PrintLayoutFonts.SimHei, listPageMargin: 28,
            listNullDisplayText: "无");

        PrintLayoutResolver.Reset();

        PrintLayoutResolver.FooterShowOperator.Should().BeTrue();
        PrintLayoutResolver.FooterShowPrintTime.Should().BeTrue();
        PrintLayoutResolver.FooterShowPageNumber.Should().BeTrue();
        PrintLayoutResolver.IsPortrait.Should().BeFalse();
        PrintLayoutResolver.ListMinFontSize.Should().Be(PrintLayoutDefaults.ListMinFontSize);
        PrintLayoutResolver.ListShowSequenceColumn.Should().BeTrue();
        PrintLayoutResolver.ListTitleFontSize.Should().Be(PrintLayoutDefaults.ListTitleFontSize);
        PrintLayoutResolver.ListHeaderFontSize.Should().Be(PrintLayoutDefaults.ListHeaderFontSize);
        PrintLayoutResolver.ListDataFontSize.Should().Be(PrintLayoutDefaults.ListDataFontSize);
        PrintLayoutResolver.ListHeaderAlign.Should().Be(PrintLayoutDefaults.ListHeaderAlign);
        PrintLayoutResolver.ListDataAlign.Should().Be(PrintLayoutDefaults.ListDataAlign);
        PrintLayoutResolver.ListFontFamily.Should().Be(PrintLayoutDefaults.ListFontFamily);
        PrintLayoutResolver.ListPageMargin.Should().Be(PrintLayoutDefaults.ListPageMargin);
        PrintLayoutResolver.ListNullDisplayText.Should().Be(PrintLayoutDefaults.ListNullDisplayText);
    }

    [Fact]
    public void Update_更新字体字号对齐页边距与占位符()
    {
        PrintLayoutResolver.Update(true, true, true, "Landscape", 8, true,
            listTitleFontSize: 20, listHeaderFontSize: 12, listDataFontSize: 11,
            listHeaderAlign: PrintHeaderAligns.Right, listDataAlign: PrintDataAligns.Left,
            listFontFamily: PrintLayoutFonts.MicrosoftYaHei, listPageMargin: 15,
            listNullDisplayText: "—");

        PrintLayoutResolver.ListTitleFontSize.Should().Be(20);
        PrintLayoutResolver.ListHeaderFontSize.Should().Be(12);
        PrintLayoutResolver.ListDataFontSize.Should().Be(11);
        PrintLayoutResolver.ListHeaderAlign.Should().Be(PrintHeaderAligns.Right);
        PrintLayoutResolver.ListDataAlign.Should().Be(PrintDataAligns.Left);
        PrintLayoutResolver.ListFontFamily.Should().Be(PrintLayoutFonts.MicrosoftYaHei);
        PrintLayoutResolver.ListPageMargin.Should().Be(15);
        PrintLayoutResolver.ListNullDisplayText.Should().Be("—");
    }

    [Theory]
    [InlineData(0, 12)]
    [InlineData(11, 12)]
    [InlineData(12, 12)]
    [InlineData(24, 24)]
    [InlineData(25, 24)]
    public void Update_标题字号Clamp到12至24(int input, int expected)
    {
        PrintLayoutResolver.Update(true, true, true, "Landscape", 8, true, listTitleFontSize: input);

        PrintLayoutResolver.ListTitleFontSize.Should().Be(expected);
    }

    [Theory]
    [InlineData(0, 7)]
    [InlineData(6, 7)]
    [InlineData(14, 14)]
    [InlineData(15, 14)]
    public void Update_表头与数据字号Clamp到7至14(int input, int expected)
    {
        PrintLayoutResolver.Update(true, true, true, "Landscape", 8, true,
            listHeaderFontSize: input, listDataFontSize: input);

        PrintLayoutResolver.ListHeaderFontSize.Should().Be(expected);
        PrintLayoutResolver.ListDataFontSize.Should().Be(expected);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(9, 10)]
    [InlineData(30, 30)]
    [InlineData(31, 30)]
    public void Update_页边距Clamp到10至30(int input, int expected)
    {
        PrintLayoutResolver.Update(true, true, true, "Landscape", 8, true, listPageMargin: input);

        PrintLayoutResolver.ListPageMargin.Should().Be(expected);
    }

    [Fact]
    public void Update_对齐与字体非法值回落默认_大小写不敏感归一()
    {
        PrintLayoutResolver.Update(true, true, true, "Landscape", 8, true,
            listHeaderAlign: "bogus", listDataAlign: "bogus", listFontFamily: "ComicSans");

        PrintLayoutResolver.ListHeaderAlign.Should().Be(PrintHeaderAligns.Center);
        PrintLayoutResolver.ListDataAlign.Should().Be(PrintDataAligns.Auto);
        PrintLayoutResolver.ListFontFamily.Should().Be(PrintLayoutFonts.FangSong);

        PrintLayoutResolver.Update(true, true, true, "Landscape", 8, true,
            listHeaderAlign: "left", listDataAlign: "RIGHT", listFontFamily: "simsun");

        PrintLayoutResolver.ListHeaderAlign.Should().Be(PrintHeaderAligns.Left);
        PrintLayoutResolver.ListDataAlign.Should().Be(PrintDataAligns.Right);
        PrintLayoutResolver.ListFontFamily.Should().Be(PrintLayoutFonts.SimSun);
    }

    [Fact]
    public void Update_空值占位符null回落默认为空串()
    {
        PrintLayoutResolver.Update(true, true, true, "Landscape", 8, true, listNullDisplayText: null);

        PrintLayoutResolver.ListNullDisplayText.Should().Be(PrintLayoutDefaults.ListNullDisplayText);
    }
}
