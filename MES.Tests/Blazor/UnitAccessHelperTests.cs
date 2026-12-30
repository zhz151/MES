using System.Security.Claims;
using FluentAssertions;
using MES.Blazor.Helpers;
using MES.Blazor.Shared;
using MES.Shared.Constants;

namespace MES.Tests;

/// <summary>
/// 单位菜单授权前端助手（UnitAccessHelper）测试（2026-12-28）：
/// JWT claim unit_routes 解析 / 路由软拦 / 菜单与快捷入口过滤。
/// </summary>
public class UnitAccessHelperTests
{
    private static ClaimsPrincipal UserWith(params string[] roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, "tester") };
        foreach (var role in roles)
            claims.Add(new Claim(ClaimTypes.Role, role));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
    }

    private static ClaimsPrincipal UserWithRoutes(string? routes, params string[] roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, "tester") };
        foreach (var role in roles)
            claims.Add(new Claim(ClaimTypes.Role, role));
        if (routes is not null)
            claims.Add(new Claim(UnitAccessHelper.UnitRoutesClaimType, routes));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
    }

    [Fact]
    public void GetAllowedRoutes_未登录_Admin_无claim_均不限制()
    {
        UnitAccessHelper.GetAllowedRoutes(null).Should().BeNull();
        UnitAccessHelper.GetAllowedRoutes(new ClaimsPrincipal(new ClaimsIdentity())).Should().BeNull();
        UnitAccessHelper.GetAllowedRoutes(UserWith(Roles.Admin)).Should().BeNull();
        UnitAccessHelper.GetAllowedRoutes(UserWith("OrderViewer")).Should().BeNull();
        // Admin 即使带 claim 也不受限
        UnitAccessHelper.GetAllowedRoutes(UserWithRoutes("/orders", Roles.Admin)).Should().BeNull();
    }

    [Fact]
    public void GetAllowedRoutes_有claim_过滤有效叶子()
    {
        var user = UserWithRoutes("/orders, /numbering-rules,/unit-access, /unknown", "OrderViewer");
        var routes = UnitAccessHelper.GetAllowedRoutes(user);
        routes.Should().NotBeNull();
        routes!.Should().BeEquivalentTo(new[] { "/orders", "/numbering-rules" });
    }

    [Fact]
    public void GetAllowedRoutes_claim全无效_返回空集合failclosed()
    {
        var user = UserWithRoutes("/unit-access,/,/login", "OrderViewer");
        var routes = UnitAccessHelper.GetAllowedRoutes(user);
        routes.Should().NotBeNull();
        routes!.Should().BeEmpty();
    }

    [Fact]
    public void IsRouteAllowed_按白名单软拦()
    {
        var user = UserWithRoutes("/numbering-rules", "ConfigurationViewer", "OrderViewer");
        UnitAccessHelper.IsRouteAllowed(user, "/numbering-rules").Should().BeTrue();
        UnitAccessHelper.IsRouteAllowed(user, "/orders").Should().BeFalse();
        UnitAccessHelper.IsRouteAllowed(user, "/").Should().BeTrue();
        UnitAccessHelper.IsRouteAllowed(user, "/unit-access").Should().BeFalse();
        // 无 claim = 不限制
        UnitAccessHelper.IsRouteAllowed(UserWith("OrderViewer"), "/orders").Should().BeTrue();
    }

    [Fact]
    public void FilterMenu_去除白名单外叶子与空分组()
    {
        var user = UserWithRoutes("/numbering-rules", "ConfigurationViewer");
        var filtered = UnitAccessHelper.FilterMenu(AppMenu.Root, user);

        filtered.Select(n => n.Label).Should().NotContain("订单管理").And.NotContain("生产执行");
        filtered.Select(n => n.Label).Should().Contain("首页");

        var config = filtered.Single(n => n.Label == "系统参数");
        config.Children.Select(n => n.Href).Should().Equal("/numbering-rules");
        // 单叶顶层（报表中心）不在白名单 → 整个移除
        filtered.Select(n => n.Label).Should().NotContain("报表中心");
        filtered.Select(n => n.Label).Should().NotContain("数据工具");
        filtered.Select(n => n.Label).Should().NotContain("用户管理");
    }

    [Fact]
    public void FilterMenu_无限制原样返回()
    {
        var admin = UserWith(Roles.Admin);
        UnitAccessHelper.FilterMenu(AppMenu.Root, admin).Should().BeSameAs(AppMenu.Root);
    }

    [Fact]
    public void FilterMenu_重建分组节点保留Accent配色()
    {
        var user = UserWithRoutes("/numbering-rules", "ConfigurationViewer");
        var filtered = UnitAccessHelper.FilterMenu(AppMenu.Root, user);

        // 分组节点被重建后 Accent 不能丢（MainLayout 凭它渲染 --menu-accent 文字色/色条）
        var config = filtered.Single(n => n.Label == "系统参数");
        config.Accent.Should().Be(AppMenu.Find("系统参数")!.Accent);
        config.Accent.Should().NotBeNullOrEmpty();
        // 顶层单项叶子原样保留
        filtered.Single(n => n.Label == "首页").Accent.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void FilterShortcuts_按白名单过滤()
    {
        var user = UserWithRoutes("/reports/overview", "ReportViewer");
        var filtered = UnitAccessHelper.FilterShortcuts(AppShortcuts.Items, user);
        filtered.Select(s => s.Href).Should().Equal("/reports/overview");

        UnitAccessHelper.FilterShortcuts(AppShortcuts.Items, UserWith(Roles.Admin))
            .Should().BeSameAs(AppShortcuts.Items);
    }

    [Fact]
    public void GetAllowedMenus_按白名单反推前缀()
    {
        var user = UserWithRoutes("/numbering-rules,/orders", "ConfigurationViewer", "OrderViewer");
        UnitAccessHelper.GetAllowedMenus(user).Should().BeEquivalentTo(new[] { "Configuration", "Order" });

        UnitAccessHelper.GetAllowedMenus(UserWith(Roles.Admin)).Should().BeNull();
        UnitAccessHelper.GetAllowedMenus(UserWith("OrderViewer")).Should().BeNull();
    }
}
