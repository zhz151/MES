using FluentAssertions;
using MES.Blazor.Helpers;
using MES.Core.Constants;
using Xunit;

namespace MES.Tests.Blazor;

/// <summary>
/// ProcessDisplayHelper 显示辅助单测。
/// 重点覆盖「关注生产模式」专用入口 <see cref="ProcessDisplayHelper.GetProcessNameTextOrDash"/>：
/// 未知/已删除的历史英文 Key 必须显示「-」，而非原样泄漏英文。
/// </summary>
public class ProcessDisplayHelperTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void GetProcessNameTextOrDash_空值返回横杠(string? value)
    {
        ProcessDisplayHelper.GetProcessNameTextOrDash(value).Should().Be("-");
    }

    [Theory]
    [InlineData("ProductionFinish")]
    [InlineData("SomeDeletedMode")]
    public void GetProcessNameTextOrDash_未知英文Key返回横杠(string value)
    {
        ProcessDisplayHelper.GetProcessNameTextOrDash(value).Should().Be("-");
    }

    [Fact]
    public void GetProcessNameTextOrDash_配置表映射命中返回中文()
    {
        var original = ProcessDisplayHelper.OverrideMap;
        try
        {
            ProcessDisplayHelper.OverrideMap = new Dictionary<string, string>
            {
                [ProcessKeys.ColdRoll110] = "LG110"
            };
            ProcessDisplayHelper.GetProcessNameTextOrDash(ProcessKeys.ColdRoll110).Should().Be("LG110");
        }
        finally
        {
            ProcessDisplayHelper.OverrideMap = original;
        }
    }

    [Fact]
    public void GetProcessNameTextOrDash_内置规范Key返回中文非横杠()
    {
        var original = ProcessDisplayHelper.OverrideMap;
        try
        {
            ProcessDisplayHelper.OverrideMap = null;
            var text = ProcessDisplayHelper.GetProcessNameTextOrDash(ProcessKeys.ColdRoll60);
            text.Should().NotBe("-");
            text.Should().NotBe(ProcessKeys.ColdRoll60);
        }
        finally
        {
            ProcessDisplayHelper.OverrideMap = original;
        }
    }

    [Fact]
    public void GetProcessNameTextOrDash_已是中文文本原样返回()
    {
        ProcessDisplayHelper.GetProcessNameTextOrDash("弯管").Should().Be("弯管");
    }
}
