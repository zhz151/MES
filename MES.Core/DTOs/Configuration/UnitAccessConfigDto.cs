namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 单位授权配置（「系统-单位授权」页，单行配置，2026-12-28）。
/// 无配置行时 Configured = false，表示不限制。
/// </summary>
public class UnitAccessConfigDto
{
    public int Id { get; set; }

    /// <summary>是否已配置（存在配置行）</summary>
    public bool Configured { get; set; }

    /// <summary>单位管理员账号用户名（如 SN）</summary>
    public string UnitAdminUserName { get; set; } = string.Empty;

    /// <summary>单位管理员账号当前已持有的角色名（只读展示，保存时不使用；2026-12-28）</summary>
    public List<string> UnitAdminRoles { get; set; } = new();

    /// <summary>允许访问的叶子页面路由</summary>
    public List<string> AllowedRoutes { get; set; } = new();

    /// <summary>允许在数据工具中查看/使用的实体 Key</summary>
    public List<string> AllowedDataEntities { get; set; } = new();

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    public DateTime? UpdatedTime { get; set; }
}
