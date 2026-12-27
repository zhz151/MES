using MES.Core.DTOs.Configuration;

namespace MES.Core.Interfaces.Configuration;

/// <summary>单位授权配置快照（无配置行时为 null）</summary>
public class UnitAccessConfigSnapshot
{
    /// <summary>单位管理员账号用户名（如 SN）</summary>
    public string UnitAdminUserName { get; set; } = string.Empty;

    /// <summary>允许访问的叶子页面路由（已规范化）</summary>
    public List<string> AllowedRoutes { get; set; } = new();

    /// <summary>允许在数据工具中查看/使用的实体 Key（空 = 全部不可见）</summary>
    public List<string> AllowedDataEntities { get; set; } = new();

    /// <summary>由 AllowedRoutes 反推的允许主菜单前缀集合</summary>
    public HashSet<string> AllowedMenus { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>登录/刷新时按单位白名单裁剪后的角色与路由白名单</summary>
public class UnitAccessResolveResult
{
    public List<string> Roles { get; set; } = new();

    /// <summary>写入 JWT 的 unit_routes claim（逗号串）；null = 不限制（不写 claim）</summary>
    public string? UnitRoutes { get; set; }
}

/// <summary>
/// 单位授权配置服务（单表单行）。2026-12-28。
/// </summary>
public interface IUnitAccessConfigService
{
    /// <summary>读取配置（无配置行返回 Configured=false 的空 DTO）</summary>
    Task<UnitAccessConfigDto> GetAsync();

    /// <summary>保存配置（校验后单行 upsert）</summary>
    Task<bool> SaveAsync(UnitAccessConfigDto dto);

    /// <summary>读取快照（无配置行返回 null = 不限制）</summary>
    Task<UnitAccessConfigSnapshot?> GetSnapshotAsync();

    /// <summary>
    /// 登录/刷新签发 JWT 时裁剪角色：超级管理员或无配置行 → 原样返回且 UnitRoutes=null；
    /// 其它用户 → 仅保留菜单在单位白名单内的角色，并返回 UnitRoutes。
    /// </summary>
    Task<UnitAccessResolveResult> ResolveRolesAsync(IEnumerable<string> roles);
}
