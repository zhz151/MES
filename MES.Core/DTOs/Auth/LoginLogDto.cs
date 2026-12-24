namespace MES.Core.DTOs.Auth;

/// <summary>
/// 登录日志查询结果行
/// </summary>
public class LoginLogDto
{
    public int Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public string? UserId { get; set; }
    public bool Success { get; set; }
    public string? FailReason { get; set; }
    public string? Ip { get; set; }
    public string? UserAgent { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
}
