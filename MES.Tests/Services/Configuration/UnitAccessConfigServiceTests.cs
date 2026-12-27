using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Configuration;
using MES.Core.Exceptions;
using MES.Data;
using MES.Data.Entities.Auth;
using MES.Services.Configuration;
using MES.Shared.Constants;

namespace MES.Tests;

/// <summary>
/// 单位授权配置服务测试（2026-12-28）：
/// 单行 upsert / 校验 / 快照 / 登录角色裁剪。
/// </summary>
public class UnitAccessConfigServiceTests
{
    private sealed class Harness : IDisposable
    {
        public AppDbContext Context { get; }
        public UnitAccessConfigService Service { get; }

        public Harness()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase($"UnitAccessTest_{Guid.NewGuid():N}")
                .Options;
            Context = new AppDbContext(options);
            Service = new UnitAccessConfigService(Context);
        }

        public void Dispose() => Context.Dispose();
    }

    private static string FirstEntityKey() => MES.Services.DataExchange.DataExchangeRegistry.GetEntities()[0].Key;

    [Fact]
    public async Task GetAsync_无配置行_Configured为false()
    {
        using var h = new Harness();
        var dto = await h.Service.GetAsync();
        dto.Configured.Should().BeFalse();
        dto.UnitAdminUserName.Should().BeNullOrEmpty();
    }

    [Fact]
    public async Task SaveAsync_首次创建_再次保存更新同一行()
    {
        using var h = new Harness();
        var entityKey = FirstEntityKey();

        var ok = await h.Service.SaveAsync(new UnitAccessConfigDto
        {
            UnitAdminUserName = " SN ",
            AllowedRoutes = new List<string> { "/orders", "/numbering-rules", "/orders" },
            AllowedDataEntities = new List<string> { entityKey },
            Remark = " 测试 ",
        });
        ok.Should().BeTrue();

        var dto = await h.Service.GetAsync();
        dto.Configured.Should().BeTrue();
        dto.UnitAdminUserName.Should().Be("SN");
        dto.AllowedRoutes.Should().BeEquivalentTo(new[] { "/orders", "/numbering-rules" });
        dto.AllowedDataEntities.Should().BeEquivalentTo(new[] { entityKey });
        dto.Remark.Should().Be("测试");
        dto.UpdatedTime.Should().NotBeNull();

        await h.Service.SaveAsync(new UnitAccessConfigDto
        {
            UnitAdminUserName = "SM",
            AllowedRoutes = new List<string> { "/batches" },
            AllowedDataEntities = new List<string>(),
        });
        h.Context.UnitAccessConfigs.Count().Should().Be(1);
        var updated = await h.Service.GetAsync();
        updated.UnitAdminUserName.Should().Be("SM");
        updated.AllowedRoutes.Should().BeEquivalentTo(new[] { "/batches" });
    }

    [Fact]
    public async Task SaveAsync_用户名为空_抛业务异常()
    {
        using var h = new Harness();
        var act = () => h.Service.SaveAsync(new UnitAccessConfigDto
        {
            UnitAdminUserName = "  ",
            AllowedRoutes = new List<string> { "/orders" },
        });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("单位管理员用户名不能为空");
    }

    [Fact]
    public async Task SaveAsync_页面白名单为空_抛业务异常()
    {
        using var h = new Harness();
        var act = () => h.Service.SaveAsync(new UnitAccessConfigDto
        {
            UnitAdminUserName = "SN",
            AllowedRoutes = new List<string>(),
        });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("至少需要勾选一个允许访问的页面");
    }

    [Fact]
    public async Task SaveAsync_页面路由无效_抛业务异常()
    {
        using var h = new Harness();
        var act = () => h.Service.SaveAsync(new UnitAccessConfigDto
        {
            UnitAdminUserName = "SN",
            AllowedRoutes = new List<string> { "/orders", "/unit-access" },
        });
        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("存在无效的页面路由：/unit-access");
    }

    [Fact]
    public async Task SaveAsync_数据类型无效_抛业务异常()
    {
        using var h = new Harness();
        var act = () => h.Service.SaveAsync(new UnitAccessConfigDto
        {
            UnitAdminUserName = "SN",
            AllowedRoutes = new List<string> { "/orders" },
            AllowedDataEntities = new List<string> { "NotExistsEntity" },
        });
        await act.Should().ThrowAsync<BusinessException>()
            .WithMessage("存在无效的数据类型：NotExistsEntity");
    }

    [Fact]
    public async Task SaveAsync_单位管理员账号为超级管理员_抛业务异常()
    {
        using var h = new Harness();
        var user = new AppUser
        {
            UserName = "boss",
            FullName = "boss",
            IsActive = true,
            EmailConfirmed = true,
        };
        h.Context.Users.Add(user);
        var role = new Microsoft.AspNetCore.Identity.IdentityRole(Roles.Admin) { NormalizedName = Roles.Admin.ToUpperInvariant() };
        h.Context.Roles.Add(role);
        await h.Context.SaveChangesAsync();
        h.Context.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<string>
        {
            UserId = user.Id,
            RoleId = role.Id,
        });
        await h.Context.SaveChangesAsync();

        var act = () => h.Service.SaveAsync(new UnitAccessConfigDto
        {
            UnitAdminUserName = "boss",
            AllowedRoutes = new List<string> { "/orders" },
        });
        await act.Should().ThrowAsync<BusinessException>().WithMessage("单位管理员账号不可为超级管理员");
    }

    [Fact]
    public async Task GetSnapshotAsync_无行返回null_有行推导菜单前缀()
    {
        using var h = new Harness();
        (await h.Service.GetSnapshotAsync()).Should().BeNull();

        await h.Service.SaveAsync(new UnitAccessConfigDto
        {
            UnitAdminUserName = "SN",
            AllowedRoutes = new List<string> { "/numbering-rules", "/orders" },
            AllowedDataEntities = new List<string>(),
        });
        var snapshot = await h.Service.GetSnapshotAsync();
        snapshot.Should().NotBeNull();
        snapshot!.UnitAdminUserName.Should().Be("SN");
        snapshot.AllowedMenus.Should().BeEquivalentTo(new[] { "Configuration", "Order" });
    }

    [Fact]
    public async Task ResolveRolesAsync_Admin原样_不写白名单()
    {
        using var h = new Harness();
        await h.Service.SaveAsync(new UnitAccessConfigDto
        {
            UnitAdminUserName = "SN",
            AllowedRoutes = new List<string> { "/numbering-rules" },
        });

        var result = await h.Service.ResolveRolesAsync(new[] { Roles.Admin, "OrderViewer" });
        result.Roles.Should().BeEquivalentTo(new[] { Roles.Admin, "OrderViewer" });
        result.UnitRoutes.Should().BeNull();
    }

    [Fact]
    public async Task ResolveRolesAsync_无配置行原样_不写白名单()
    {
        using var h = new Harness();
        var result = await h.Service.ResolveRolesAsync(new[] { "OrderViewer", "BatchFull" });
        result.Roles.Should().BeEquivalentTo(new[] { "OrderViewer", "BatchFull" });
        result.UnitRoutes.Should().BeNull();
    }

    [Fact]
    public async Task ResolveRolesAsync_按白名单裁剪角色_保留非菜单角色()
    {
        using var h = new Harness();
        await h.Service.SaveAsync(new UnitAccessConfigDto
        {
            UnitAdminUserName = "SN",
            AllowedRoutes = new List<string> { "/numbering-rules", "/orders" },
        });

        var result = await h.Service.ResolveRolesAsync(new[]
        {
            "ConfigurationViewer", "OrderEditor", "BatchFull", "UnknownRole",
        });
        result.Roles.Should().BeEquivalentTo(new[] { "ConfigurationViewer", "OrderEditor", "UnknownRole" });
        result.UnitRoutes.Should().Be("/numbering-rules,/orders");
    }

    [Fact]
    public async Task SaveAsync_单位管理员缺白名单菜单角色_自动补最低可见档Viewer()
    {
        using var h = new Harness();
        var user = new AppUser { UserName = "SN", FullName = "SN", IsActive = true, EmailConfirmed = true };
        h.Context.Users.Add(user);
        var orderViewer = new IdentityRole(Roles.Menus.OrderViewer) { NormalizedName = Roles.Menus.OrderViewer.ToUpperInvariant() };
        var configViewer = new IdentityRole(Roles.Menus.ConfigurationViewer) { NormalizedName = Roles.Menus.ConfigurationViewer.ToUpperInvariant() };
        var batchViewer = new IdentityRole(Roles.Menus.BatchViewer) { NormalizedName = Roles.Menus.BatchViewer.ToUpperInvariant() };
        h.Context.Roles.AddRange(orderViewer, configViewer, batchViewer);
        await h.Context.SaveChangesAsync();
        h.Context.UserRoles.Add(new IdentityUserRole<string> { UserId = user.Id, RoleId = orderViewer.Id });
        await h.Context.SaveChangesAsync();

        await h.Service.SaveAsync(new UnitAccessConfigDto
        {
            UnitAdminUserName = "SN",
            AllowedRoutes = new List<string> { "/orders", "/numbering-rules" },
        });

        var roleNames = await (from ur in h.Context.UserRoles
                               join r in h.Context.Roles on ur.RoleId equals r.Id
                               where ur.UserId == user.Id
                               select r.Name).ToListAsync();
        // OrderViewer 原样保留（不重复），Configuration 缺失 → 补 ConfigurationViewer，Batch 不在白名单不补
        roleNames.Should().BeEquivalentTo(new[] { Roles.Menus.OrderViewer, Roles.Menus.ConfigurationViewer });
    }

    [Fact]
    public async Task SaveAsync_单位管理员已有该菜单高档角色_不降级不补Viewer()
    {
        using var h = new Harness();
        var user = new AppUser { UserName = "SN", FullName = "SN", IsActive = true, EmailConfirmed = true };
        h.Context.Users.Add(user);
        var configFull = new IdentityRole(Roles.Menus.ConfigurationFull) { NormalizedName = Roles.Menus.ConfigurationFull.ToUpperInvariant() };
        var configViewer = new IdentityRole(Roles.Menus.ConfigurationViewer) { NormalizedName = Roles.Menus.ConfigurationViewer.ToUpperInvariant() };
        h.Context.Roles.AddRange(configFull, configViewer);
        await h.Context.SaveChangesAsync();
        h.Context.UserRoles.Add(new IdentityUserRole<string> { UserId = user.Id, RoleId = configFull.Id });
        await h.Context.SaveChangesAsync();

        await h.Service.SaveAsync(new UnitAccessConfigDto
        {
            UnitAdminUserName = "SN",
            AllowedRoutes = new List<string> { "/numbering-rules" },
        });

        var roleNames = await (from ur in h.Context.UserRoles
                               join r in h.Context.Roles on ur.RoleId equals r.Id
                               where ur.UserId == user.Id
                               select r.Name).ToListAsync();
        roleNames.Should().BeEquivalentTo(new[] { Roles.Menus.ConfigurationFull });
    }
}
