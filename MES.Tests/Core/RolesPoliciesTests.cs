using System.Reflection;
using FluentAssertions;
using MES.Shared.Constants;

namespace MES.Tests;

/// <summary>
/// 角色权限模型（纯一级：17 菜单 × 3 档 + Admin，共 52 角色）策略一致性测试：
///  1) 每个策略常量尾部均含 Admin（隐式全权）
///  2) 每菜单三档包含关系：View ⊇ {Viewer,Editor,Full}；Edit ⊇ {Editor,Full,Admin}；Delete ⊇ {Full,Admin}
///  3) GetAllRoles = Admin + 17 菜单 × 3 档 = 52，且唯一
/// </summary>
public class RolesPoliciesTests
{
    private static IEnumerable<string> AllPolicyValues()
    {
        foreach (var field in typeof(Roles.Policies).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.FieldType == typeof(string) && field.GetValue(null) is string s && !string.IsNullOrEmpty(s))
                yield return s;
        }
    }

    private static string GetPolicy(string name)
    {
        var field = typeof(Roles.Policies).GetField(name, BindingFlags.Public | BindingFlags.Static);
        field.Should().NotBeNull($"策略 {name} 应存在");
        return (string)field!.GetValue(null)!;
    }

    [Fact]
    public void EveryPolicy_ContainsAdmin()
    {
        var all = AllPolicyValues().ToList();
        all.Should().NotBeEmpty();
        foreach (var p in all)
        {
            p.Split(',').Should().Contain("Admin", $"策略 [{p}] 应包含 Admin（隐式全权）");
        }
    }

    [Theory]
    [InlineData("Order")]
    [InlineData("WorkOrder")]
    [InlineData("Scheduling")]
    [InlineData("Batch")]
    [InlineData("Quality")]
    [InlineData("Material")]
    [InlineData("Warehouse")]
    [InlineData("EntrustedWarehouse")]
    [InlineData("Equipment")]
    [InlineData("Standard")]
    [InlineData("Report")]
    [InlineData("DataTool")]
    // Scan 菜单无 ScanView/ScanEdit/ScanDelete 策略（扫码链端点一律 [Authorize] 仅登录，零引用策略已删）
    [InlineData("BasicData")]
    [InlineData("Configuration")]
    [InlineData("User")]
    public void MenuTierPolicies_AreConsistent(string prefix)
    {
        var viewer = $"{prefix}Viewer";
        var editor = $"{prefix}Editor";
        var full = $"{prefix}Full";

        // View：查档至少含 Viewer + Editor + Full（报表数据域另含 Report 角色，故用 Contain 断言）
        var view = GetPolicy($"{prefix}View").Split(',');
        view.Should().Contain(viewer).And.Contain(editor).And.Contain(full);

        // Edit：查增改至少含 Editor + Full + Admin（不含 Viewer）
        var edit = GetPolicy($"{prefix}Edit").Split(',');
        edit.Should().Contain(editor).And.Contain(full).And.Contain("Admin");
        edit.Should().NotContain(viewer);

        // Delete：查增改删至少含 Full + Admin
        var del = GetPolicy($"{prefix}Delete").Split(',');
        del.Should().Contain(full).And.Contain("Admin");

        // 三档包含关系：高级档含低级档能力由策略包含关系体现
        view.Should().Contain(full);
        edit.Should().Contain(full);
        del.Should().Contain(full);
    }

    /// <summary>系统参数三档（Configuration*）2026-12-28 随「单位菜单授权」恢复含角色：由 Admin 授予后随单位白名单放开使用</summary>
    [Fact]
    public void ConfigurationPolicies_恢复含角色()
    {
        GetPolicy("ConfigurationView").Should().Be("ConfigurationViewer,ConfigurationEditor,ConfigurationFull,Admin");
        GetPolicy("ConfigurationEdit").Should().Be("ConfigurationEditor,ConfigurationFull,Admin");
        GetPolicy("ConfigurationDelete").Should().Be("ConfigurationFull,Admin");
    }

    /// <summary>超管专属/受限角色判定：Configuration* 与 DataTool 写档受限，DataToolViewer 与普通菜单档不受限</summary>
    [Fact]
    public void RestrictedRoles_判定()
    {
        Roles.IsAdminOnlyRole("ConfigurationViewer").Should().BeTrue();
        Roles.IsAdminOnlyRole("ConfigurationFull").Should().BeTrue();
        Roles.IsAdminOnlyRole("ConfigurationEditor").Should().BeTrue();
        Roles.IsAdminOnlyRole("DataToolEditor").Should().BeFalse();

        Roles.IsRestrictedRole("ConfigurationViewer").Should().BeTrue();
        Roles.IsRestrictedRole("DataToolEditor").Should().BeTrue();
        Roles.IsRestrictedRole("DataToolFull").Should().BeTrue();
        Roles.IsRestrictedRole("DataToolViewer").Should().BeFalse();
        Roles.IsRestrictedRole("UserFull").Should().BeFalse();
        Roles.IsRestrictedRole("Admin").Should().BeFalse();
        Roles.IsRestrictedRole(null).Should().BeFalse();
    }

    /// <summary>跨域并集策略：应同时覆盖调用方所属菜单档位与报表域</summary>
    [Fact]
    public void CrossDomainUnionPolicies_包含预期菜单档位()
    {
        GetPolicy("WorkOrderLookupView").Split(',').Should()
            .Contain("WorkOrderViewer").And.Contain("MaterialViewer").And.Contain("BatchViewer").And.Contain("ReportViewer").And.Contain("Admin");
        GetPolicy("PackagingOptionsView").Split(',').Should()
            .Contain("WarehouseViewer").And.Contain("EntrustedWarehouseViewer").And.Contain("ReportViewer").And.Contain("Admin");
        GetPolicy("OrderRequirementReadView").Split(',').Should()
            .Contain("OrderViewer").And.Contain("BatchViewer").And.Contain("ReportViewer").And.Contain("Admin");
        GetPolicy("EntrustedOrderLineView").Split(',').Should()
            .Contain("EntrustedWarehouseViewer").And.Contain("BatchViewer").And.Contain("ReportViewer").And.Contain("Admin");
        GetPolicy("NotificationView").Split(',').Should()
            .Contain("WorkOrderViewer").And.Contain("BatchViewer").And.Contain("WarehouseViewer").And.Contain("ReportViewer").And.Contain("Admin");
        GetPolicy("BatchPlanSummaryView").Split(',').Should()
            .Contain("BatchViewer").And.Contain("SchedulingViewer").And.Contain("ReportViewer").And.Contain("Admin");
        GetPolicy("InventoryLookupView").Split(',').Should()
            .Contain("WarehouseViewer").And.Contain("MaterialViewer").And.Contain("ReportViewer").And.Contain("Admin");
    }

    [Fact]
    public void GetAllRoles_ReturnsAllMenuTierRolesAndAdmin()
    {
        var all = Roles.GetAllRoles();
        // Admin + 17 菜单 × 3 档 = 1 + 51 = 52
        all.Should().HaveCount(52);
        all.Should().Contain(Roles.Admin);
        foreach (var prefix in new[]
                 {
                     "Order", "WorkOrder", "Scheduling", "Batch", "Quality", "Material", "Warehouse",
                     "EntrustedWarehouse",
                     "Equipment", "Standard", "Report", "DataTool", "Scan", "BasicData",
                     "Configuration", "ProductionParam", "User"
                 })
        {
            all.Should().Contain($"{prefix}Viewer").And.Contain($"{prefix}Editor").And.Contain($"{prefix}Full");
        }
        all.Should().OnlyHaveUniqueItems();
    }
}
