using System.Security.Claims;
using MES.Blazor.Shared;
using MES.Shared.Constants;

namespace MES.Blazor.Helpers;

/// <summary>
/// 单位菜单授权前端助手（2026-12-28）。
/// 白名单来源 = 登录/刷新时后端按单位授权配置写入 JWT 的 claim「unit_routes」（逗号分隔的叶子页面路由）。
/// 超级管理员 / 无该 claim（无配置行或非登录态）= 不限制（返回 null）。
/// 叶子页面级软拦：菜单/快捷入口/首页过滤 + 路由守卫（手敲 URL 拦回首页）。
/// </summary>
public static class UnitAccessHelper
{
    public const string UnitRoutesClaimType = "unit_routes";

    /// <summary>
    /// 当前用户允许访问的叶子路由集合；null = 不限制（Admin / 无配置行 / 未登录 / 无该 claim）。
    /// 有 claim 但内容全无效时返回空集合（fail-closed：仅首页/登录页可访问）。
    /// </summary>
    public static HashSet<string>? GetAllowedRoutes(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true) return null;
        if (user.IsInRole(Roles.Admin)) return null;
        var claim = user.FindFirst(UnitRoutesClaimType)?.Value;
        if (string.IsNullOrWhiteSpace(claim)) return null;

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in claim.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var normalized = UnitAccessCatalog.NormalizePath(raw);
            if (UnitAccessCatalog.IsUnitConfigurableLeaf(normalized))
                set.Add(normalized);
        }
        return set;
    }

    /// <summary>当前用户是否允许访问指定路由（软拦判定，口径同后端/路由守卫）</summary>
    public static bool IsRouteAllowed(ClaimsPrincipal? user, string? path)
        => UnitAccessCatalog.IsRouteAllowedByWhitelist(path, GetAllowedRoutes(user));

    /// <summary>按单位白名单过滤菜单树（保留有子节点的分组；白名单不限制时原样返回）</summary>
    public static IReadOnlyList<AppMenuNode> FilterMenu(IReadOnlyList<AppMenuNode> nodes, ClaimsPrincipal? user)
    {
        var allowed = GetAllowedRoutes(user);
        if (allowed is null) return nodes;
        return FilterNodes(nodes, allowed);
    }

    private static List<AppMenuNode> FilterNodes(IEnumerable<AppMenuNode> nodes, HashSet<string> allowed)
    {
        var result = new List<AppMenuNode>();
        foreach (var node in nodes)
        {
            if (node.IsLeaf)
            {
                if (UnitAccessCatalog.IsRouteAllowedByWhitelist(node.Href, allowed))
                    result.Add(node);
            }
            else
            {
                var children = FilterNodes(node.Children, allowed);
                if (children.Count == 0) continue;
                result.Add(new AppMenuNode
                {
                    Label = node.Label,
                    Policy = node.Policy,
                    Accent = node.Accent,   // 重建节点必须连同配色一起拷，否则白名单用户的分组菜单丢色
                    MatchAll = node.MatchAll,
                    Children = children,
                });
            }
        }
        return result;
    }

    /// <summary>按单位白名单过滤首页常用入口（白名单不限制时原样返回）</summary>
    public static IReadOnlyList<AppShortcut> FilterShortcuts(IReadOnlyList<AppShortcut> shortcuts, ClaimsPrincipal? user)
    {
        var allowed = GetAllowedRoutes(user);
        if (allowed is null) return shortcuts;
        return shortcuts
            .Where(s => UnitAccessCatalog.IsRouteAllowedByWhitelist(s.Href, allowed))
            .ToList();
    }

    /// <summary>
    /// 当前用户允许的菜单前缀集合；null = 不限制（Admin / 无配置行）。
    /// 用户管理角色分配弹窗用：非 Admin 操作者只能分配白名单内菜单的角色。
    /// </summary>
    public static HashSet<string>? GetAllowedMenus(ClaimsPrincipal? user)
    {
        var allowed = GetAllowedRoutes(user);
        if (allowed is null) return null;
        return UnitAccessCatalog.GetAllowedMenus(allowed);
    }
}
