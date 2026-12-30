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
        var batches = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/batches" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/process-card-print", batches).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/cut-length-data", batches).Should().BeFalse();
    }

    [Fact]
    public void IsRouteAllowedByWhitelist_仓库各库与嵌套路由统一归属仓库首页叶子()
    {
        // 2026-12-31：仓库管理仅两个叶子（/warehouse、/warehouse/monthly-stock）；
        // 各仓库 /warehouse/{Code} 及嵌套的 inbound/outbound/history 均按最长前缀归属 /warehouse
        UnitAccessCatalog.IsUnitConfigurableLeaf("/warehouse").Should().BeTrue();
        UnitAccessCatalog.IsUnitConfigurableLeaf("/warehouse/monthly-stock").Should().BeTrue();
        UnitAccessCatalog.IsUnitConfigurableLeaf("/warehouse/fg").Should().BeFalse();
        UnitAccessCatalog.IsUnitConfigurableLeaf("/warehouse/monthly-stock").Should().BeTrue();
        UnitAccessCatalog.FindLeafOwner("/warehouse/fg").Should().Be("/warehouse");
        UnitAccessCatalog.FindLeafOwner("/warehouse/fg/inbound").Should().Be("/warehouse");
        UnitAccessCatalog.FindLeafOwner("/warehouse/monthly-stock").Should().Be("/warehouse/monthly-stock");

        var none = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/orders" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse", none).Should().BeFalse();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/raw/inbound", none).Should().BeFalse();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/fg", none).Should().BeFalse();

        var hubOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/warehouse" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse", hubOnly).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/raw/inbound", hubOnly).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/fg", hubOnly).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/fg/inbound", hubOnly).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/fg/outbound-history", hubOnly).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/monthly-stock", hubOnly).Should().BeFalse();

        var reportOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/warehouse/monthly-stock" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/monthly-stock", reportOnly).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse", reportOnly).Should().BeFalse();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/fg", reportOnly).Should().BeFalse();

        // 旧仓库叶子（已不再是可配置叶子）出现在白名单里不再产生放行效果
        var stale = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/warehouse/fg" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/warehouse/fg", stale).Should().BeFalse();
    }

    [Fact]
    public void 对外加工列表路由_已迁出订单前缀()
    {
        // 2026-12-31：/orders/entrusted-processing → /entrusted-processing（避免与 /orders 叶子双高亮）
        UnitAccessCatalog.IsUnitConfigurableLeaf("/entrusted-processing").Should().BeTrue();
        UnitAccessCatalog.IsUnitConfigurableLeaf("/orders/entrusted-processing").Should().BeFalse();
        UnitAccessCatalog.FindLeafOwner("/entrusted-processing").Should().Be("/entrusted-processing");
        UnitAccessCatalog.FindLeafOwner("/entrusted-processing/create").Should().Be("/entrusted-processing");
        UnitAccessCatalog.FindLeafOwner("/entrusted-processing/edit/JG001").Should().Be("/entrusted-processing");
        UnitAccessCatalog.FindLeafOwner("/orders/entrusted-processing").Should().Be("/orders");
    }

    [Fact]
    public void IsRouteAllowedByWhitelist_质量管理两hub叶子归属嵌套子页()
    {
        // 2026-12-31：原三级子组「巡检与自检」「理化检测」改为卡片首页叶子，
        // 子页路由嵌套于 hub 前缀下，按最长前缀归属对应 hub 叶子
        UnitAccessCatalog.IsUnitConfigurableLeaf("/quality/physical-chemical-test").Should().BeTrue();
        UnitAccessCatalog.IsUnitConfigurableLeaf("/quality/patrol-and-self-inspection").Should().BeTrue();
        UnitAccessCatalog.IsUnitConfigurableLeaf("/quality/chemical-analysis").Should().BeFalse();
        UnitAccessCatalog.IsUnitConfigurableLeaf("/quality/inspection-patrol").Should().BeFalse();

        UnitAccessCatalog.FindLeafOwner("/quality/physical-chemical-test/chemical-analysis").Should().Be("/quality/physical-chemical-test");
        UnitAccessCatalog.FindLeafOwner("/quality/physical-chemical-test/flaring-test/create").Should().Be("/quality/physical-chemical-test");
        UnitAccessCatalog.FindLeafOwner("/quality/patrol-and-self-inspection/inspection-patrol/3/edit").Should().Be("/quality/patrol-and-self-inspection");
        UnitAccessCatalog.FindLeafOwner("/quality/patrol-and-self-inspection/nonconforming-feedback").Should().Be("/quality/patrol-and-self-inspection");

        var physOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/quality/physical-chemical-test" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/quality/physical-chemical-test", physOnly).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/quality/physical-chemical-test/tensile-test", physOnly).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/quality/physical-chemical-test/tensile-test/create", physOnly).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/quality/patrol-and-self-inspection", physOnly).Should().BeFalse();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/quality/patrol-and-self-inspection/inspection-patrol", physOnly).Should().BeFalse();

        // 旧质量子页叶子出现在白名单里不再产生放行效果（嵌套子页只认 hub 叶子）
        var stale = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/quality/chemical-analysis", "/quality/inspection-patrol" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/quality/physical-chemical-test/chemical-analysis", stale).Should().BeFalse();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/quality/patrol-and-self-inspection/inspection-patrol", stale).Should().BeFalse();
    }

    [Fact]
    public void 圆棒穿孔子项查询_额外路由锚定圆棒穿孔叶子()
    {
        // 2026-12-31：圆棒穿孔拍平为二级叶子，子项查询（/subcontract-return-items）改为页头图标入口；
        // 其路由不在 /subcontract-orders 前缀下 → 按额外路由（ExtraRoutes）锚定圆棒穿孔叶子
        UnitAccessCatalog.IsUnitConfigurableLeaf("/subcontract-orders").Should().BeTrue();
        UnitAccessCatalog.IsUnitConfigurableLeaf("/subcontract-return-items").Should().BeFalse();
        UnitAccessCatalog.FindLeafOwner("/subcontract-return-items").Should().BeNull();
        var extra = UnitAccessCatalog.FindExtraRoute("/subcontract-return-items");
        extra.Should().NotBeNull();
        extra!.AnchorLeafRoutes.Should().Contain("/subcontract-orders");

        var materialOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/subcontract-orders" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/subcontract-orders", materialOnly).Should().BeTrue();
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/subcontract-return-items", materialOnly).Should().BeTrue();

        var purchaseOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/purchase-orders" };
        UnitAccessCatalog.IsRouteAllowedByWhitelist("/subcontract-return-items", purchaseOnly).Should().BeFalse();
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
