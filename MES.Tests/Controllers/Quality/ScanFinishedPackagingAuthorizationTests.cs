using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using MES.Api.Controllers.Quality;

namespace MES.Tests;

/// <summary>
/// 扫码链「成品包装」端点授权口径锁定（2026-12-12）。
///
/// 背景：成品包装作为第 7 类扫码报工接入现场扫码页（<c>/mobile-report</c>），
/// 由生产现场任意登录员工发起；主数据的查看/编辑仍走 <c>api/finished-packaging</c> 的质量角色档。
/// 故扫码专用端点 <c>api/scan-finished-packaging</c> 一律仅需登录（<c>[Authorize]</c>，不带 Roles），
/// 若误挂 QualityView/Edit 会让只配 Scan 档的现场岗 403 静默失效。
/// </summary>
public class ScanFinishedPackagingAuthorizationTests
{
    private static MethodInfo Method(Type controller, string name)
        => controller.GetMethod(name)
           ?? throw new InvalidOperationException($"{controller.Name}.{name} 不存在（测试需同步改名）");

    /// <summary>方法级 [Authorize] 是否携带 Roles（= 挂了业务角色档）</summary>
    private static bool RequiresRole(MethodInfo method)
        => method.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
                 .Any(a => !string.IsNullOrEmpty(a.Roles));

    [Theory]
    [InlineData(nameof(ScanFinishedPackagingController.GetBatchFill))]
    [InlineData(nameof(ScanFinishedPackagingController.GetBatchOptions))]
    [InlineData(nameof(ScanFinishedPackagingController.CheckHeatNos))]
    [InlineData(nameof(ScanFinishedPackagingController.Create))]
    [InlineData(nameof(ScanFinishedPackagingController.UploadAttachment))]
    public void 成品包装扫码端点_仅需登录_不得带质量角色档(string methodName)
    {
        var method = Method(typeof(ScanFinishedPackagingController), methodName);

        RequiresRole(method).Should().BeFalse(
            $"ScanFinishedPackagingController.{methodName} 供现场扫码页使用，"
            + "挂 QualityView/Edit/Delete 会让只配 Scan 档的现场岗 403");

        // 放宽 ≠ 匿名：仍须显式声明 [Authorize]（类级虽已有，方法级显式更耐读、防类级被误删）
        method.GetCustomAttributes<AuthorizeAttribute>(inherit: true).Should().NotBeEmpty(
            "放宽为「仅需登录」仍必须保留 [Authorize]，不得变成匿名可调");
    }

    [Fact]
    public void 成品包装主数据端点_仍保持质量角色档_不得被顺手放宽()
    {
        var method = Method(typeof(FinishedPackagingController), nameof(FinishedPackagingController.GetAll));

        RequiresRole(method).Should().BeTrue(
            "本次只新增扫码专用端点；成品包装主数据的列表/编辑仍归质量管理页，需保持 QualityView/Edit");
    }
}
