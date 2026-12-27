using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MES.Auth.Services;
using MES.Core.DTOs.Auth;
using MES.Core.Interfaces.Auth;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Auth;
using MES.Shared.Constants;

namespace MES.Tests;

/// <summary>
/// AuthService 登录审计埋点测试：成功/失败均落 LoginLogs，含失败原因、IP、UA（超长截断）
/// </summary>
public class AuthServiceLoginAuditTests
{
    private sealed class Harness : IDisposable
    {
        public AppDbContext Context { get; }
        public Mock<UserManager<AppUser>> UserManagerMock { get; } = new(
            Mock.Of<IUserStore<AppUser>>(), null!, null!, null!, null!, null!, null!, null!, null!);
        public Mock<SignInManager<AppUser>> SignInManagerMock { get; }
        public Mock<IJwtService> JwtServiceMock { get; } = new();
        public Mock<IUnitAccessConfigService> UnitAccessMock { get; } = new();
        public AuthService Service { get; }

        public Harness()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase($"AuthAuditTest_{Guid.NewGuid():N}")
                .Options;
            Context = new AppDbContext(options);

            SignInManagerMock = new Mock<SignInManager<AppUser>>(
                UserManagerMock.Object,
                new Mock<IHttpContextAccessor>().Object,
                new Mock<IUserClaimsPrincipalFactory<AppUser>>().Object,
                new Mock<IOptions<IdentityOptions>>().Object,
                new Mock<ILogger<SignInManager<AppUser>>>().Object,
                new Mock<IAuthenticationSchemeProvider>().Object,
                new Mock<IUserConfirmation<AppUser>>().Object);

            UserManagerMock.Setup(x => x.IsInRoleAsync(It.IsAny<AppUser>(), Roles.Admin)).ReturnsAsync(false);

            var configuration = new ConfigurationBuilder().Build();
            var logger = new Mock<ILogger<AuthService>>().Object;
            UnitAccessMock.Setup(x => x.ResolveRolesAsync(It.IsAny<IEnumerable<string>>()))
                .ReturnsAsync((IEnumerable<string> roles) => new UnitAccessResolveResult
                {
                    Roles = roles.ToList(),
                    UnitRoutes = null,
                });
            Service = new AuthService(UserManagerMock.Object, SignInManagerMock.Object, configuration,
                JwtServiceMock.Object, Context, UnitAccessMock.Object, logger);
        }

        public void Dispose() => Context.Dispose();
    }

    [Fact]
    public async Task LoginAsync_用户名或邮箱为空_记录失败日志()
    {
        using var h = new Harness();

        var result = await h.Service.LoginAsync(new LoginRequest { Email = "", Password = "pwd" }, "1.2.3.4", "UA");

        result.Success.Should().BeFalse();
        var log = h.Context.LoginLogs.AsNoTracking().Single();
        log.Success.Should().BeFalse();
        log.FailReason.Should().Be("用户名/邮箱不能为空");
        log.UserId.Should().BeNull();
        log.Ip.Should().Be("1.2.3.4");
        log.UserAgent.Should().Be("UA");
    }

    [Fact]
    public async Task LoginAsync_用户不存在_记录失败日志()
    {
        using var h = new Harness();
        h.UserManagerMock.Setup(x => x.FindByNameAsync("nobody")).ReturnsAsync((AppUser?)null);
        h.UserManagerMock.Setup(x => x.FindByEmailAsync("nobody")).ReturnsAsync((AppUser?)null);

        var result = await h.Service.LoginAsync(new LoginRequest { Email = "nobody", Password = "pwd" });

        result.Success.Should().BeFalse();
        var log = h.Context.LoginLogs.AsNoTracking().Single();
        log.UserName.Should().Be("nobody");
        log.Success.Should().BeFalse();
        log.FailReason.Should().Be("用户名或密码错误");
        log.UserId.Should().BeNull();
    }

    [Fact]
    public async Task LoginAsync_密码错误_记录失败日志并带用户ID()
    {
        using var h = new Harness();
        var user = new AppUser { Id = "u-1", UserName = "zhangsan", IsActive = true };
        h.UserManagerMock.Setup(x => x.FindByNameAsync("zhangsan")).ReturnsAsync(user);
        h.SignInManagerMock.Setup(x => x.CheckPasswordSignInAsync(user, "wrong", true))
            .ReturnsAsync(SignInResult.Failed);

        var result = await h.Service.LoginAsync(new LoginRequest { Email = "zhangsan", Password = "wrong" }, "10.0.0.1", "UA");

        result.Success.Should().BeFalse();
        var log = h.Context.LoginLogs.AsNoTracking().Single();
        log.Success.Should().BeFalse();
        log.FailReason.Should().Be("用户名或密码错误");
        log.UserId.Should().Be("u-1");
    }

    [Fact]
    public async Task LoginAsync_账号停用_记录失败日志()
    {
        using var h = new Harness();
        var user = new AppUser { Id = "u-2", UserName = "disabled", IsActive = false };
        h.UserManagerMock.Setup(x => x.FindByNameAsync("disabled")).ReturnsAsync(user);
        h.SignInManagerMock.Setup(x => x.CheckPasswordSignInAsync(user, "pwd", true))
            .ReturnsAsync(SignInResult.Success);

        var result = await h.Service.LoginAsync(new LoginRequest { Email = "disabled", Password = "pwd" });

        result.Success.Should().BeFalse();
        var log = h.Context.LoginLogs.AsNoTracking().Single();
        log.Success.Should().BeFalse();
        log.FailReason.Should().Be("账号已被停用，请联系管理员");
        log.UserId.Should().Be("u-2");
    }

    [Fact]
    public async Task LoginAsync_登录成功_记录成功日志并将UA精简为摘要()
    {
        using var h = new Harness();
        var user = new AppUser
        {
            Id = "u-3",
            UserName = "zhangsan",
            Email = "zhangsan@test.com",
            FullName = "张三",
            IsActive = true,
            SecurityStamp = "stamp"
        };
        h.UserManagerMock.Setup(x => x.FindByNameAsync("zhangsan")).ReturnsAsync(user);
        h.UserManagerMock.Setup(x => x.GetRolesAsync(user)).ReturnsAsync(new List<string> { "BatchViewer" });
        h.UserManagerMock.Setup(x => x.UpdateAsync(user)).ReturnsAsync(IdentityResult.Success);
        h.SignInManagerMock.Setup(x => x.CheckPasswordSignInAsync(user, "pwd", true))
            .ReturnsAsync(SignInResult.Success);
        h.JwtServiceMock.Setup(x => x.GenerateTokenAsync(It.IsAny<JwtGenerationRequest>()))
            .ReturnsAsync("jwt-token");

        var ua = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";
        var result = await h.Service.LoginAsync(new LoginRequest { Email = "zhangsan", Password = "pwd" }, "203.0.113.5", ua);

        result.Success.Should().BeTrue();
        result.Data!.Token.Should().Be("jwt-token");

        var log = h.Context.LoginLogs.AsNoTracking().Single();
        log.UserName.Should().Be("zhangsan");
        log.FullName.Should().Be("张三");
        log.UserId.Should().Be("u-3");
        log.Success.Should().BeTrue();
        log.FailReason.Should().BeNull();
        log.Ip.Should().Be("203.0.113.5");
        log.UserAgent.Should().Be("Chrome 120 / Windows 10");
    }

    [Fact]
    public async Task LoginAsync_无法识别的UA_回退为截断原文()
    {
        using var h = new Harness();
        var user = new AppUser
        {
            Id = "u-5",
            UserName = "zhaoliu",
            Email = "zhaoliu@test.com",
            FullName = "赵六",
            IsActive = true,
            SecurityStamp = "stamp"
        };
        h.UserManagerMock.Setup(x => x.FindByNameAsync("zhaoliu")).ReturnsAsync(user);
        h.UserManagerMock.Setup(x => x.GetRolesAsync(user)).ReturnsAsync(new List<string> { "BatchViewer" });
        h.UserManagerMock.Setup(x => x.UpdateAsync(user)).ReturnsAsync(IdentityResult.Success);
        h.SignInManagerMock.Setup(x => x.CheckPasswordSignInAsync(user, "pwd", true))
            .ReturnsAsync(SignInResult.Success);
        h.JwtServiceMock.Setup(x => x.GenerateTokenAsync(It.IsAny<JwtGenerationRequest>()))
            .ReturnsAsync("jwt-token");

        var longUa = new string('A', 400);
        var result = await h.Service.LoginAsync(new LoginRequest { Email = "zhaoliu", Password = "pwd" }, "203.0.113.5", longUa);

        result.Success.Should().BeTrue();
        var log = h.Context.LoginLogs.AsNoTracking().Single();
        log.UserAgent.Should().NotBeNull();
        log.UserAgent!.Length.Should().Be(80);
    }

    [Fact]
    public async Task LoginAsync_邮箱登录_日志用户名取解析到的登录名()
    {
        using var h = new Harness();
        var user = new AppUser
        {
            Id = "u-4",
            UserName = "wangwu",
            Email = "wangwu@test.com",
            FullName = "王五",
            IsActive = true,
            SecurityStamp = "stamp"
        };
        h.UserManagerMock.Setup(x => x.FindByEmailAsync("wangwu@test.com")).ReturnsAsync(user);
        h.UserManagerMock.Setup(x => x.GetRolesAsync(user)).ReturnsAsync(new List<string> { "OrderViewer" });
        h.UserManagerMock.Setup(x => x.UpdateAsync(user)).ReturnsAsync(IdentityResult.Success);
        h.SignInManagerMock.Setup(x => x.CheckPasswordSignInAsync(user, "pwd", true))
            .ReturnsAsync(SignInResult.Success);
        h.JwtServiceMock.Setup(x => x.GenerateTokenAsync(It.IsAny<JwtGenerationRequest>()))
            .ReturnsAsync("jwt-token");

        var result = await h.Service.LoginAsync(new LoginRequest { Email = "wangwu@test.com", Password = "pwd" });

        result.Success.Should().BeTrue();
        var log = h.Context.LoginLogs.AsNoTracking().Single();
        log.UserName.Should().Be("wangwu");
        log.FullName.Should().Be("王五");
    }

    [Fact]
    public async Task LoginAsync_超级管理员登录成功_不记录日志()
    {
        using var h = new Harness();
        var user = new AppUser
        {
            Id = "u-admin",
            UserName = "admin",
            Email = "admin@test.com",
            FullName = "管理员",
            IsActive = true,
            SecurityStamp = "stamp"
        };
        h.UserManagerMock.Setup(x => x.FindByNameAsync("admin")).ReturnsAsync(user);
        h.UserManagerMock.Setup(x => x.IsInRoleAsync(user, Roles.Admin)).ReturnsAsync(true);
        h.UserManagerMock.Setup(x => x.GetRolesAsync(user)).ReturnsAsync(new List<string> { "Admin" });
        h.UserManagerMock.Setup(x => x.UpdateAsync(user)).ReturnsAsync(IdentityResult.Success);
        h.SignInManagerMock.Setup(x => x.CheckPasswordSignInAsync(user, "pwd", true))
            .ReturnsAsync(SignInResult.Success);
        h.JwtServiceMock.Setup(x => x.GenerateTokenAsync(It.IsAny<JwtGenerationRequest>()))
            .ReturnsAsync("jwt-token");

        var result = await h.Service.LoginAsync(new LoginRequest { Email = "admin", Password = "pwd" });

        result.Success.Should().BeTrue();
        h.Context.LoginLogs.AsNoTracking().Count().Should().Be(0);
    }

    [Fact]
    public async Task LoginAsync_超级管理员密码错误_不记录日志()
    {
        using var h = new Harness();
        var user = new AppUser { Id = "u-admin", UserName = "admin", FullName = "管理员", IsActive = true };
        h.UserManagerMock.Setup(x => x.FindByNameAsync("admin")).ReturnsAsync(user);
        h.UserManagerMock.Setup(x => x.IsInRoleAsync(user, Roles.Admin)).ReturnsAsync(true);
        h.SignInManagerMock.Setup(x => x.CheckPasswordSignInAsync(user, "wrong", true))
            .ReturnsAsync(SignInResult.Failed);

        var result = await h.Service.LoginAsync(new LoginRequest { Email = "admin", Password = "wrong" });

        result.Success.Should().BeFalse();
        h.Context.LoginLogs.AsNoTracking().Count().Should().Be(0);
    }
}
