using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using MES.Services.Printing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MES.Tests;

/// <summary>
/// 统一页脚帮助类测试（「系统-打印配置」→ 统一页脚）：
/// 打印人解析（登录账号回落 system）、左侧文案开关组合、Compose 全关不占位 / 各开关可渲染。
/// </summary>
[Collection("PrintTitleConfig")]
public class PrintFooterHelperTests : IDisposable
{
    static PrintFooterHelperTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public void Dispose()
    {
        PrintLayoutResolver.Reset();
        PrintFooterHelper.HttpContextAccessor = null;
    }

    private static IHttpContextAccessor AccessorWith(params Claim[] claims)
    {
        var identity = new ClaimsIdentity(claims, "test", "name", "role");
        return new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
    }

    [Fact]
    public void ResolveOperator_无上下文_返回system()
    {
        PrintFooterHelper.HttpContextAccessor = null;

        PrintFooterHelper.ResolveOperator().Should().Be("system");
    }

    [Fact]
    public void ResolveOperator_未认证_返回system()
    {
        PrintFooterHelper.HttpContextAccessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };

        PrintFooterHelper.ResolveOperator().Should().Be("system");
    }

    [Fact]
    public void ResolveOperator_已认证_取IdentityName()
    {
        PrintFooterHelper.HttpContextAccessor = AccessorWith(new Claim("name", "zhangsan"));

        PrintFooterHelper.ResolveOperator().Should().Be("zhangsan");
    }

    [Fact]
    public void ResolveOperator_无姓名claim_回落邮箱()
    {
        var identity = new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.Email, "a@b.com") }, "test", "missing-name-type", "role");
        PrintFooterHelper.HttpContextAccessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };

        PrintFooterHelper.ResolveOperator().Should().Be("a@b.com");
    }

    [Fact]
    public void BuildLeftText_开关全开_打印人与打印时间全角空格连接()
    {
        PrintLayoutResolver.Reset();
        var time = new DateTime(2026, 12, 20, 9, 5, 0);

        PrintFooterHelper.BuildLeftText(time, "admin")
            .Should().Be("打印人：admin　打印时间：2026-12-20 09:05");
    }

    [Fact]
    public void BuildLeftText_仅打印人()
    {
        PrintLayoutResolver.Update(true, false, true, "Landscape", 8, true);
        var time = new DateTime(2026, 12, 20, 9, 5, 0);

        PrintFooterHelper.BuildLeftText(time, "admin").Should().Be("打印人：admin");
    }

    [Fact]
    public void BuildLeftText_仅打印时间()
    {
        PrintLayoutResolver.Update(false, true, true, "Landscape", 8, true);
        var time = new DateTime(2026, 12, 20, 9, 5, 0);

        PrintFooterHelper.BuildLeftText(time, "admin").Should().Be("打印时间：2026-12-20 09:05");
    }

    [Fact]
    public void BuildLeftText_两项都关_返回空串()
    {
        PrintLayoutResolver.Update(false, false, true, "Landscape", 8, true);
        var time = new DateTime(2026, 12, 20, 9, 5, 0);

        PrintFooterHelper.BuildLeftText(time, "admin").Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, true)]
    [InlineData(false, false, false)]
    public void Compose_各开关组合_均可渲染PDF(bool showOperator, bool showPrintTime, bool showPageNumber)
    {
        PrintLayoutResolver.Update(showOperator, showPrintTime, showPageNumber, "Landscape", 8, true);
        PrintFooterHelper.HttpContextAccessor = AccessorWith(new Claim("name", "tester"));

        var bytes = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Content().Text("内容");
                page.Footer().Element(f => PrintFooterHelper.Compose(f));
            });
        }).GeneratePdf();

        bytes.Should().NotBeNullOrEmpty();
        System.Text.Encoding.ASCII.GetString(bytes.Take(4).ToArray()).Should().Be("%PDF");
    }
}
