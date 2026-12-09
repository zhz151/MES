using FluentAssertions;
using MES.Blazor.Helpers;
using Xunit;

namespace MES.Tests.Blazor;

/// <summary>
/// DisplayHelper 前端显示辅助方法单测。
/// 覆盖 NCR 反馈人「姓名(编号)」→ 纯姓名简化裁剪。
/// </summary>
public class DisplayHelperTests
{
    [Theory]
    [InlineData("殷海红(YG044)", "殷海红")]
    [InlineData("钱利(YG001)", "钱利")]
    [InlineData("薛立(YG005)", "薛立")]
    [InlineData("王五(AB123)", "王五")]
    [InlineData("赵六(YG02)", "赵六")]
    public void FormatPersonName_实名串裁剪为纯姓名(string full, string expected)
    {
        DisplayHelper.FormatPersonName(full).Should().Be(expected);
    }

    [Theory]
    [InlineData("张三")]
    [InlineData("李四")]
    [InlineData("  ") ]
    [InlineData(null)]
    public void FormatPersonName_无括号实名原样返回(string? full)
    {
        DisplayHelper.FormatPersonName(full).Should().Be(full?.Trim() ?? "");
    }

    [Theory]
    [InlineData("张三(夜班)")]
    [InlineData("李四(白班)")]
    [InlineData("王五(组)")]
    public void FormatPersonName_括号内中文不裁剪(string full)
    {
        DisplayHelper.FormatPersonName(full).Should().Be(full);
    }

    [Theory]
    [InlineData("张燕平(YG045)、赵路陈", "张燕平、赵路陈")]
    [InlineData("张燕平(YG045)、赵路陈(YG002)", "张燕平、赵路陈")]
    [InlineData("钱利(YG001),薛立(YG005)", "钱利,薛立")]
    [InlineData("殷海红(YG044) 张三(夜班)", "殷海红 张三(夜班)")]
    public void FormatPersonName_多段串逐段剥离工号(string full, string expected)
    {
        DisplayHelper.FormatPersonName(full).Should().Be(expected);
    }

    [Fact]
    public void FormatTonWithOutsource_总量与其中委外回收组合()
    {
        DisplayHelper.FormatTonWithOutsource(60000m, 25000m).Should().Be("60.0(25.0)"); // 总量 + 其中委外
        DisplayHelper.FormatTonWithOutsource(60000m, 0m).Should().Be("60.0");           // 委外为 0 只显示总量
        DisplayHelper.FormatTonWithOutsource(3000m, 3000m).Should().Be("3.0(3.0)");     // 全部为委外回收
        DisplayHelper.FormatTonWithOutsource(0m, 0m).Should().Be("");                   // 总量为 0 显示空
        DisplayHelper.FormatTonWithOutsource(0m, 5000m).Should().Be("");                // 总量为 0 即使有委外也空
        DisplayHelper.FormatTonWithOutsource(1000m, 2500m).Should().Be("1.0(2.5)");
    }

    [Fact]
    public void FormatTonWithOutsource_保留1位小数并远离零舍入()
    {
        DisplayHelper.FormatTonWithOutsource(1250m, 1250m).Should().Be("1.3(1.3)");   // 1.25t 远离零，非银行家
        DisplayHelper.FormatTonWithOutsource(60050m, 0m).Should().Be("60.1");         // 60.05t → 60.1（远离零）
    }
}
