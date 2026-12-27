namespace MES.Shared.Constants;

/// <summary>额外路由（不在菜单树上、由页内按钮进入的页面）及其归属锚点叶子路由</summary>
public sealed record UnitAccessExtraRoute(string Route, string[] AnchorLeafRoutes);

/// <summary>单位授权可配置的主菜单定义：叶子路由 + 额外路由</summary>
public sealed record UnitAccessMenuDefinition(
    string Prefix,
    string DisplayName,
    string[] LeafRoutes,
    UnitAccessExtraRoute[] ExtraRoutes);

/// <summary>
/// 单位菜单授权目录（2026-12-28）—— 单位授权配置页 / 登录裁剪角色 / 前端路由守卫共用的单一事实来源。
/// 每个主菜单列出其全部叶子页面路由（与 AppMenu 一一对应），以及菜单树之外由页内按钮进入的额外路由。
/// </summary>
public static class UnitAccessCatalog
{
    public const string HomeRoute = "/";
    public const string LoginRoute = "/login";
    /// <summary>仅超级管理员可见的配置页（不进单位白名单候选）</summary>
    public const string AdminOnlyRoute = "/unit-access";

    private static readonly string[] WarehouseLeaves =
    {
        "/warehouse/monthly-stock",
        "/warehouse/roundbar",
        "/warehouse/raw",
        "/warehouse/semi",
        "/warehouse/wip",
        "/warehouse/external_fg",
        "/warehouse/fg",
        "/warehouse/fg_stock",
        "/warehouse/defect",
    };

    /// <summary>17 主菜单（顺序与 Roles.Menus / UserRoleDisplayHelper.MenuTiers 一致）</summary>
    public static readonly IReadOnlyList<UnitAccessMenuDefinition> Menus = new[]
    {
        new UnitAccessMenuDefinition("Order", "订单管理",
            new[] { "/orders", "/orders/entrusted-processing", "/customers" },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("WorkOrder", "工单管理",
            new[] { "/workorders", "/material-plan-overview", "/workorders-demand-adjustment", "/workorder-execution", "/fixed-length-work-order-view" },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("Scheduling", "计划排程",
            new[] { "/scheduling-plans", "/cold-roll-plans", "/batch-plans" },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("Batch", "生产执行",
            new[] { "/batches", "/production-records", "/batch-weighings", "/section-outsources", "/outsource-vendors" },
            new[]
            {
                new UnitAccessExtraRoute("/process-card-print", new[] { "/batches" }),
                new UnitAccessExtraRoute("/cut-length-data", new[] { "/production-records" }),
                new UnitAccessExtraRoute("/outsource-recoveries", new[] { "/section-outsources" }),
            }),
        new UnitAccessMenuDefinition("Quality", "质量管理",
            new[]
            {
                "/quality/inspection-records",
                "/quality/finished-packaging",
                "/quality/inspection-patrol",
                "/quality/cold-roll-draw-first-inspection",
                "/quality/nonconforming-feedback",
                "/quality/ncr",
                "/quality/furnace",
                "/quality/chemical-analysis",
                "/quality/hardness-test",
                "/quality/grain-size-test",
                "/quality/pitting-corrosion-test",
                "/quality/intergranular-corrosion-test",
                "/quality/tensile-test",
                "/quality/metallographic-test",
                "/quality/flattening-test",
                "/quality/flaring-test",
                "/quality/ndt-reports",
                "/quality/certificates",
            },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("Material", "物料管理",
            new[] { "/purchase-orders", "/subcontract-orders", "/subcontract-return-items", "/materials/finished-orders", "/suppliers" },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("Warehouse", "仓库管理",
            WarehouseLeaves,
            new[]
            {
                new UnitAccessExtraRoute("/warehouse", WarehouseLeaves),
                new UnitAccessExtraRoute("/warehouse/inbound", WarehouseLeaves),
                new UnitAccessExtraRoute("/warehouse/outbound", WarehouseLeaves),
                new UnitAccessExtraRoute("/warehouse/inbound-history", WarehouseLeaves),
                new UnitAccessExtraRoute("/warehouse/outbound-history", WarehouseLeaves),
            }),
        new UnitAccessMenuDefinition("EntrustedWarehouse", "受托加工库",
            new[] { "/entrusted-warehouse/raw", "/entrusted-warehouse/finished" },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("Equipment", "设备管理",
            new[] { "/equipment", "/repair-orders", "/maintenance-orders", "/inspection-records" },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("Standard", "产品标准",
            new[]
            {
                "/standard-registers",
                "/standard-inspection-requirements",
                "/sub-standard-quick-views",
                "/grade-chemical-compositions",
                "/grade-physical-properties",
                "/grade-mappings",
                "/factory-inspection-requirements",
            },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("Report", "报表系统",
            new[] { "/reports/overview" },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("DataTool", "数据工具",
            new[] { "/data-exchange" },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("Scan", "扫码及看板",
            new[]
            {
                "/mobile-report",
                "/repair-execute",
                "/urgent-inspection-board",
                "/urgent-batch-board",
                "/cold-roll-draw-board",
            },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("BasicData", "基础资料",
            new[] { "/workstations", "/employees", "/workshop-areas" },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("Configuration", "系统参数",
            new[]
            {
                "/process-definitions",
                "/standard-work-days",
                "/dict-value-definitions",
                "/enum-display-definitions",
                "/config-parameters",
                "/attachment-retention",
                "/print-config",
                "/numbering-rules",
            },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("ProductionParam", "生产参数",
            new[]
            {
                "/section-standard-days",
                "/process-cycle-default",
                "/daily-output-estimates",
                "/work-calendar",
                "/cold-roll-capacities",
                "/cold-roll-machine-configs",
                "/section-paragraph-config-settings",
            },
            Array.Empty<UnitAccessExtraRoute>()),
        new UnitAccessMenuDefinition("User", "用户管理",
            new[] { "/admin/users" },
            Array.Empty<UnitAccessExtraRoute>()),
    };

    /// <summary>规范化路由：去空白/查询串/锚点、补前导斜杠、去尾斜杠（根保留 /）、转小写</summary>
    public static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return HomeRoute;
        var p = path.Trim();
        var cut = p.IndexOfAny(new[] { '?', '#' });
        if (cut >= 0) p = p[..cut];
        if (!p.StartsWith('/')) p = "/" + p;
        while (p.Length > 1 && p.EndsWith('/')) p = p[..^1];
        return p.ToLowerInvariant();
    }

    private static bool MatchesPrefix(string normalizedPath, string route)
        => normalizedPath.Equals(route, StringComparison.OrdinalIgnoreCase)
           || normalizedPath.StartsWith(route + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>找路径归属的叶子路由（最长前缀匹配，按段边界）</summary>
    public static string? FindLeafOwner(string? path)
    {
        var p = NormalizePath(path);
        if (p == HomeRoute) return null;
        string? best = null;
        foreach (var menu in Menus)
        {
            foreach (var leaf in menu.LeafRoutes)
            {
                if (MatchesPrefix(p, leaf) && (best is null || leaf.Length > best.Length))
                    best = leaf;
            }
        }
        return best;
    }

    /// <summary>找路径归属的额外路由（最长前缀匹配，按段边界）</summary>
    public static UnitAccessExtraRoute? FindExtraRoute(string? path)
    {
        var p = NormalizePath(path);
        UnitAccessExtraRoute? best = null;
        foreach (var menu in Menus)
        {
            foreach (var extra in menu.ExtraRoutes)
            {
                if (MatchesPrefix(p, extra.Route) && (best is null || extra.Route.Length > best.Route.Length))
                    best = extra;
            }
        }
        return best;
    }

    /// <summary>
    /// 叶子页面白名单判定：allowedLeafRoutes 为 null = 不限制（无配置行/超级管理员）。
    /// 首页与登录页恒放行；/unit-access 恒不放行（仅 Admin 可见，Admin 无白名单限制不会走到这里）。
    /// 未登记路径放行（让 404 页面正常显示）。
    /// </summary>
    public static bool IsRouteAllowedByWhitelist(string? path, IReadOnlySet<string>? allowedLeafRoutes)
    {
        if (allowedLeafRoutes is null) return true;
        var p = NormalizePath(path);
        if (p == HomeRoute || p == LoginRoute) return true;
        if (p == AdminOnlyRoute) return false;

        var leaf = FindLeafOwner(p);
        if (leaf is not null)
            return allowedLeafRoutes.Contains(leaf);

        var extra = FindExtraRoute(p);
        if (extra is not null)
            return extra.AnchorLeafRoutes.Any(a => allowedLeafRoutes.Contains(a));

        return true;
    }

    /// <summary>是否为可配置的单位白名单叶子路由</summary>
    public static bool IsUnitConfigurableLeaf(string? route)
    {
        var p = NormalizePath(route);
        foreach (var menu in Menus)
        {
            if (menu.LeafRoutes.Contains(p, StringComparer.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>全部可配置叶子路由</summary>
    public static string[] GetAllLeafRoutes()
    {
        var all = new List<string>();
        foreach (var menu in Menus)
            all.AddRange(menu.LeafRoutes);
        return all.ToArray();
    }

    /// <summary>由允许的叶子路由反推允许的主菜单前缀集合（用于登录裁剪角色）</summary>
    public static HashSet<string> GetAllowedMenus(IEnumerable<string>? allowedLeafRoutes)
    {
        var allowed = new HashSet<string>(
            (allowedLeafRoutes ?? Enumerable.Empty<string>()).Select(NormalizePath),
            StringComparer.OrdinalIgnoreCase);
        var menus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var menu in Menus)
        {
            if (menu.LeafRoutes.Any(allowed.Contains))
                menus.Add(menu.Prefix);
        }
        return menus;
    }

    /// <summary>由角色名反查主菜单前缀（精确匹配 {Prefix}Viewer/Editor/Full），非菜单角色返回 null</summary>
    public static string? GetMenuPrefixByRole(string? role)
    {
        if (string.IsNullOrWhiteSpace(role)) return null;
        foreach (var menu in Menus)
        {
            if (string.Equals(role, menu.Prefix + "Viewer", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, menu.Prefix + "Editor", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, menu.Prefix + "Full", StringComparison.OrdinalIgnoreCase))
                return menu.Prefix;
        }
        return null;
    }

    /// <summary>按前缀取菜单定义</summary>
    public static UnitAccessMenuDefinition? FindMenu(string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix)) return null;
        return Menus.FirstOrDefault(m => string.Equals(m.Prefix, prefix, StringComparison.OrdinalIgnoreCase));
    }
}
