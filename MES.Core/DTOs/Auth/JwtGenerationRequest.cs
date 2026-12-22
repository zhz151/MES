namespace MES.Core.DTOs.Auth;

/// <summary>
/// JWT 令牌生成请求 DTO — 替代直接传递 AppUser 实体
/// </summary>
public class JwtGenerationRequest
{
    public string UserId { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public IList<string> Roles { get; set; } = new List<string>();

    /// <summary>Identity 安全戳：写入 JWT 供服务端校验（重置密码/强制下线后旧令牌失效）</summary>
    public string? SecurityStamp { get; set; }
}
