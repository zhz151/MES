using FluentAssertions;
using MES.Blazor.Helpers;

namespace MES.Tests;

/// <summary>
/// 用户管理界面角色展示 helper 测试（纯一级模型，2026-08-26 用户决策取消二级）：
///  角色 = {菜单前缀}{档位}（Viewer/Editor/Full），Admin 隐式全权。
///  新建默认：10 业务域菜单 = 查；系统菜单（报表/数据工具/扫码/基础资料/系统参数/用户）= 无。
/// </summary>
public class UserRoleDisplayHelperTests
{
    [Fact]
    public void GetDefaultTiers_业务域默认查_系统菜单默认无()
    {
        var tiers = UserRoleDisplayHelper.GetDefaultTiers();

        tiers.Should().HaveCount(UserRoleDisplayHelper.MenuTiers.Count);
        // 10 业务域菜单（含仓库、对外加工库）= Viewer（查）
        foreach (var prefix in UserRoleDisplayHelper.DefaultViewerMenus)
            tiers[prefix].Should().Be(UserRoleDisplayHelper.TierViewer, $"{prefix} 默认应为「查」");
        // 系统菜单（Report/DataTool/Scan/BasicData/Configuration/User）= None（无，基础资料默认不授权）
        foreach (var menu in UserRoleDisplayHelper.MenuTiers)
        {
            if (!UserRoleDisplayHelper.DefaultViewerMenus.Contains(menu.Prefix))
                tiers[menu.Prefix].Should().Be(UserRoleDisplayHelper.TierNone, $"{menu.DisplayName} 默认应为「无」");
        }
    }

    [Fact]
    public void GetDefaultTiers_业务域恰为10个()
    {
        UserRoleDisplayHelper.DefaultViewerMenus.Should().HaveCount(10);
        UserRoleDisplayHelper.DefaultViewerMenus.Should().Contain("Warehouse");
        UserRoleDisplayHelper.DefaultViewerMenus.Should().Contain("EntrustedWarehouse");
    }

    [Fact]
    public void MenuTiers_共17个主菜单_含基础资料与生产参数()
    {
        UserRoleDisplayHelper.MenuTiers.Should().HaveCount(17);
        UserRoleDisplayHelper.MenuTiers.Select(m => m.Prefix).Should().Contain(new[]
        {
            "Order", "WorkOrder", "Scheduling", "Batch", "Quality", "Material", "Warehouse",
            "EntrustedWarehouse",
            "Equipment", "Standard", "Report", "DataTool", "Scan", "BasicData",
            "Configuration", "ProductionParam", "User"
        });
        // 基础资料归系统菜单：新建默认「无」（显式授权），顺序与 Roles.Menus 一致
        UserRoleDisplayHelper.MenuTiers.Single(m => m.Prefix == "BasicData").DisplayName.Should().Be("基础资料");
        // 基础资料是系统菜单（非业务域）→ 新建用户默认不授权
        UserRoleDisplayHelper.DefaultViewerMenus.Should().NotContain("BasicData");
        // 2026-12-19 新增对外加工库（独立一级菜单，位于仓库管理之后）
        UserRoleDisplayHelper.MenuTiers.Single(m => m.Prefix == "EntrustedWarehouse").DisplayName.Should().Be("对外加工库");
    }

    [Fact]
    public void MenuTiers_显示名与一级菜单同步_无旧名残留()
    {
        // 防漂移护栏：MenuTiers.DisplayName 是「用户管理 → 角色分配弹窗」与角色列的唯一出口，
        // 一级菜单改名若漏改此处 → 菜单叫新名、用户管理仍显示旧名（曾因漏加档位致弹窗授不了权）。
        UserRoleDisplayHelper.MenuTiers.Single(m => m.Prefix == "Standard").DisplayName.Should().Be("产品标准"); // 2026-09-15 原「生产标准」
        UserRoleDisplayHelper.MenuTiers.Single(m => m.Prefix == "Batch").DisplayName.Should().Be("生产执行");    // 2026-09-15 原「批次管理」
        UserRoleDisplayHelper.MenuTiers.Single(m => m.Prefix == "Configuration").DisplayName.Should().Be("系统参数"); // 2026-09-16 原「参数表」
        UserRoleDisplayHelper.MenuTiers.Single(m => m.Prefix == "Scan").DisplayName.Should().Be("扫码及看板");    // 2026-09-16 原「扫码管理」；2026-12-21「扫码操作」更名
        UserRoleDisplayHelper.MenuTiers.Single(m => m.Prefix == "ProductionParam").DisplayName.Should().Be("生产参数"); // 2026-11-04 新增

        UserRoleDisplayHelper.MenuTiers.Should().NotContain(m => m.DisplayName == "生产标准");
        UserRoleDisplayHelper.MenuTiers.Should().NotContain(m => m.DisplayName == "批次管理");
        UserRoleDisplayHelper.MenuTiers.Should().NotContain(m => m.DisplayName == "参数表"); // 2026-09-16 更名后旧名不得残留
        UserRoleDisplayHelper.MenuTiers.Should().NotContain(m => m.DisplayName == "扫码管理"); // 2026-09-16 更名后旧名不得残留
        UserRoleDisplayHelper.MenuTiers.Should().NotContain(m => m.DisplayName == "扫码操作"); // 2026-12-21 更名后旧名不得残留
    }

    [Fact]
    public void MenuTiers_顺序与Roles一致_基础资料在Scan与Configuration之间()
    {
        var prefixes = UserRoleDisplayHelper.MenuTiers.Select(m => m.Prefix).ToList();
        // 2026-09-16 新增：基础资料插在 扫码操作 与 系统参数 之间（与 AppMenu.Root 顺序一致）
        // 注：2026-12-21 扫码操作更名「扫码及看板」并上移至计划排程之后，MenuTiers 顺序按角色代码分组不变
        prefixes.IndexOf("BasicData").Should().BeGreaterThan(prefixes.IndexOf("Scan"));
        prefixes.IndexOf("BasicData").Should().BeLessThan(prefixes.IndexOf("Configuration"));
        // 2026-11-04：生产参数紧接系统参数之后（与 Roles.Menus / GetAllRoles 顺序一致）
        prefixes.IndexOf("ProductionParam").Should().Be(prefixes.IndexOf("Configuration") + 1);
        // 2026-12-19：对外加工库紧接仓库管理之后
        prefixes.IndexOf("EntrustedWarehouse").Should().Be(prefixes.IndexOf("Warehouse") + 1);
    }

    [Fact]
    public void MenuTiers_系统参数为超管专属_仅超管可分配()
    {
        // 2026-12-22 系统参数整组改为超级管理员专属（AdminOnly）；
        // 2026-12-28 随「单位菜单授权」恢复三档策略，仅超级管理员操作者可分配（includeAdminOnly:true）
        var config = UserRoleDisplayHelper.MenuTiers.Single(m => m.Prefix == "Configuration");
        config.AdminOnly.Should().BeTrue();
        UserRoleDisplayHelper.MenuTiers.Where(m => m.AdminOnly).Should().ContainSingle();

        var tiers = UserRoleDisplayHelper.GetDefaultTiers();
        tiers["Configuration"] = UserRoleDisplayHelper.TierFull;
        var rolesToNonAdmin = UserRoleDisplayHelper.BuildRoles(tiers, isAdmin: false);
        rolesToNonAdmin.Should().NotContain(r => r.StartsWith("Configuration"));

        var rolesByAdmin = UserRoleDisplayHelper.BuildRoles(tiers, isAdmin: false, includeAdminOnly: true);
        rolesByAdmin.Should().Contain("ConfigurationFull");
    }

    [Fact]
    public void ParseRoles_BuildRoles_三档往返()
    {
        var roles = new List<string> { "WarehouseFull", "OrderViewer", "Admin", "UnknownRole" };
        var parsed = UserRoleDisplayHelper.ParseRoles(roles);
        parsed.IsAdmin.Should().BeTrue();
        parsed.TierByMenu["Warehouse"].Should().Be(UserRoleDisplayHelper.TierFull);
        parsed.TierByMenu["Order"].Should().Be(UserRoleDisplayHelper.TierViewer);
        parsed.TierByMenu["Batch"].Should().Be(UserRoleDisplayHelper.TierNone); // 未分配 = 无

        var rebuilt = UserRoleDisplayHelper.BuildRoles(parsed.TierByMenu, parsed.IsAdmin);
        rebuilt.Should().Contain("Admin");
        rebuilt.Should().Contain("WarehouseFull");
        rebuilt.Should().Contain("OrderViewer");
        rebuilt.Should().NotContain("UnknownRole"); // 未知角色不重建
    }

    [Fact]
    public void ParseRoles_同一菜单多档_取最高档()
    {
        var roles = new List<string> { "QualityViewer", "QualityEditor", "QualityFull" };
        var parsed = UserRoleDisplayHelper.ParseRoles(roles);
        parsed.TierByMenu["Quality"].Should().Be(UserRoleDisplayHelper.TierFull);

        var rebuilt = UserRoleDisplayHelper.BuildRoles(parsed.TierByMenu, parsed.IsAdmin);
        rebuilt.Should().Contain("QualityFull");
        rebuilt.Should().NotContain("QualityViewer").And.NotContain("QualityEditor");
    }

    [Fact]
    public void ParseRoles_无角色_全None非Admin()
    {
        var parsed = UserRoleDisplayHelper.ParseRoles(Enumerable.Empty<string>());
        parsed.IsAdmin.Should().BeFalse();
        foreach (var menu in UserRoleDisplayHelper.MenuTiers)
            parsed.TierByMenu[menu.Prefix].Should().Be(UserRoleDisplayHelper.TierNone);
    }

    [Fact]
    public void BuildRoles_一级档位None_无输出()
    {
        var tiers = UserRoleDisplayHelper.MenuTiers.ToDictionary(m => m.Prefix, _ => UserRoleDisplayHelper.TierNone);
        var roles = UserRoleDisplayHelper.BuildRoles(tiers, isAdmin: false);
        roles.Should().BeEmpty();
    }

    [Fact]
    public void BuildRoles_仅Admin_输出Admin()
    {
        var tiers = UserRoleDisplayHelper.MenuTiers.ToDictionary(m => m.Prefix, _ => UserRoleDisplayHelper.TierNone);
        var roles = UserRoleDisplayHelper.BuildRoles(tiers, isAdmin: true);
        roles.Should().ContainSingle().Which.Should().Be("Admin");
    }

    [Fact]
    public void GetRoleDisplayName_一级角色显示中文带档位()
    {
        UserRoleDisplayHelper.GetRoleDisplayName("WarehouseViewer").Should().Be("仓库管理-查");
        UserRoleDisplayHelper.GetRoleDisplayName("WarehouseEditor").Should().Be("仓库管理-查增改");
        UserRoleDisplayHelper.GetRoleDisplayName("WarehouseFull").Should().Be("仓库管理-查增改删");
        UserRoleDisplayHelper.GetRoleDisplayName("OrderViewer").Should().Be("订单管理-查");
        UserRoleDisplayHelper.GetRoleDisplayName("StandardViewer").Should().Be("产品标准-查"); // 2026-09-15 原「生产标准-查」
        UserRoleDisplayHelper.GetRoleDisplayName("Admin").Should().Be("超级管理员");
        UserRoleDisplayHelper.GetRoleDisplayName("UnknownRole").Should().Be("UnknownRole");
    }

    [Fact]
    public void FormatRoles_无角色返回短横线()
    {
        UserRoleDisplayHelper.FormatRoles(null).Should().Be("-");
        UserRoleDisplayHelper.FormatRoles(Enumerable.Empty<string>()).Should().Be("-");
        UserRoleDisplayHelper.FormatRoles(new[] { "", "  " }).Should().Be("-");
    }

    [Fact]
    public void FormatRoles_管理员显示超级管理员()
    {
        UserRoleDisplayHelper.FormatRoles(new[] { "Admin", "OrderViewer" }).Should().Be("超级管理员");
    }

    [Fact]
    public void FormatRoles_多角色按菜单顺序中文顿号拼接()
    {
        var roles = new List<string> { "WarehouseViewer", "OrderFull", "QualityEditor" };
        UserRoleDisplayHelper.FormatRoles(roles)
            .Should().Be("订单管理-查增改删、质量管理-查增改、仓库管理-查");
    }
}
