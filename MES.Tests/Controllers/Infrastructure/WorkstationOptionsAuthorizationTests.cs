using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using MES.Api.Controllers.Configuration;

namespace MES.Tests;

/// <summary>
/// 扫码页步骤1「选择工位」端点的授权口径锁定（2026-12-12 拍板）。
///
/// 背景：现场人员未必有「基础资料」权限，而工位码缺失/损坏时必须在扫码页选择工位，
/// 因此 <c>GET api/workstation/options</c> 仅需登录、不得挂 BasicDataView（挂上即对现场用户 403 静默失效）。
/// 同时守住「别顺手放宽」：工位管理列表 <c>GET api/workstation/list</c> 仍属基础资料职责，保持角色档。
/// </summary>
public class WorkstationOptionsAuthorizationTests
{
    private static MethodInfo Method(string name)
        => typeof(WorkstationController).GetMethod(name)
           ?? throw new InvalidOperationException($"WorkstationController.{name} 不存在（测试需同步改名）");

    [Fact]
    public void 工位选项端点_仅需登录_不得带业务角色档()
    {
        var attrs = Method(nameof(WorkstationController.GetOptions))
            .GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .ToList();

        // 放宽 ≠ 匿名：方法级仍须显式声明 [Authorize]
        attrs.Should().NotBeEmpty("仅需登录仍必须保留 [Authorize]，不得变成匿名可读");
        attrs.Should().OnlyContain(a => string.IsNullOrEmpty(a.Roles),
            "扫码页对所有登录用户开放，挂 BasicDataView 会让现场人员一打开工位列表就 403");
    }

    [Fact]
    public void 工位管理列表端点_仍保持BasicDataView档_不得被顺手放宽()
    {
        Method(nameof(WorkstationController.GetPaged))
            .GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .Any(a => !string.IsNullOrEmpty(a.Roles))
            .Should().BeTrue("本次只放开扫码用的选项端点；工位管理列表仍属「基础资料」职责");
    }
}
