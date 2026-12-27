namespace MES.Data.Entities.Configuration;

/// <summary>
/// 单位授权配置 —— 「系统-单位授权」单表单行配置（2026-12-28）。
/// 只给一个使用单位使用：由系统管理员（Admin）配置单位管理员账号（如 SN）、
/// 该单位可访问的主菜单/页面白名单、以及数据工具可见实体清单。
/// 无配置行 = 不限制（兼容存量，所有用户按自身角色正常使用）。
/// </summary>
public class UnitAccessConfig : BaseEntity
{
    /// <summary>单位管理员账号用户名（如 SN）</summary>
    public string UnitAdminUserName { get; set; } = string.Empty;

    /// <summary>允许访问的叶子页面路由（英文路由，逗号分隔）</summary>
    public string AllowedRoutes { get; set; } = string.Empty;

    /// <summary>允许在数据工具中查看/使用的实体 Key（逗号分隔；为空 = 全部不可见）</summary>
    public string AllowedDataEntities { get; set; } = string.Empty;

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
