namespace MES.Data.Entities.Auth;

/// <summary>
/// 登录审计日志（成功与失败均记录，含客户端 IP / User-Agent）
/// </summary>
public class LoginLog : BaseEntity
{
    /// <summary>
    /// 登录用户名（匹配到用户时为其用户名，未匹配时为输入的标识）
    /// </summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// 姓名（匹配到用户时取 AppUser.FullName）
    /// </summary>
    public string? FullName { get; set; }

    /// <summary>
    /// 匹配到的用户ID（用户名不存在时为空）
    /// </summary>
    public string? UserId { get; set; }

    /// <summary>
    /// 是否登录成功
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// 失败原因（成功时为空）
    /// </summary>
    public string? FailReason { get; set; }

    /// <summary>
    /// 客户端 IP
    /// </summary>
    public string? Ip { get; set; }

    /// <summary>
    /// 客户端 User-Agent
    /// </summary>
    public string? UserAgent { get; set; }
}
