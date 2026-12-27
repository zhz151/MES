using System.Security.Claims;
using MES.Core.Interfaces.Infrastructure;
using MES.Shared.Constants;

namespace MES.Api.Services;

/// <summary>
/// 当前用户服务，从 HTTP 上下文获取用户名（仅 Api 层依赖 IHttpContextAccessor）
/// </summary>
public class CurrentUserService : ICurrentUser
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUserService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public string GetUserName()
    {
        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext?.User?.Identity?.Name is { } name && !string.IsNullOrWhiteSpace(name))
            return name;

        // 后端 JwtService 用 JwtRegisteredClaimNames.Name（短名 "name"）签发用户名，
        // JwtBearer 默认入站映射不会把它映射为 ClaimTypes.Name → Identity.Name 恒 null；
        // 须显式回退读原始 "name" claim（与 PrintFooterHelper.ResolveOperator / 前端 CustomAuthStateProvider 同口径），
        // 否则会落到 Email 兜底，而 Email 为 NULL 的账号（如单位管理员 SN）会得到空串/system → 被误判为系统内部调用。
        var jwtName = httpContext?.User?.FindFirst("name")?.Value;
        if (!string.IsNullOrWhiteSpace(jwtName))
            return jwtName.Trim();

        var emailClaim = httpContext?.User?.FindFirst(ClaimTypes.Email) ?? httpContext?.User?.FindFirst("email");
        if (emailClaim != null && !string.IsNullOrWhiteSpace(emailClaim.Value))
            return emailClaim.Value.Trim();

        return "system";
    }

    public bool IsAdmin()
    {
        return _httpContextAccessor.HttpContext?.User?.IsInRole(Roles.Admin) ?? false;
    }
}
