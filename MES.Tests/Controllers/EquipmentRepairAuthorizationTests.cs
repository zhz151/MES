using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using MES.Api.Controllers.Equipment;
using MES.Shared.Constants;

namespace MES.Tests.Controllers;

/// <summary>
/// 「设备维修」域授权口径锁定（2026-12-22 对齐「扫码报工」）。
///
/// 扫码报工（/mobile-report）口径 = 扫码页仅需登录 + 扫码链写端点 `[Authorize]`；
/// 域内业务页与域内读/维护端点仍按本菜单三档控制（生产记录 = BatchView / BatchEdit）。
/// 设备维修按同一口径拆分为：
/// - 扫码链端点（保持仅需登录）：新建、按设备查待修单、开始/完成维修、报修照片查看/上传/删除；
/// - 设备管理域内端点（Equipment 三档）：列表/详情/筛选/打印/维修提醒汇总 = EquipmentView，
///   批量新建/编辑 = EquipmentEdit，删除 = EquipmentDelete。
/// 页面侧：/repair-execute 仅需登录；/repair-orders = EquipmentView；/repair-orders/create = EquipmentEdit。
///
/// ⚠️ 同时守住「别顺手放宽」：设备台账 `GET api/equipment/all` 仍属「设备管理」页职责，
/// 保持 EquipmentView；扫码报修/新建页的设备下拉走 `GET api/equipment/options`
/// （仅登录 + 精简 DTO），两处别混。
/// </summary>
public class EquipmentRepairAuthorizationTests
{
    private static MethodInfo Method(Type controller, string name)
        => controller.GetMethod(name)
           ?? throw new InvalidOperationException($"{controller.Name}.{name} 不存在（测试需同步改名）");

    /// <summary>方法级 [Authorize] 的 Roles 串（null = 仅登录）</summary>
    private static string? RolesOf(MethodInfo method)
        => method.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
                 .Select(a => a.Roles)
                 .FirstOrDefault(r => !string.IsNullOrEmpty(r));

    /// <summary>方法级 [Authorize] 是否携带 Roles（= 挂了业务角色档）</summary>
    private static bool RequiresRole(MethodInfo method) => RolesOf(method) != null;

    [Theory]
    [InlineData(nameof(RepairOrderController.Create))]
    [InlineData(nameof(RepairOrderController.GetPendingByEquipment))]
    [InlineData(nameof(RepairOrderController.StartRepair))]
    [InlineData(nameof(RepairOrderController.CompleteRepair))]
    [InlineData(nameof(RepairOrderController.GetAttachments))]
    [InlineData(nameof(RepairOrderController.UploadAttachment))]
    [InlineData(nameof(RepairOrderController.GetAttachmentFile))]
    [InlineData(nameof(RepairOrderController.DeleteAttachment))]
    public void 扫码链端点_仅需登录_不得带设备角色档(string methodName)
    {
        var method = Method(typeof(RepairOrderController), methodName);

        RequiresRole(method).Should().BeFalse(
            $"RepairOrderController.{methodName} 供「扫码报修/维修」页（/repair-execute）使用，"
            + "挂 EquipmentView/Edit/Delete 会让只配扫码入口的登录用户 403");

        // 放宽 ≠ 匿名：仍须显式声明方法级 [Authorize]（类级虽已有，方法级显式更耐读、防类级被误删）
        method.GetCustomAttributes<AuthorizeAttribute>(inherit: true).Should().NotBeEmpty(
            "放宽为「仅需登录」仍必须保留 [Authorize]，不得变成匿名可调");
    }

    [Theory]
    [InlineData(nameof(RepairOrderController.GetPaged), Roles.Policies.EquipmentView)]
    [InlineData(nameof(RepairOrderController.GetById), Roles.Policies.EquipmentView)]
    [InlineData(nameof(RepairOrderController.GetFilterContexts), Roles.Policies.EquipmentView)]
    [InlineData(nameof(RepairOrderController.PrintBatchFile), Roles.Policies.EquipmentView)]
    [InlineData(nameof(RepairOrderController.GetOpenRepairSummary), Roles.Policies.EquipmentView)]
    [InlineData(nameof(RepairOrderController.CreateBatch), Roles.Policies.EquipmentEdit)]
    [InlineData(nameof(RepairOrderController.Update), Roles.Policies.EquipmentEdit)]
    [InlineData(nameof(RepairOrderController.Delete), Roles.Policies.EquipmentDelete)]
    public void 域内端点_按Equipment三档控制(string methodName, string expectedRoles)
    {
        var method = Method(typeof(RepairOrderController), methodName);

        RolesOf(method).Should().Be(expectedRoles,
            "设备管理域内维修记录端点应与「生产执行→生产记录」同口径按菜单三档控制");
    }

    [Fact]
    public void 设备台账all_仍保持EquipmentView档_不得被顺手放宽()
    {
        RequiresRole(Method(typeof(EquipmentController), nameof(EquipmentController.GetAll)))
            .Should().BeTrue(
                "本次只放开「设备维修」域；设备台账全字段列表仍属「设备管理」页职责，"
                + "需选设备的页面请改用 GET api/equipment/options（仅登录）");
    }

    [Fact]
    public void 设备下拉选项_仅需登录_供维修建单页使用()
    {
        var method = Method(typeof(EquipmentController), nameof(EquipmentController.GetOptions));

        RequiresRole(method).Should().BeFalse(
            "维修工单建单页属「设备维修」域（仅需登录），其设备下拉不能依赖 EquipmentView");

        method.GetCustomAttributes<AuthorizeAttribute>(inherit: true).Should().NotBeEmpty(
            "放宽为「仅需登录」仍必须保留 [Authorize]");
    }
}
