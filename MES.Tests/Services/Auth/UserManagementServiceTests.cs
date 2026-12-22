using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using MES.Auth.Services;
using MES.Core.DTOs.Auth;
using MES.Data;
using MES.Data.Entities.Auth;
using MES.Shared.Constants;

namespace MES.Tests;

/// <summary>
/// 用户管理服务权限隔离测试（2026-12-22）：
///  1) 超级管理员账号/受限角色（系统参数整组 + 数据工具写档）仅超级管理员可授予/修改/重置/删除
///  2) 末位启用管理员保护：Admin 与 UserFull 均不可被降级/停用/删除
///  3) 员工档案同步路径对超管/受限账号与末位管理员跳过
/// </summary>
public class UserManagementServiceTests
{
    private sealed class Harness : IDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly IServiceScope _scope;

        private readonly Mock<IHttpContextAccessor> _accessor = new();
        private HttpContext _httpContext = new DefaultHttpContext();

        public AppDbContext Context { get; }
        public UserManager<AppUser> UserManager { get; }
        public RoleManager<IdentityRole> RoleManager { get; }
        public UserManagementService Service { get; }

        public Harness(bool isCurrentAdmin)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<AppDbContext>(o => o
                .UseInMemoryDatabase($"UserMgmtTest_{Guid.NewGuid():N}")
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            services.AddIdentityCore<AppUser>()
                .AddRoles<IdentityRole>()
                .AddEntityFrameworkStores<AppDbContext>()
                .AddDefaultTokenProviders();
            services.AddDataProtection();

            _provider = services.BuildServiceProvider();
            _scope = _provider.CreateScope();
            Context = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
            UserManager = _scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            RoleManager = _scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            _accessor.SetupGet(a => a.HttpContext).Returns(() => _httpContext);
            Service = new UserManagementService(UserManager, Context, _accessor.Object);
            SetCurrentUser(isCurrentAdmin);
        }

        public void SetCurrentUser(bool isAdmin)
        {
            var claims = new List<Claim> { new(ClaimTypes.Name, "tester") };
            if (isAdmin) claims.Add(new Claim(ClaimTypes.Role, Roles.Admin));
            _httpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"))
            };
        }

        public async Task EnsureRolesAsync(params string[] names)
        {
            foreach (var name in names)
            {
                if (await RoleManager.RoleExistsAsync(name)) continue;
                var result = await RoleManager.CreateAsync(new IdentityRole(name));
                result.Succeeded.Should().BeTrue(string.Join("；", result.Errors.Select(e => e.Description)));
            }
        }

        public async Task<AppUser> SeedUserAsync(string userName, bool isActive = true, params string[] roles)
        {
            var user = new AppUser
            {
                UserName = userName,
                FullName = userName,
                IsActive = isActive,
                EmailConfirmed = true
            };
            var create = await UserManager.CreateAsync(user, "Test123!");
            create.Succeeded.Should().BeTrue(string.Join("；", create.Errors.Select(e => e.Description)));
            if (roles.Length > 0)
            {
                var assign = await UserManager.AddToRolesAsync(user, roles);
                assign.Succeeded.Should().BeTrue(string.Join("；", assign.Errors.Select(e => e.Description)));
            }
            return user;
        }

        public void Dispose()
        {
            _scope.Dispose();
            _provider.Dispose();
        }
    }

    private static async Task<Harness> CreateHarnessAsync(bool isCurrentAdmin)
    {
        var h = new Harness(isCurrentAdmin);
        await h.EnsureRolesAsync(
            Roles.Admin, Roles.Menus.UserFull, Roles.Menus.UserEditor, Roles.Menus.UserViewer,
            Roles.Menus.OrderViewer, Roles.Menus.OrderFull,
            Roles.Menus.DataToolViewer, Roles.Menus.DataToolEditor, Roles.Menus.DataToolFull,
            Roles.Menus.ConfigurationViewer, Roles.Menus.ConfigurationEditor, Roles.Menus.ConfigurationFull);
        return h;
    }

    // ========== CreateAsync ==========

    [Fact]
    public async Task CreateAsync_非超管创建Admin账号_拒绝()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var result = await h.Service.CreateAsync(new CreateUserRequest
        {
            UserName = "newadmin",
            Password = "Test123!",
            Roles = new List<string> { Roles.Admin }
        });

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("仅超级管理员");
        h.Context.Users.Any(u => u.UserName == "newadmin").Should().BeFalse();
    }

    [Theory]
    [InlineData("ConfigurationViewer")]
    [InlineData("ConfigurationFull")]
    [InlineData("DataToolEditor")]
    [InlineData("DataToolFull")]
    public async Task CreateAsync_非超管授予受限角色_拒绝(string restrictedRole)
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var result = await h.Service.CreateAsync(new CreateUserRequest
        {
            UserName = "newuser",
            Password = "Test123!",
            Roles = new List<string> { Roles.Menus.OrderViewer, restrictedRole }
        });

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("仅超级管理员");
        h.Context.Users.Any(u => u.UserName == "newuser").Should().BeFalse();
    }

    [Fact]
    public async Task CreateAsync_非超管创建普通用户_成功()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var result = await h.Service.CreateAsync(new CreateUserRequest
        {
            UserName = "worker1",
            Password = "Test123!",
            Roles = new List<string> { Roles.Menus.OrderViewer, Roles.Menus.UserFull }
        });

        result.Success.Should().BeTrue(result.Message);
        result.Data!.Roles.Should().Contain(Roles.Menus.OrderViewer).And.Contain(Roles.Menus.UserFull);
    }

    [Fact]
    public async Task CreateAsync_超管可创建Admin账号()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: true);
        var result = await h.Service.CreateAsync(new CreateUserRequest
        {
            UserName = "newadmin",
            Password = "Test123!",
            Roles = new List<string> { Roles.Admin }
        });

        result.Success.Should().BeTrue(result.Message);
    }

    // ========== UpdateAsync ==========

    [Fact]
    public async Task UpdateAsync_非超管修改Admin账号_拒绝()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var target = await h.SeedUserAsync("admin1", true, Roles.Admin);
        var result = await h.Service.UpdateAsync(target.Id, new UpdateUserRequest
        {
            FullName = "改名",
            IsActive = true,
            Roles = new List<string> { Roles.Admin, Roles.Menus.OrderViewer }
        });

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("仅超级管理员");
    }

    [Fact]
    public async Task UpdateAsync_非超管修改受限角色账号_拒绝()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var target = await h.SeedUserAsync("tool1", true, Roles.Menus.DataToolEditor);
        var result = await h.Service.UpdateAsync(target.Id, new UpdateUserRequest
        {
            FullName = "改名",
            IsActive = true,
            Roles = new List<string> { Roles.Menus.DataToolViewer }
        });

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("仅超级管理员");
    }

    [Fact]
    public async Task UpdateAsync_非超管授予Admin身份_拒绝()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var target = await h.SeedUserAsync("worker1", true, Roles.Menus.OrderViewer);
        var result = await h.Service.UpdateAsync(target.Id, new UpdateUserRequest
        {
            FullName = "worker1",
            IsActive = true,
            Roles = new List<string> { Roles.Menus.OrderViewer, Roles.Admin }
        });

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("仅超级管理员");
    }

    [Theory]
    [InlineData("ConfigurationViewer")]
    [InlineData("ConfigurationEditor")]
    [InlineData("DataToolEditor")]
    [InlineData("DataToolFull")]
    public async Task UpdateAsync_非超管授予受限角色_拒绝(string restrictedRole)
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var target = await h.SeedUserAsync("worker1", true, Roles.Menus.OrderViewer);
        var result = await h.Service.UpdateAsync(target.Id, new UpdateUserRequest
        {
            FullName = "worker1",
            IsActive = true,
            Roles = new List<string> { restrictedRole }
        });

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("仅超级管理员");
    }

    [Fact]
    public async Task UpdateAsync_最后一个启用Admin不可降级或停用_拒绝()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: true);
        var admin = await h.SeedUserAsync("admin1", true, Roles.Admin);

        // 超管操作自己：去掉 Admin 角色
        var demote = await h.Service.UpdateAsync(admin.Id, new UpdateUserRequest
        {
            FullName = "admin1",
            IsActive = true,
            Roles = new List<string> { Roles.Menus.OrderViewer }
        });
        demote.Success.Should().BeFalse();
        demote.Message.Should().Contain("超级管理员");

        // 超管操作自己：停用
        var disable = await h.Service.UpdateAsync(admin.Id, new UpdateUserRequest
        {
            FullName = "admin1",
            IsActive = false,
            Roles = new List<string> { Roles.Admin }
        });
        disable.Success.Should().BeFalse();
        disable.Message.Should().Contain("超级管理员");
    }

    [Fact]
    public async Task UpdateAsync_存在另一个启用Admin_可降级当前Admin()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: true);
        var admin1 = await h.SeedUserAsync("admin1", true, Roles.Admin);
        await h.SeedUserAsync("admin2", true, Roles.Admin);

        var result = await h.Service.UpdateAsync(admin1.Id, new UpdateUserRequest
        {
            FullName = "admin1",
            IsActive = true,
            Roles = new List<string> { Roles.Menus.OrderViewer }
        });
        result.Success.Should().BeTrue(result.Message);
    }

    [Fact]
    public async Task UpdateAsync_最后一个启用UserFull不可停用或降级_拒绝()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        // 操作者本身是甲方管理员（UserFull），系统里唯一启用的 UserFull
        var operatorUser = await h.SeedUserAsync("clientadmin", true, Roles.Menus.UserFull);
        var other = await h.SeedUserAsync("worker1", true, Roles.Menus.OrderViewer);

        var disable = await h.Service.UpdateAsync(operatorUser.Id, new UpdateUserRequest
        {
            FullName = "clientadmin",
            IsActive = false,
            Roles = new List<string> { Roles.Menus.UserFull }
        });
        disable.Success.Should().BeFalse();
        disable.Message.Should().Contain("用户管理员");

        var demote = await h.Service.UpdateAsync(operatorUser.Id, new UpdateUserRequest
        {
            FullName = "clientadmin",
            IsActive = true,
            Roles = new List<string> { Roles.Menus.UserEditor }
        });
        demote.Success.Should().BeFalse();
        demote.Message.Should().Contain("用户管理员");

        // 普通用户（非 UserFull）可正常停用
        var disableOther = await h.Service.UpdateAsync(other.Id, new UpdateUserRequest
        {
            FullName = "worker1",
            IsActive = false,
            Roles = new List<string> { Roles.Menus.OrderViewer }
        });
        disableOther.Success.Should().BeTrue(disableOther.Message);
    }

    [Fact]
    public async Task UpdateAsync_存在另一个启用UserFull_可降级()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var userAdmin = await h.SeedUserAsync("clientadmin", true, Roles.Menus.UserFull);
        await h.SeedUserAsync("clientadmin2", true, Roles.Menus.UserFull);

        var result = await h.Service.UpdateAsync(userAdmin.Id, new UpdateUserRequest
        {
            FullName = "clientadmin",
            IsActive = true,
            Roles = new List<string> { Roles.Menus.UserEditor }
        });
        result.Success.Should().BeTrue(result.Message);
    }

    [Fact]
    public async Task UpdateAsync_非超管正常调整普通用户角色_成功()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var target = await h.SeedUserAsync("worker1", true, Roles.Menus.OrderViewer);
        var result = await h.Service.UpdateAsync(target.Id, new UpdateUserRequest
        {
            FullName = "worker1新",
            IsActive = true,
            Roles = new List<string> { Roles.Menus.OrderFull, Roles.Menus.DataToolViewer }
        });
        result.Success.Should().BeTrue(result.Message);
    }

    // ========== ResetPasswordAsync ==========

    [Theory]
    [InlineData("Admin")]
    [InlineData("ConfigurationViewer")]
    [InlineData("DataToolEditor")]
    public async Task ResetPasswordAsync_非超管重置超管或受限角色账号_拒绝(string role)
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var target = await h.SeedUserAsync("special", true, role);
        var result = await h.Service.ResetPasswordAsync(target.Id, new ResetPasswordRequest { NewPassword = "NewPass123!" });

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("仅超级管理员");
    }

    [Fact]
    public async Task ResetPasswordAsync_非超管重置普通账号_成功()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var target = await h.SeedUserAsync("worker1", true, Roles.Menus.OrderViewer);
        var result = await h.Service.ResetPasswordAsync(target.Id, new ResetPasswordRequest { NewPassword = "NewPass123!" });

        result.Success.Should().BeTrue(result.Message);
    }

    // ========== DeleteAsync ==========

    [Fact]
    public async Task DeleteAsync_Admin账号任何人均不可删除()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: true);
        var admin = await h.SeedUserAsync("admin1", true, Roles.Admin);
        await h.SeedUserAsync("admin2", true, Roles.Admin);

        var result = await h.Service.DeleteAsync(admin.Id);
        result.Success.Should().BeFalse();
        result.Message.Should().Contain("不能删除管理员账号");
    }

    [Fact]
    public async Task DeleteAsync_非超管删除受限角色账号_拒绝()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var target = await h.SeedUserAsync("cfg1", true, Roles.Menus.ConfigurationFull);
        var result = await h.Service.DeleteAsync(target.Id);

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("仅超级管理员");
    }

    [Fact]
    public async Task DeleteAsync_最后一个启用UserFull不可删除_拒绝()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var userAdmin = await h.SeedUserAsync("clientadmin", true, Roles.Menus.UserFull);
        var result = await h.Service.DeleteAsync(userAdmin.Id);

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("用户管理员");

        // 再有一个启用 UserFull 后即可删除
        await h.SeedUserAsync("clientadmin2", true, Roles.Menus.UserFull);
        var result2 = await h.Service.DeleteAsync(userAdmin.Id);
        result2.Success.Should().BeTrue(result2.Message);
    }

    [Fact]
    public async Task DeleteAsync_非超管删除普通用户_成功()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var target = await h.SeedUserAsync("worker1", true, Roles.Menus.OrderViewer);
        var result = await h.Service.DeleteAsync(target.Id);
        result.Success.Should().BeTrue(result.Message);
    }

    // ========== SyncAccountByEmployeeAsync ==========

    [Fact]
    public async Task SyncAccountByEmployeeAsync_非超管同步Admin账号_跳过且不修改()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var admin = await h.SeedUserAsync("ADMIN01", true, Roles.Admin);

        var result = await h.Service.SyncAccountByEmployeeAsync("ADMIN01", "ADMIN01-NEW", "改名人", false);

        result.Success.Should().BeTrue();
        var reloaded = await h.UserManager.FindByIdAsync(admin.Id);
        reloaded!.UserName.Should().Be("ADMIN01");
        reloaded.IsActive.Should().BeTrue();
        reloaded.FullName.Should().Be("ADMIN01");
    }

    [Fact]
    public async Task SyncAccountByEmployeeAsync_非超管同步受限角色账号_跳过()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var cfg = await h.SeedUserAsync("CFG01", true, Roles.Menus.ConfigurationEditor);

        var result = await h.Service.SyncAccountByEmployeeAsync("CFG01", "CFG01-NEW", "改名人", false);

        result.Success.Should().BeTrue();
        var reloaded = await h.UserManager.FindByIdAsync(cfg.Id);
        reloaded!.UserName.Should().Be("CFG01");
        reloaded.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task SyncAccountByEmployeeAsync_末位启用UserFull停用_跳过()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var userAdmin = await h.SeedUserAsync("EMP100", true, Roles.Menus.UserFull);

        var result = await h.Service.SyncAccountByEmployeeAsync("EMP100", "EMP100", "姓名", false);

        result.Success.Should().BeTrue();
        var reloaded = await h.UserManager.FindByIdAsync(userAdmin.Id);
        reloaded!.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task SyncAccountByEmployeeAsync_普通账号_正常同步()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        var target = await h.SeedUserAsync("EMP200", true, Roles.Menus.OrderViewer);

        var result = await h.Service.SyncAccountByEmployeeAsync("EMP200", "EMP200", "新姓名", true);

        result.Success.Should().BeTrue(result.Message);
        var reloaded = await h.UserManager.FindByIdAsync(target.Id);
        reloaded!.FullName.Should().Be("新姓名");
    }

    // ========== GetPagedAsync ==========

    [Fact]
    public async Task GetPagedAsync_非超管看不到超级管理员账号_且TotalCount不含超管()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: false);
        await h.SeedUserAsync("ADMIN01", true, Roles.Admin);
        await h.SeedUserAsync("worker1", true, Roles.Menus.OrderViewer);
        await h.SeedUserAsync("worker2", true, Roles.Menus.OrderViewer);

        var result = await h.Service.GetPagedAsync(1, 10);

        result.Success.Should().BeTrue();
        result.Data!.Items.Should().NotContain(u => u.UserName == "ADMIN01");
        result.Data.Items.Should().HaveCount(2);
        result.Data.TotalCount.Should().Be(2);

        // 分页口径：pageSize=1 时总数仍不含超管，逐页取也取不到超管
        var paged = await h.Service.GetPagedAsync(1, 1);
        paged.Data!.TotalCount.Should().Be(2);
        paged.Data.Items.Should().HaveCount(1);
        paged.Data.Items.Should().NotContain(u => u.UserName == "ADMIN01");
    }

    [Fact]
    public async Task GetPagedAsync_超管可见超级管理员账号()
    {
        using var h = await CreateHarnessAsync(isCurrentAdmin: true);
        await h.SeedUserAsync("ADMIN01", true, Roles.Admin);
        await h.SeedUserAsync("worker1", true, Roles.Menus.OrderViewer);

        var result = await h.Service.GetPagedAsync(1, 10);

        result.Success.Should().BeTrue();
        result.Data!.TotalCount.Should().Be(2);
        result.Data.Items.Should().Contain(u => u.UserName == "ADMIN01");
    }
}
