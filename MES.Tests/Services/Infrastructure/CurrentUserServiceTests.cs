using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using MES.Api.Services;

namespace MES.Tests;

/// <summary>
/// CurrentUserService 用户名解析测试（2026-12-28）：
/// 回归「单位授权后数据工具实体清单不生效」——JwtService 用短名 "name" 签发用户名，
/// Identity.Name 恒 null 且 Email 为 NULL 的账号（SN）曾得到空串 → 被误判为系统内部调用。
/// </summary>
public class CurrentUserServiceTests
{
    private static CurrentUserService Create(ClaimsPrincipal? user)
    {
        var accessor = new Mock<IHttpContextAccessor>();
        if (user != null)
            accessor.SetupGet(x => x.HttpContext).Returns(new DefaultHttpContext { User = user });
        return new CurrentUserService(accessor.Object);
    }

    private static ClaimsPrincipal Principal(params Claim[] claims)
        => new(new ClaimsIdentity(claims, "TestAuth"));

    [Fact]
    public void GetUserName_Jwt短名name声明_返回用户名_不再落到空邮箱()
    {
        var user = Principal(
            new Claim("sub", "uid-1"),
            new Claim("name", "SN"),
            new Claim("email", ""));

        Create(user).GetUserName().Should().Be("SN");
    }

    [Fact]
    public void GetUserName_ClaimTypesName优先于短名name()
    {
        var user = Principal(
            new Claim(ClaimTypes.Name, "ordered"),
            new Claim("name", "raw"));

        Create(user).GetUserName().Should().Be("ordered");
    }

    [Fact]
    public void GetUserName_无name声明_回退邮箱()
    {
        var user = Principal(new Claim(ClaimTypes.Email, "admin@mes.com"));

        Create(user).GetUserName().Should().Be("admin@mes.com");
    }

    [Fact]
    public void GetUserName_无登录上下文_返回system()
    {
        Create(null).GetUserName().Should().Be("system");
    }

    [Fact]
    public void GetUserName_name与邮箱均为空_返回system()
    {
        var user = Principal(new Claim("name", ""), new Claim("email", ""));

        Create(user).GetUserName().Should().Be("system");
    }
}
