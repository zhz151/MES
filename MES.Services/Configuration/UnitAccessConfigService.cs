using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MES.Core.Exceptions;
using MES.Data;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Configuration;
using MES.Services.DataExchange;
using MES.Shared.Constants;

namespace MES.Services.Configuration;

/// <summary>
/// 单位授权配置服务（「系统-单位授权」单表单行，2026-12-28）。
/// 只给一个使用单位用：单位管理员账号 + 页面白名单 + 数据工具实体清单；
/// 无配置行 = 不限制（兼容存量）。保存后不刷缓存，用户重新登录/刷新令牌即按最新配置重签。
/// 保存时会为单位管理员账号补齐白名单内菜单的缺失最低档（Viewer）角色
/// （登录角色裁剪只裁不授，账号缺菜单角色时白名单勾了也看不到该菜单）。
/// </summary>
public class UnitAccessConfigService : IUnitAccessConfigService
{
    private const int MaxListLength = 4000;
    private const int MaxRemarkLength = 200;
    private const int MaxUserNameLength = 100;

    private readonly AppDbContext _context;

    public UnitAccessConfigService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<UnitAccessConfigDto> GetAsync()
    {
        var entity = await _context.UnitAccessConfigs
            .AsNoTracking()
            .OrderBy(e => e.Id)
            .FirstOrDefaultAsync();

        if (entity == null)
        {
            return new UnitAccessConfigDto { Configured = false };
        }

        // 单位管理员账号当前角色（只读展示：超级管理员在用户管理中为其分配最高权限时据此限档）
        var unitAdminRoles = new List<string>();
        var unitAdminName = entity.UnitAdminUserName?.Trim();
        if (!string.IsNullOrWhiteSpace(unitAdminName))
        {
            var unitAdmin = await _context.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.UserName == unitAdminName);
            if (unitAdmin != null)
            {
                unitAdminRoles = await (from ur in _context.UserRoles
                                        join r in _context.Roles on ur.RoleId equals r.Id
                                        where ur.UserId == unitAdmin.Id && r.Name != null
                                        select r.Name).ToListAsync();
            }
        }

        return new UnitAccessConfigDto
        {
            Id = entity.Id,
            Configured = true,
            UnitAdminUserName = entity.UnitAdminUserName ?? string.Empty,
            UnitAdminRoles = unitAdminRoles,
            AllowedRoutes = SplitList(entity.AllowedRoutes),
            AllowedDataEntities = SplitList(entity.AllowedDataEntities),
            Remark = entity.Remark,
            UpdatedTime = entity.UpdatedTime.DateTime,
        };
    }

    public async Task<bool> SaveAsync(UnitAccessConfigDto dto)
    {
        var userName = (dto.UnitAdminUserName ?? string.Empty).Trim();
        if (userName.Length == 0)
            throw new BusinessException("单位管理员用户名不能为空");
        if (userName.Length > MaxUserNameLength)
            throw new BusinessException($"单位管理员用户名不能超过 {MaxUserNameLength} 个字符");

        // 单位管理员账号不可为超级管理员（按库内账号实际角色校验）
        var user = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserName == userName);
        if (user != null)
        {
            var isAdmin = await (from ur in _context.UserRoles
                                 join r in _context.Roles on ur.RoleId equals r.Id
                                 where ur.UserId == user.Id && r.Name == Roles.Admin
                                 select ur).AnyAsync();
            if (isAdmin)
                throw new BusinessException("单位管理员账号不可为超级管理员");
        }

        // 页面白名单校验（必须为可配置叶子路由，至少勾选一个）
        var routes = new List<string>();
        var invalidRoutes = new List<string>();
        foreach (var raw in dto.AllowedRoutes ?? new List<string>())
        {
            var normalized = UnitAccessCatalog.NormalizePath(raw);
            if (!UnitAccessCatalog.IsUnitConfigurableLeaf(normalized))
            {
                invalidRoutes.Add(raw ?? string.Empty);
                continue;
            }
            if (!routes.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                routes.Add(normalized);
        }
        if (invalidRoutes.Count > 0)
            throw new BusinessException($"存在无效的页面路由：{string.Join("、", invalidRoutes)}");
        if (routes.Count == 0)
            throw new BusinessException("至少需要勾选一个允许访问的页面");

        // 数据工具实体清单校验（Key 必须存在于注册表；可为空 = 全部不可见）
        var registryKeys = DataExchangeRegistry.GetEntities()
            .Select(e => e.Key)
            .ToDictionary(k => k, k => k, StringComparer.OrdinalIgnoreCase);
        var entities = new List<string>();
        var invalidEntities = new List<string>();
        foreach (var raw in dto.AllowedDataEntities ?? new List<string>())
        {
            var key = (raw ?? string.Empty).Trim();
            if (key.Length == 0) continue;
            if (!registryKeys.TryGetValue(key, out var canonical))
            {
                invalidEntities.Add(key);
                continue;
            }
            if (!entities.Contains(canonical, StringComparer.OrdinalIgnoreCase))
                entities.Add(canonical);
        }
        if (invalidEntities.Count > 0)
            throw new BusinessException($"存在无效的数据类型：{string.Join("、", invalidEntities)}");

        var routesText = string.Join(",", routes);
        if (routesText.Length > MaxListLength)
            throw new BusinessException("页面白名单过长，请减少勾选的页面");
        var entitiesText = string.Join(",", entities);
        if (entitiesText.Length > MaxListLength)
            throw new BusinessException("数据类型清单过长，请减少勾选的数据类型");
        var remark = dto.Remark?.Trim();
        if (!string.IsNullOrEmpty(remark) && remark.Length > MaxRemarkLength)
            throw new BusinessException($"备注不能超过 {MaxRemarkLength} 个字符");

        var entity = await _context.UnitAccessConfigs.OrderBy(e => e.Id).FirstOrDefaultAsync();
        if (entity == null)
        {
            entity = new UnitAccessConfig
            {
                UnitAdminUserName = userName,
                AllowedRoutes = routesText,
                AllowedDataEntities = entitiesText,
                Remark = remark,
            };
            _context.UnitAccessConfigs.Add(entity);
        }
        else
        {
            entity.UnitAdminUserName = userName;
            entity.AllowedRoutes = routesText;
            entity.AllowedDataEntities = entitiesText;
            entity.Remark = remark;
        }

        // 白名单勾选的菜单自动为单位管理员账号补齐最低可见档（Viewer）角色：
        // 登录角色裁剪只「裁」不「授」，账号本身缺某菜单角色时白名单勾了也看不到该菜单。
        // 只补缺失菜单、不降级已有档位、不删白名单外角色；账号不存在则跳过。
        if (user != null)
            await EnsureUnitAdminMenuRolesAsync(user, UnitAccessCatalog.GetAllowedMenus(routes));

        return await _context.SaveChangesAsync() > 0;
    }

    /// <summary>为单位管理员账号补白名单菜单中「一个角色都没有」的菜单的最低可见档 Viewer 角色</summary>
    private async Task EnsureUnitAdminMenuRolesAsync(AppUser user, HashSet<string> allowedMenus)
    {
        if (allowedMenus.Count == 0) return;

        var currentRoleNames = await (from ur in _context.UserRoles
                                      join r in _context.Roles on ur.RoleId equals r.Id
                                      where ur.UserId == user.Id
                                      select r.Name).ToListAsync();
        var existingMenus = new HashSet<string>(
            currentRoleNames
                .Select(UnitAccessCatalog.GetMenuPrefixByRole)
                .Where(p => p != null)
                .Select(p => p!),
            StringComparer.OrdinalIgnoreCase);

        var missingViewerRoles = allowedMenus
            .Where(m => !existingMenus.Contains(m))
            .Select(m => m + "Viewer")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (missingViewerRoles.Count == 0) return;

        // 角色表是小表（52 行），内存按大小写不敏感取 RoleId；缺失角色（未建）跳过
        var roleIdByName = (await _context.Roles.ToListAsync())
            .Where(r => !string.IsNullOrWhiteSpace(r.Name))
            .GroupBy(r => r.Name!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

        foreach (var roleName in missingViewerRoles)
        {
            if (!roleIdByName.TryGetValue(roleName, out var roleId)) continue;
            _context.UserRoles.Add(new IdentityUserRole<string>
            {
                UserId = user.Id,
                RoleId = roleId,
            });
        }
    }

    public async Task<UnitAccessConfigSnapshot?> GetSnapshotAsync()
    {
        var entity = await _context.UnitAccessConfigs
            .AsNoTracking()
            .OrderBy(e => e.Id)
            .FirstOrDefaultAsync();
        if (entity == null) return null;

        var routes = SplitList(entity.AllowedRoutes)
            .Select(UnitAccessCatalog.NormalizePath)
            .Where(UnitAccessCatalog.IsUnitConfigurableLeaf)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new UnitAccessConfigSnapshot
        {
            UnitAdminUserName = entity.UnitAdminUserName,
            AllowedRoutes = routes,
            AllowedDataEntities = SplitList(entity.AllowedDataEntities),
            AllowedMenus = UnitAccessCatalog.GetAllowedMenus(routes),
        };
    }

    public async Task<UnitAccessResolveResult> ResolveRolesAsync(IEnumerable<string> roles)
    {
        var list = (roles ?? Enumerable.Empty<string>())
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .ToList();

        // 超级管理员不受单位白名单限制
        if (list.Any(r => string.Equals(r, Roles.Admin, StringComparison.OrdinalIgnoreCase)))
            return new UnitAccessResolveResult { Roles = list, UnitRoutes = null };

        var snapshot = await GetSnapshotAsync();
        if (snapshot is null || snapshot.AllowedRoutes.Count == 0)
            return new UnitAccessResolveResult { Roles = list, UnitRoutes = null };

        // 仅保留菜单在白名单内的角色（非菜单角色原样保留）
        var filtered = new List<string>();
        foreach (var role in list)
        {
            var prefix = UnitAccessCatalog.GetMenuPrefixByRole(role);
            if (prefix is null || snapshot.AllowedMenus.Contains(prefix))
                filtered.Add(role);
        }

        return new UnitAccessResolveResult
        {
            Roles = filtered,
            UnitRoutes = string.Join(",", snapshot.AllowedRoutes),
        };
    }

    private static List<string> SplitList(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new List<string>();
        return text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }
}
