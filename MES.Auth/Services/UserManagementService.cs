using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Auth;
using MES.Core.Interfaces.Auth;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Auth;
using MES.Shared.Constants;

namespace MES.Auth.Services;

public class UserManagementService : IUserManagementService
{
    private readonly UserManager<AppUser> _userManager;
    private readonly AppDbContext _context;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IUnitAccessConfigService _unitAccessConfigService;

    public UserManagementService(
        UserManager<AppUser> userManager,
        AppDbContext context,
        IHttpContextAccessor httpContextAccessor,
        IUnitAccessConfigService unitAccessConfigService)
    {
        _userManager = userManager;
        _context = context;
        _httpContextAccessor = httpContextAccessor;
        _unitAccessConfigService = unitAccessConfigService;
    }

    /// <summary>目标用户名是否为单位管理员账号（单位授权配置中的 UnitAdminUserName）</summary>
    private static bool IsUnitAdminUserName(string? userName, UnitAccessConfigSnapshot? snapshot)
        => snapshot != null
           && !string.IsNullOrWhiteSpace(snapshot.UnitAdminUserName)
           && string.Equals(userName?.Trim(), snapshot.UnitAdminUserName.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 找出指定角色中「所属菜单未在单位白名单内」的角色名（非菜单角色/单位无配置行不拦截）。
    /// </summary>
    private static List<string> FindRolesOutsideUnitWhitelist(IEnumerable<string> roles, UnitAccessConfigSnapshot? snapshot)
    {
        if (snapshot == null) return new List<string>();
        var result = new List<string>();
        foreach (var role in roles)
        {
            var prefix = UnitAccessCatalog.GetMenuPrefixByRole(role);
            if (prefix == null || snapshot.AllowedMenus.Contains(prefix)) continue;
            if (!result.Contains(role, StringComparer.OrdinalIgnoreCase))
                result.Add(role);
        }
        return result;
    }

    /// <summary>当前操作者是否为超级管理员（无 HttpContext 时按非超管处理，fail-closed）</summary>
    private bool IsCurrentUserAdmin()
        => _httpContextAccessor.HttpContext?.User?.IsInRole(Roles.Admin) == true;

    /// <summary>角色集合是否含超管专属/受限角色（系统参数 Configuration*、数据工具写档）</summary>
    private static bool ContainsRestrictedRole(IEnumerable<string> roles)
        => roles.Any(Roles.IsRestrictedRole);

    /// <summary>角色档位等级：None=0 / Viewer=1 / Editor=2 / Full=3</summary>
    private static int GetTierRank(string? tier) => tier?.ToUpperInvariant() switch
    {
        "VIEWER" => 1,
        "EDITOR" => 2,
        "FULL" => 3,
        _ => 0,
    };

    /// <summary>当前操作者自身的角色名清单（取自 JWT 角色 claim）</summary>
    private List<string> GetCurrentUserRoles()
        => _httpContextAccessor.HttpContext?.User?.FindAll(ClaimTypes.Role)
               .Select(c => c.Value)
               .Where(v => !string.IsNullOrWhiteSpace(v))
               .ToList()
           ?? new List<string>();

    /// <summary>按主菜单取角色档位等级（同一菜单多角色取最高；非菜单角色忽略）</summary>
    private static Dictionary<string, int> BuildMenuTierRanks(IEnumerable<string> roles)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in roles)
        {
            var prefix = UnitAccessCatalog.GetMenuPrefixByRole(role);
            if (prefix == null) continue;
            var rank = GetTierRank(role[prefix.Length..]);
            if (!map.TryGetValue(prefix, out var current) || rank > current)
                map[prefix] = rank;
        }
        return map;
    }

    /// <summary>找出分配档位超出当前操作者自身该菜单档位的角色（2026-12-28：单位管理员分配权限最高 = 自身权限）</summary>
    private List<string> FindRolesExceedingCurrentUser(IEnumerable<string> roles)
    {
        var ownRanks = BuildMenuTierRanks(GetCurrentUserRoles());
        var exceeded = new List<string>();
        foreach (var role in roles)
        {
            var prefix = UnitAccessCatalog.GetMenuPrefixByRole(role);
            if (prefix == null) continue;
            var requestedRank = GetTierRank(role[prefix.Length..]);
            var ownRank = ownRanks.TryGetValue(prefix, out var r) ? r : 0;
            if (requestedRank > ownRank && !exceeded.Contains(role, StringComparer.OrdinalIgnoreCase))
                exceeded.Add(role);
        }
        return exceeded;
    }

    /// <summary>
    /// 单位管理员的有效最高权限档位（2026-12-28）：白名单内菜单取「单位管理员账号该菜单档位」，
    /// 账号不存在/未配任何菜单角色时白名单内按全档（3）封顶；白名单外菜单不在字典内（视为 0 档，不可分配）。
    /// 未配置单位授权或白名单为空 → 返回 null = 不封顶。
    /// </summary>
    private async Task<Dictionary<string, int>?> GetUnitAdminCapRanksAsync(UnitAccessConfigSnapshot? snapshot)
    {
        if (snapshot == null || snapshot.AllowedMenus.Count == 0) return null;

        var capRanks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var unitAdminName = snapshot.UnitAdminUserName?.Trim();
        var unitAdmin = string.IsNullOrWhiteSpace(unitAdminName)
            ? null
            : await _userManager.FindByNameAsync(unitAdminName);
        var unitAdminMenuRanks = unitAdmin == null
            ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            : BuildMenuTierRanks(await _userManager.GetRolesAsync(unitAdmin));

        if (unitAdminMenuRanks.Count == 0)
        {
            // 账号不存在或一个菜单角色都没有：白名单内不封顶
            foreach (var menu in snapshot.AllowedMenus)
                capRanks[menu] = 3;
            return capRanks;
        }

        foreach (var menu in snapshot.AllowedMenus)
            capRanks[menu] = unitAdminMenuRanks.TryGetValue(menu, out var rank) ? rank : 0;
        return capRanks;
    }

    /// <summary>找出分配档位超出单位管理员有效档位（capRanks，缺省 0 档）的角色</summary>
    private static List<string> FindRolesExceedingRanks(IEnumerable<string> roles, IReadOnlyDictionary<string, int> capRanks)
    {
        var exceeded = new List<string>();
        foreach (var role in roles)
        {
            var prefix = UnitAccessCatalog.GetMenuPrefixByRole(role);
            if (prefix == null) continue;
            var requestedRank = GetTierRank(role[prefix.Length..]);
            var capRank = capRanks.TryGetValue(prefix, out var r) ? r : 0;
            if (requestedRank > capRank && !exceeded.Contains(role, StringComparer.OrdinalIgnoreCase))
                exceeded.Add(role);
        }
        return exceeded;
    }

    /// <summary>受限角色中文提示（用于报错）</summary>
    private static string DescribeRestrictedRoles(IEnumerable<string> roles)
        => string.Join("、", roles.Where(Roles.IsRestrictedRole).Distinct(StringComparer.OrdinalIgnoreCase));

    /// <summary>除指定用户外，持有某角色且处于启用状态的用户数（末位管理员保护用）</summary>
    private async Task<int> CountOtherActiveUsersInRoleAsync(string excludeUserId, string roleName)
    {
        var role = await _context.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Name == roleName);
        if (role == null) return 0;
        return await (from ur in _context.UserRoles
                      join u in _context.Users on ur.UserId equals u.Id
                      where ur.RoleId == role.Id && u.Id != excludeUserId && u.IsActive
                      select u.Id).CountAsync();
    }

    private static bool HasRole(IEnumerable<string> roles, string role)
        => roles.Any(r => string.Equals(r, role, StringComparison.OrdinalIgnoreCase));

    /// <summary>是否用户管理菜单角色（UserViewer/UserEditor/UserFull；2026-12-28）</summary>
    private static bool IsUserMenuRole(string? role)
        => string.Equals(role, Roles.Menus.UserViewer, StringComparison.OrdinalIgnoreCase)
           || string.Equals(role, Roles.Menus.UserEditor, StringComparison.OrdinalIgnoreCase)
           || string.Equals(role, Roles.Menus.UserFull, StringComparison.OrdinalIgnoreCase);

    public async Task<ApiResponse<PagedResult<UserDto>>> GetPagedAsync(
        int pageIndex, int pageSize,
        string? keyword = null, string? sortBy = null, bool isDescending = false)
    {
        var query = _context.Users.AsQueryable();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            query = query.Where(u => u.UserName!.Contains(kw) || (u.Email ?? "").Contains(kw) || (u.FullName ?? "").Contains(kw) || (u.Remark ?? "").Contains(kw));
        }

        // 甲方管理员（非超管）在用户管理列表中不可见超级管理员账号（过滤在 Count 之前，保证 TotalCount/分页口径一致）
        if (!IsCurrentUserAdmin())
        {
            var adminRoleId = await _context.Roles.AsNoTracking()
                .Where(r => r.Name == Roles.Admin)
                .Select(r => r.Id)
                .FirstOrDefaultAsync();
            if (adminRoleId != null)
            {
                query = query.Where(u => !_context.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == adminRoleId));
            }
        }

        var totalCount = await query.CountAsync();

        // 排序（IdentityUser 无 CreatedTime；默认按用户名升序，与前端默认排序一致）
        sortBy = sortBy?.ToLower() ?? "username";
        query = sortBy switch
        {
            "username" => isDescending ? query.OrderByDescending(u => u.UserName) : query.OrderBy(u => u.UserName),
            "email" => isDescending ? query.OrderByDescending(u => u.Email) : query.OrderBy(u => u.Email),
            "fullname" => isDescending ? query.OrderByDescending(u => u.FullName) : query.OrderBy(u => u.FullName),
            "remark" => isDescending ? query.OrderByDescending(u => u.Remark) : query.OrderBy(u => u.Remark),
            "isactive" => isDescending ? query.OrderByDescending(u => u.IsActive) : query.OrderBy(u => u.IsActive),
            "lastloginat" => isDescending ? query.OrderByDescending(u => u.LastLoginAt) : query.OrderBy(u => u.LastLoginAt),
            _ => isDescending ? query.OrderByDescending(u => u.UserName) : query.OrderBy(u => u.UserName),
        };

        var users = await query
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        // 批量查询本页用户的角色（一次 JOIN 查询，避免逐用户 GetRolesAsync 的 N+1）
        var userIds = users.Select(u => u.Id).ToList();
        var roleRows = userIds.Count == 0
            ? new List<RoleRow>()
            : await (from ur in _context.UserRoles
                     join r in _context.Roles on ur.RoleId equals r.Id
                     where userIds.Contains(ur.UserId)
                     select new RoleRow { UserId = ur.UserId, RoleName = r.Name })
                .ToListAsync();
        var rolesByUser = roleRows
            .Where(x => !string.IsNullOrWhiteSpace(x.RoleName))
            .GroupBy(x => x.UserId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => x.RoleName!).ToList(), StringComparer.Ordinal);

        var dtos = users.Select(user => new UserDto
        {
            Id = user.Id,
            UserName = user.UserName ?? "",
            Email = user.Email ?? "",
            FullName = user.FullName,
            Remark = user.Remark,
            IsActive = user.IsActive,
            Roles = rolesByUser.GetValueOrDefault(user.Id) ?? new List<string>(),
            LastLoginAt = user.LastLoginAt
        }).ToList();

        return ApiResponse<PagedResult<UserDto>>.Ok(new PagedResult<UserDto>
        {
            Items = dtos,
            TotalCount = totalCount,
            PageIndex = pageIndex,
            PageSize = pageSize
        });
    }

    public async Task<ApiResponse<UserDto>> CreateAsync(CreateUserRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.UserName))
            return ApiResponse<UserDto>.Fail("用户名不能为空");
        if (string.IsNullOrWhiteSpace(request.Password))
            return ApiResponse<UserDto>.Fail("密码不能为空");

        // 用户名为主标识（必填唯一）；邮箱选填（若填写则需唯一）
        var userName = request.UserName.Trim();
        var email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        var requestedRoles = (request.Roles ?? new List<string>())
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // 登录标识命名空间校验：登录时先按用户名再按邮箱匹配 → 禁止用户名与已有用户邮箱互相冲突
        var existingByName = await _userManager.FindByNameAsync(userName);
        if (existingByName != null)
            return ApiResponse<UserDto>.Fail("该用户名已被注册");
        var existingByEmail = email == null ? null : await _userManager.FindByEmailAsync(email);
        if (existingByEmail != null)
            return ApiResponse<UserDto>.Fail("该邮箱已被注册");
        if (await _userManager.FindByEmailAsync(userName) != null)
            return ApiResponse<UserDto>.Fail("该用户名与已有用户的邮箱相同，请更换用户名");
        if (email != null && await _userManager.FindByNameAsync(email) != null)
            return ApiResponse<UserDto>.Fail("该邮箱与已有用户的用户名相同，请更换邮箱");

        // 角色存在性校验（先校验再写库，避免创建后分配失败）
        var invalidRoles = await FindInvalidRolesAsync(requestedRoles);
        if (invalidRoles.Count > 0)
            return ApiResponse<UserDto>.Fail($"角色不存在：{string.Join("、", invalidRoles)}");

        var isCurrentUserAdmin = IsCurrentUserAdmin();

        // 超级管理员身份与受限角色（系统参数整组 + 数据工具写档）仅超级管理员可授予
        if (!isCurrentUserAdmin)
        {
            if (HasRole(requestedRoles, Roles.Admin))
                return ApiResponse<UserDto>.Fail("仅超级管理员可创建超级管理员账号");
            if (ContainsRestrictedRole(requestedRoles))
                return ApiResponse<UserDto>.Fail($"仅超级管理员可授予受限角色：{DescribeRestrictedRoles(requestedRoles)}");

            // 单位管理员等非超管：分配的角色档位不得超过自己该菜单的档位（最高权限 = 自身权限）
            var exceededRoles = FindRolesExceedingCurrentUser(requestedRoles);
            if (exceededRoles.Count > 0)
                return ApiResponse<UserDto>.Fail($"不能分配超出自己权限档位的角色：{string.Join("、", exceededRoles)}");
        }

        // 单位授权校验：单位管理员账号不可为超级管理员；非超级管理员分配角色须在单位菜单白名单内；
        // 超级管理员为单位员工分配角色不得超过单位管理员的有效权限档位（2026-12-28）
        var unitSnapshot = await _unitAccessConfigService.GetSnapshotAsync();
        if (HasRole(requestedRoles, Roles.Admin) && IsUnitAdminUserName(userName, unitSnapshot))
            return ApiResponse<UserDto>.Fail("单位管理员账号不可为超级管理员");
        // 用户管理权限仅超级管理员与单位管理员持有：其他账号不可分配用户管理角色（2026-12-28）
        if (!HasRole(requestedRoles, Roles.Admin) && !IsUnitAdminUserName(userName, unitSnapshot))
        {
            var disallowedUserRoles = requestedRoles.Where(IsUserMenuRole).ToList();
            if (disallowedUserRoles.Count > 0)
                return ApiResponse<UserDto>.Fail($"用户管理权限仅限超级管理员与单位管理员，不能分配给其他账号：{string.Join("、", disallowedUserRoles)}");
        }
        if (!isCurrentUserAdmin)
        {
            var outsideRoles = FindRolesOutsideUnitWhitelist(requestedRoles, unitSnapshot);
            if (outsideRoles.Count > 0)
                return ApiResponse<UserDto>.Fail($"以下角色所属菜单未向使用单位开放，不能分配：{string.Join("、", outsideRoles)}");
        }
        else if (!HasRole(requestedRoles, Roles.Admin) && !IsUnitAdminUserName(userName, unitSnapshot))
        {
            var unitCapRanks = await GetUnitAdminCapRanksAsync(unitSnapshot);
            if (unitCapRanks != null)
            {
                var exceededUnitCap = FindRolesExceedingRanks(requestedRoles, unitCapRanks);
                if (exceededUnitCap.Count > 0)
                    return ApiResponse<UserDto>.Fail($"不能分配超出单位管理员权限档位的角色：{string.Join("、", exceededUnitCap)}");
            }
        }

        var user = new AppUser
        {
            UserName = userName,
            Email = email,
            FullName = request.FullName?.Trim(),
            Remark = request.Remark?.Trim(),
            IsActive = true,
            EmailConfirmed = true
        };

        // 调用方已开启事务时（员工档案「建同步建」共用同一 AppDbContext）加入该事务、由调用方统一提交/回滚；
        // 否则在同一连接上重复 BeginTransaction 会抛「The connection is already in a transaction」。
        await using var tx = _context.Database.CurrentTransaction == null
            ? await _context.Database.BeginTransactionAsync()
            : null;

        var result = await _userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            if (tx != null) await tx.RollbackAsync();
            return ApiResponse<UserDto>.Fail(DescribeErrors(result));
        }

        // 分配角色
        if (requestedRoles.Count > 0)
        {
            var roleResult = await _userManager.AddToRolesAsync(user, requestedRoles);
            if (!roleResult.Succeeded)
            {
                if (tx != null) await tx.RollbackAsync();
                return ApiResponse<UserDto>.Fail(DescribeErrors(roleResult));
            }
        }

        if (tx != null) await tx.CommitAsync();

        var dto = new UserDto
        {
            Id = user.Id,
            UserName = user.UserName ?? "",
            Email = user.Email ?? "",
            FullName = user.FullName,
            Remark = user.Remark,
            IsActive = user.IsActive,
            Roles = requestedRoles,
        };
        return ApiResponse<UserDto>.Ok(dto, "创建成功");
    }

    public async Task<ApiResponse<UserDto>> UpdateAsync(string userId, UpdateUserRequest request)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
            return ApiResponse<UserDto>.Fail("用户不存在");

        var requestedRoles = (request.Roles ?? new List<string>())
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // 角色存在性校验（先校验再动数据）
        var invalidRoles = await FindInvalidRolesAsync(requestedRoles);
        if (invalidRoles.Count > 0)
            return ApiResponse<UserDto>.Fail($"角色不存在：{string.Join("、", invalidRoles)}");

        var currentRoles = await _userManager.GetRolesAsync(user);
        var isCurrentUserAdmin = IsCurrentUserAdmin();
        // 仅校验「新授予」的角色档位（目标账号原本已持有更高档位且未变动时允许保存，不阻断改名/停用等普通维护）
        var newlyGrantedRoles = requestedRoles
            .Where(r => !currentRoles.Contains(r, StringComparer.OrdinalIgnoreCase))
            .ToList();

        // 超级管理员身份与受限角色仅超级管理员可操作/授予
        if (!isCurrentUserAdmin)
        {
            if (HasRole(currentRoles, Roles.Admin))
                return ApiResponse<UserDto>.Fail("仅超级管理员可修改超级管理员账号");
            if (ContainsRestrictedRole(currentRoles))
                return ApiResponse<UserDto>.Fail("仅超级管理员可修改持有超级管理员专属权限的账号");
            if (HasRole(requestedRoles, Roles.Admin))
                return ApiResponse<UserDto>.Fail("仅超级管理员可授予超级管理员身份");
            if (ContainsRestrictedRole(requestedRoles))
                return ApiResponse<UserDto>.Fail($"仅超级管理员可授予受限角色：{DescribeRestrictedRoles(requestedRoles)}");

            // 单位管理员等非超管：新授予的角色档位不得超过自己该菜单的档位（最高权限 = 自身权限）
            var exceededRoles = FindRolesExceedingCurrentUser(newlyGrantedRoles);
            if (exceededRoles.Count > 0)
                return ApiResponse<UserDto>.Fail($"不能分配超出自己权限档位的角色：{string.Join("、", exceededRoles)}");
        }

        // 单位授权校验：单位管理员账号不可为超级管理员；非超级管理员分配角色须在单位菜单白名单内；
        // 超级管理员为单位员工分配角色不得超过单位管理员的有效权限档位
        // （单位管理员本人 / 目标已是超管 / 请求含超管 豁免）
        var unitSnapshot = await _unitAccessConfigService.GetSnapshotAsync();
        if (HasRole(requestedRoles, Roles.Admin) && IsUnitAdminUserName(user.UserName, unitSnapshot))
            return ApiResponse<UserDto>.Fail("单位管理员账号不可为超级管理员");
        // 用户管理权限仅超级管理员与单位管理员持有：其他账号不可新授予用户管理角色（2026-12-28）
        if (!IsUnitAdminUserName(user.UserName, unitSnapshot) && !HasRole(requestedRoles, Roles.Admin))
        {
            var disallowedUserRoles = newlyGrantedRoles.Where(IsUserMenuRole).ToList();
            if (disallowedUserRoles.Count > 0)
                return ApiResponse<UserDto>.Fail($"用户管理权限仅限超级管理员与单位管理员，不能分配给其他账号：{string.Join("、", disallowedUserRoles)}");
        }
        if (!isCurrentUserAdmin)
        {
            var outsideRoles = FindRolesOutsideUnitWhitelist(requestedRoles, unitSnapshot);
            if (outsideRoles.Count > 0)
                return ApiResponse<UserDto>.Fail($"以下角色所属菜单未向使用单位开放，不能分配：{string.Join("、", outsideRoles)}");
        }
        else if (!IsUnitAdminUserName(user.UserName, unitSnapshot)
                 && !HasRole(currentRoles, Roles.Admin)
                 && !HasRole(requestedRoles, Roles.Admin))
        {
            var unitCapRanks = await GetUnitAdminCapRanksAsync(unitSnapshot);
            if (unitCapRanks != null)
            {
                var exceededUnitCap = FindRolesExceedingRanks(newlyGrantedRoles, unitCapRanks);
                if (exceededUnitCap.Count > 0)
                    return ApiResponse<UserDto>.Fail($"不能分配超出单位管理员权限档位的角色：{string.Join("、", exceededUnitCap)}");
            }
        }

        // 末位启用管理员保护：不能把最后一个启用的超级管理员 / 用户管理员降级或停用
        var wasActiveAdmin = user.IsActive && HasRole(currentRoles, Roles.Admin);
        var willStayActiveAdmin = request.IsActive && HasRole(requestedRoles, Roles.Admin);
        if (wasActiveAdmin && !willStayActiveAdmin
            && await CountOtherActiveUsersInRoleAsync(user.Id, Roles.Admin) == 0)
            return ApiResponse<UserDto>.Fail("系统必须保留至少一个启用的超级管理员账号");

        var wasActiveUserAdmin = user.IsActive && HasRole(currentRoles, Roles.Menus.UserFull);
        var willStayActiveUserAdmin = request.IsActive && HasRole(requestedRoles, Roles.Menus.UserFull);
        if (wasActiveUserAdmin && !willStayActiveUserAdmin
            && await CountOtherActiveUsersInRoleAsync(user.Id, Roles.Menus.UserFull) == 0)
            return ApiResponse<UserDto>.Fail("系统必须保留至少一个启用的用户管理员账号");

        // 用户信息 + 角色变更放在同一事务：角色更新失败时整体回滚，不留「无角色」用户
        await using var tx = await _context.Database.BeginTransactionAsync();

        user.FullName = request.FullName?.Trim();
        user.Remark = request.Remark?.Trim();
        user.IsActive = request.IsActive;

        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            await tx.RollbackAsync();
            return ApiResponse<UserDto>.Fail(DescribeErrors(updateResult));
        }

        // 更新角色：按差量增删（不先清空再重建）
        var toRemove = currentRoles
            .Where(r => !requestedRoles.Contains(r, StringComparer.OrdinalIgnoreCase))
            .ToList();
        var toAdd = requestedRoles
            .Where(r => !currentRoles.Contains(r, StringComparer.OrdinalIgnoreCase))
            .ToList();

        if (toRemove.Count > 0)
        {
            var removeResult = await _userManager.RemoveFromRolesAsync(user, toRemove);
            if (!removeResult.Succeeded)
            {
                await tx.RollbackAsync();
                return ApiResponse<UserDto>.Fail(DescribeErrors(removeResult));
            }
        }

        if (toAdd.Count > 0)
        {
            var addResult = await _userManager.AddToRolesAsync(user, toAdd);
            if (!addResult.Succeeded)
            {
                await tx.RollbackAsync();
                return ApiResponse<UserDto>.Fail(DescribeErrors(addResult));
            }
        }

        // 停用账号：吊销全部刷新令牌（已签发 JWT 由 OnTokenValidated 实时校验 IsActive 拦截）
        if (!user.IsActive)
            await RevokeRefreshTokensAsync(user.Id, save: false);

        await tx.CommitAsync();

        var dto = new UserDto
        {
            Id = user.Id,
            UserName = user.UserName ?? "",
            Email = user.Email ?? "",
            FullName = user.FullName,
            Remark = user.Remark,
            IsActive = user.IsActive,
            Roles = requestedRoles,
            LastLoginAt = user.LastLoginAt
        };
        return ApiResponse<UserDto>.Ok(dto, "更新成功");
    }

    public async Task<ApiResponse<object>> ResetPasswordAsync(string userId, ResetPasswordRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.NewPassword))
            return ApiResponse<object>.Fail("新密码不能为空");

        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
            return ApiResponse<object>.Fail("用户不存在");

        // 本人改密不受限制（单位管理员账号自带系统参数等受限角色；2026-12-28）
        // JwtService 用短名 "name" 签发用户名，须同时兼容 ClaimTypes.Name 与原始 "name"
        var currentUser = _httpContextAccessor.HttpContext?.User;
        var currentUserName = currentUser?.FindFirst(ClaimTypes.Name)?.Value
            ?? currentUser?.FindFirst("name")?.Value
            ?? currentUser?.Identity?.Name;
        var isSelf = !string.IsNullOrWhiteSpace(currentUserName)
            && string.Equals(user.UserName?.Trim(), currentUserName.Trim(), StringComparison.OrdinalIgnoreCase);

        // 超管/受限角色账号的密码仅超级管理员可重置；非超管不得重置权限档位高于自己的账号（2026-12-28）
        if (!IsCurrentUserAdmin() && !isSelf)
        {
            var targetRoles = await _userManager.GetRolesAsync(user);
            if (HasRole(targetRoles, Roles.Admin) || ContainsRestrictedRole(targetRoles))
                return ApiResponse<object>.Fail("仅超级管理员可重置该账号的密码");

            var ownRanks = BuildMenuTierRanks(GetCurrentUserRoles());
            var exceededRoles = new List<string>();
            foreach (var role in targetRoles)
            {
                var prefix = UnitAccessCatalog.GetMenuPrefixByRole(role);
                if (prefix == null) continue;
                var targetRank = GetTierRank(role[prefix.Length..]);
                var ownRank = ownRanks.TryGetValue(prefix, out var r) ? r : 0;
                if (targetRank > ownRank && !exceededRoles.Contains(role, StringComparer.OrdinalIgnoreCase))
                    exceededRoles.Add(role);
            }
            if (exceededRoles.Count > 0)
                return ApiResponse<object>.Fail($"不能重置权限高于自己的账号的密码：{string.Join("、", exceededRoles)}");
        }

        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        var result = await _userManager.ResetPasswordAsync(user, token, request.NewPassword);
        if (!result.Succeeded)
            return ApiResponse<object>.Fail(DescribeErrors(result));

        // 密码重置后更换安全戳（旧 JWT 由安全戳校验拦截）+ 吊销全部刷新令牌
        await _userManager.UpdateSecurityStampAsync(user);
        await RevokeRefreshTokensAsync(user.Id);

        return ApiResponse<object>.Ok(new object(), "密码重置成功");
    }

    public async Task<ApiResponse<object>> DeleteAsync(string userId)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
            return ApiResponse<object>.Fail("用户不存在");

        // 不允许删除 admin 账号
        var roles = await _userManager.GetRolesAsync(user);
        if (HasRole(roles, Roles.Admin))
            return ApiResponse<object>.Fail("不能删除管理员账号");

        // 超管专属权限账号仅超级管理员可删除；末位启用用户管理员不可删除
        if (!IsCurrentUserAdmin() && ContainsRestrictedRole(roles))
            return ApiResponse<object>.Fail("仅超级管理员可删除持有超级管理员专属权限的账号");
        if (user.IsActive && HasRole(roles, Roles.Menus.UserFull)
            && await CountOtherActiveUsersInRoleAsync(user.Id, Roles.Menus.UserFull) == 0)
            return ApiResponse<object>.Fail("系统必须保留至少一个启用的用户管理员账号");

        var result = await _userManager.DeleteAsync(user);
        if (!result.Succeeded)
            return ApiResponse<object>.Fail(DescribeErrors(result));

        // 清理该用户的刷新令牌（无外键关联，避免残留孤儿行）
        var tokens = await _context.RefreshTokens.Where(rt => rt.UserId == userId).ToListAsync();
        if (tokens.Count > 0)
        {
            _context.RefreshTokens.RemoveRange(tokens);
            await _context.SaveChangesAsync();
        }

        return ApiResponse<object>.Ok(new object(), "删除成功");
    }

    public async Task<string?> FindIdByUserNameAsync(string userName)
    {
        if (string.IsNullOrWhiteSpace(userName)) return null;
        var user = await _userManager.FindByNameAsync(userName.Trim());
        return user?.Id;
    }

    /// <summary>
    /// 员工档案变更时同步其登录账号（用户名 = 工号）：工号变更同名、姓名/启用状态同步。
    /// 关联账号不存在（旧工号无账号 / 账号已被手工改名）时跳过并返回成功。
    /// </summary>
    public async Task<ApiResponse<object>> SyncAccountByEmployeeAsync(
        string oldUserName, string newUserName, string? fullName, bool isActive)
    {
        var oldName = oldUserName?.Trim() ?? string.Empty;
        var newName = newUserName?.Trim() ?? string.Empty;
        if (oldName.Length == 0)
            return ApiResponse<object>.Ok(new object(), "无关联账号，跳过同步");

        var user = await _userManager.FindByNameAsync(oldName);
        if (user == null)
            return ApiResponse<object>.Ok(new object(), "无关联账号，跳过同步");

        // 超管/受限角色账号不由非超管经员工档案变更同步；末位启用管理员不可被停用
        var syncedRoles = await _userManager.GetRolesAsync(user);
        if (!IsCurrentUserAdmin() && (HasRole(syncedRoles, Roles.Admin) || ContainsRestrictedRole(syncedRoles)))
            return ApiResponse<object>.Ok(new object(), "关联账号持有超级管理员专属权限，跳过同步");
        if (!isActive && user.IsActive)
        {
            if (HasRole(syncedRoles, Roles.Admin)
                && await CountOtherActiveUsersInRoleAsync(user.Id, Roles.Admin) == 0)
                return ApiResponse<object>.Ok(new object(), "系统必须保留至少一个启用的超级管理员账号，跳过同步");
            if (HasRole(syncedRoles, Roles.Menus.UserFull)
                && await CountOtherActiveUsersInRoleAsync(user.Id, Roles.Menus.UserFull) == 0)
                return ApiResponse<object>.Ok(new object(), "系统必须保留至少一个启用的用户管理员账号，跳过同步");
        }

        if (!string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
        {
            if (newName.Length == 0)
                return ApiResponse<object>.Fail("工号不能为空，无法同步登录账号用户名");
            var conflict = await _userManager.FindByNameAsync(newName);
            if (conflict != null && !string.Equals(conflict.Id, user.Id, StringComparison.Ordinal))
                return ApiResponse<object>.Fail($"工号 {newName} 已存在登录账号，无法同步用户名");
            user.UserName = newName;
        }

        user.FullName = fullName?.Trim();
        user.IsActive = isActive;

        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded)
            return ApiResponse<object>.Fail(DescribeErrors(result));

        if (!isActive)
            await RevokeRefreshTokensAsync(user.Id);

        return ApiResponse<object>.Ok(new object(), "同步成功");
    }

    /// <summary>吊销指定用户的全部未吊销刷新令牌</summary>
    private async Task RevokeRefreshTokensAsync(string userId, bool save = true)
    {
        var tokens = await _context.RefreshTokens
            .Where(rt => rt.UserId == userId && !rt.IsRevoked)
            .ToListAsync();
        if (tokens.Count == 0) return;
        foreach (var token in tokens)
            token.IsRevoked = true;
        if (save)
            await _context.SaveChangesAsync();
    }

    private sealed class RoleRow
    {
        public string UserId { get; set; } = string.Empty;
        public string? RoleName { get; set; }
    }

    /// <summary>找出请求角色中不存在的角色名</summary>
    private async Task<List<string>> FindInvalidRolesAsync(List<string> roles)
    {
        if (roles.Count == 0) return new List<string>();
        var existingNames = await _context.Roles.AsNoTracking()
            .Select(r => r.Name)
            .ToListAsync();
        var existingSet = existingNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return roles.Where(r => !existingSet.Contains(r)).ToList();
    }

    /// <summary>Identity 错误码 → 中文提示（接口对外提示必须中文）</summary>
    private static string DescribeErrors(IdentityResult result)
        => string.Join("；", result.Errors.Select(e => TranslateIdentityError(e.Code, e.Description)));

    private static string TranslateIdentityError(string code, string fallbackDescription) => code switch
    {
        "PasswordTooShort" => "密码长度至少 6 位",
        "PasswordRequiresDigit" => "密码必须包含数字",
        "PasswordRequiresLower" => "密码必须包含小写字母",
        "PasswordRequiresUpper" => "密码必须包含大写字母",
        "PasswordRequiresNonAlphanumeric" => "密码必须包含特殊字符",
        "PasswordRequiresUniqueChars" => "密码需要更多不重复的字符",
        "DuplicateUserName" => "该用户名已被注册",
        "DuplicateEmail" => "该邮箱已被注册",
        "InvalidUserName" => "用户名包含非法字符",
        "InvalidEmail" => "邮箱格式不正确",
        "InvalidToken" => "重置令牌无效",
        _ => fallbackDescription.Any(c => c >= 0x4E00 && c <= 0x9FFF) ? fallbackDescription : $"操作失败（{code}）"
    };
}
