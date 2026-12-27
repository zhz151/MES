using FluentAssertions;
using MES.Blazor.Shared;
using MES.Shared.Constants;

namespace MES.Tests;

/// <summary>
/// 单位菜单授权目录（UnitAccessCatalog）测试（2026-12-28）：
/// 白名单判定 / 额外路由锚定 / 菜单前缀反推 / 与 AppMenu 叶子一致性。
/// </summary>
public class UnitAccessCatalogTests
{
    [Fact]
    public void Menus_17主菜单_前缀唯一()
    {
        UnitAccessCatalog.Menus.Should().HaveCount(17);
        UnitAccessCatalog.Menus.Select(m => m.Prefix).Should().OnlyHaveUniqueItems();
        UnitAccessCatalog.GetAllLeafRoutes().Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void NormalizePath_规范化()
    {
        UnitAccessCatalog.NormalizePath(null).Should().Be("/");
        UnitAccessCatalog.NormalizePath("").Should().Be("/");
        UnitAccessCatalog.NormalizePath("Orders/").Should().Be("/orders");
        UnitAccessCatalog.NormalizePath("/Orders?x=1#y").Should().Be("/orders");
        UnitAccessCatalog.NormalizePath("/").Should().Be("/");
    }

    [Fact]
    public void 可配置叶子_不含首页与单位授权页()
    {
        UnitAccessCatalog.IsUnitConfigurableLeaf("/").Should().BeFalse();
        UnitAccessCatalog.IsUnitConfigurableLeaf("/login").Should().BeFalse();
        UnitAccessCatalog.IsUnitConfigurableLeaf("/unit-access").Should().BeFalse();
        UnitAccessCatalog.IsUnitConfigurableLeaf("/numbering-rules").Should().BeTrue();
        UnitAccessCatalog.IsUnitConfigurableLeaf("/mobile-report").Should().BeTrue();
        UnitAccessCatalog.GetAllLeafRoutes().Should().NotContain("/unit-access");
        UnitAccessCatalog.GetAllLeafRoutes().Should().NotContain("/");
    }

    [Fact]
    public void AppMenu叶子_除首页与单位授权页外_全部可配置()
    {
        // 防漂移护栏：AppMenu 新增叶子若漏登记 UnitAccessCatalog，该页在单位授权配置页不可勾选、白名单判定按「未登记放行」
        var leaves = AppMenu.AllLeaves().Select(n => UnitAccessCatalog.NormalizePath(n.Href)).ToList();
        foreach (var leaf in leaves)
        {
            if (leaf is UnitAccessCatalog.HomeRoute or UnitAccessCatalog.AdminOnlyRoute) continue;
            UnitAccessCatalog.IsUnitConfigurableLeaf(leaf).Should().BeTrue($"AppMenu 叶子 {leaf} 应在 UnitAccessCatalog 登记");
        }
    }

    [Fact]
    public void IsRouteAllowedByWhitelist_null不限_恒放行()
    {
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/orders", null).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/unit-access", null).Should().BeTrue();
    }

    [Fact]
    public void IsRouteAllowedByWhitelist_首页登录页恒放行_单位授权页恒拒绝()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/numbering-rules" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/", allowed).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/login", allowed).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/unit-access", allowed).Should().BeFalse();
    }

    [Fact]
    public void IsRouteAllowedByWhitelist_叶子按白名单()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/numbering-rules" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/numbering-rules", allowed).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/orders", allowed).Should().BeFalse();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/quality/ncr", allowed).Should().BeFalse();
    }

    [Fact]
    public void IsRouteAllowedByWhitelist_额外路由按锚点叶子()
    {
        // 仓库操作页（非菜单叶子）锚定 9 个仓库叶子：勾任一即放行，全不勾则拒绝
        var none = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/orders" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/inbound", none).Should().BeFalse();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse", none).Should().BeFalse();

        var oneWh = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/warehouse/fg" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/inbound", oneWh).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/outbound", oneWh).Should().BeTrue();

        var batches = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/batches" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/process-card-print", batches).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/cut-length-data", batches).Should().BeFalse();
    }

    [Fact]
    public void IsRouteAllowedByWhitelist_未登记路径放行()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/orders" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/not-exists-page", allowed).Should().BeTrue();
    }

    [Fact]
    public void GetAllowedMenus_由叶子反推前缀()
    {
        var menus = UnitAccessCatalog.GetAllowedMenus(new[] { "/numbering-rules", "/orders", "/batches", "ORDERS" });
        menus.Should().BeEquivalentTo(new[] { "Configuration", "Order", "Batch" });
        UnitAccessCatalog.GetAllowedMenus(Array.Empty<string>()).Should().BeEmpty();
        UnitAccessCatalog.GetAllowedMenus(null).Should().BeEmpty();
    }

    [Fact]
    public void GetMenuPrefixByRole_仅菜单三档角色()
    {
        UnitAccessCatalog.GetMenuPrefixByRole("ConfigurationViewer").Should().Be("Configuration");
        UnitAccessCatalog.GetMenuPrefixByRole("configurationfull").Should().Be("Configuration");
        UnitAccessCatalog.GetMenuPrefixByRole("Admin").Should().BeNull();
        UnitAccessCatalog.GetMenuPrefixByRole("UnknownRole").Should().BeNull();
        UnitAccessCatalog.GetMenuPrefixByRole(null).Should().BeNull();
    }

    [Fact]
    public void 菜单前缀与Roles角色枚举一致()
    {
        var roleSet = Roles.GetAllRoles().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var menu in UnitAccessCatalog.Menus)
        {
            roleSet.Should().Contain(menu.Prefix + "Viewer");
            roleSet.Should().Contain(menu.Prefix + "Editor");
            roleSet.Should().Contain(menu.Prefix + "Full");
        }
    }
}
