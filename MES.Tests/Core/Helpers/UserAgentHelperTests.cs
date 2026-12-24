using FluentAssertions;
using MES.Core.Helpers;

namespace MES.Tests;

/// <summary>
/// User-Agent 精简测试：常见浏览器/系统解析为「浏览器 主版本 / 系统」摘要，无法识别回退截断原文。
/// </summary>
public class UserAgentHelperTests
{
    [Fact]
    public void Simplify_Chrome_Windows10()
    {
        const string ua = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";
        UserAgentHelper.Simplify(ua).Should().Be("Chrome 120 / Windows 10");
    }

    [Fact]
    public void Simplify_Edge_Windows10()
    {
        const string ua = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36 Edg/120.0.2210.91";
        UserAgentHelper.Simplify(ua).Should().Be("Edge 120 / Windows 10");
    }

    [Fact]
    public void Simplify_Chrome_Android()
    {
        const string ua = "Mozilla/5.0 (Linux; Android 13; Pixel 7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36";
        UserAgentHelper.Simplify(ua).Should().Be("Chrome 120 / Android 13");
    }

    [Fact]
    public void Simplify_Safari_iPhone()
    {
        const string ua = "Mozilla/5.0 (iPhone; CPU iPhone OS 17_2 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.2 Mobile/15E148 Safari/604.1";
        UserAgentHelper.Simplify(ua).Should().Be("Safari 17 / iOS 17.2");
    }

    [Fact]
    public void Simplify_Firefox_Linux()
    {
        const string ua = "Mozilla/5.0 (X11; Linux x86_64; rv:121.0) Gecko/20100101 Firefox/121.0";
        UserAgentHelper.Simplify(ua).Should().Be("Firefox 121 / Linux");
    }

    [Fact]
    public void Simplify_无法识别_截断原文()
    {
        var ua = new string('A', 200);
        UserAgentHelper.Simplify(ua).Should().Be(new string('A', 80));
    }

    [Fact]
    public void Simplify_空白_返回null()
    {
        UserAgentHelper.Simplify(null).Should().BeNull();
        UserAgentHelper.Simplify("   ").Should().BeNull();
    }
}
