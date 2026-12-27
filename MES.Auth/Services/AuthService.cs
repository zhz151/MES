// 文件路径: MES.Auth/Services/AuthService.cs
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using MES.Data.Entities.Auth;
using MES.Core.DTOs.Auth;
using MES.Core.Helpers;
using MES.Core.Interfaces.Auth;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Data;
using MES.Shared.Constants;
using MES.Shared.Settings;

namespace MES.Auth.Services;

/// <summary>
/// Authentication service implementation
/// </summary>
public class AuthService : IAuthService
{
    private readonly UserManager<AppUser> _userManager;
    private readonly SignInManager<AppUser> _signInManager;
    private readonly IConfiguration _configuration;
    private readonly IJwtService _jwtService;
    private readonly AppDbContext _context;
    private readonly IUnitAccessConfigService _unitAccessConfigService;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        UserManager<AppUser> userManager,
        SignInManager<AppUser> signInManager,
        IConfiguration configuration,
        IJwtService jwtService,
        AppDbContext context,
        IUnitAccessConfigService unitAccessConfigService,
        ILogger<AuthService> logger)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _configuration = configuration;
        _jwtService = jwtService;
        _context = context;
        _unitAccessConfigService = unitAccessConfigService;
        _logger = logger;
    }

    /// <summary>
    /// User login
    /// </summary>
    public async Task<ApiResponse<LoginResponse>> LoginAsync(LoginRequest request, string? ip = null, string? userAgent = null)
    {
        // Parameter validation（标识字段 Email 语义 = 用户名或邮箱）
        if (string.IsNullOrEmpty(request.Email))
        {
            await LogLoginAsync(request.Email, null, false, "用户名/邮箱不能为空", ip, userAgent);
            return ApiResponse<LoginResponse>.Fail("用户名/邮箱不能为空");
        }

        if (string.IsNullOrEmpty(request.Password))
        {
            await LogLoginAsync(request.Email.Trim(), null, false, "密码不能为空", ip, userAgent);
            return ApiResponse<LoginResponse>.Fail("密码不能为空");
        }

        // Find user：先按用户名、再按邮箱匹配（用户名为主标识，存量邮箱用户兼容）
        var identifier = request.Email.Trim();
        var user = await _userManager.FindByNameAsync(identifier);
        user ??= await _userManager.FindByEmailAsync(identifier);
        if (user == null)
        {
            await LogLoginAsync(identifier, null, false, "用户名或密码错误", ip, userAgent);
            return ApiResponse<LoginResponse>.Fail("用户名或密码错误");
        }

        // 登录日志口径：用户名取解析到的登录名 + 姓名；超级管理员不记录登录信息
        var isAdmin = await _userManager.IsInRoleAsync(user, Roles.Admin);
        var resolvedUserName = user.UserName ?? identifier;
        var fullName = user.FullName;

        // Verify password（lockoutOnFailure: true → 连续失败达上限自动锁定账号）
        var result = await _signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            if (!isAdmin)
                await LogLoginAsync(resolvedUserName, user.Id, false, "登录失败次数过多，账号已被锁定，请 15 分钟后再试", ip, userAgent, fullName);
            return ApiResponse<LoginResponse>.Fail("登录失败次数过多，账号已被锁定，请 15 分钟后再试");
        }
        if (!result.Succeeded)
        {
            if (!isAdmin)
                await LogLoginAsync(resolvedUserName, user.Id, false, "用户名或密码错误", ip, userAgent, fullName);
            return ApiResponse<LoginResponse>.Fail("用户名或密码错误");
        }

        // Check user status
        if (!user.IsActive)
        {
            if (!isAdmin)
                await LogLoginAsync(resolvedUserName, user.Id, false, "账号已被停用，请联系管理员", ip, userAgent, fullName);
            return ApiResponse<LoginResponse>.Fail("账号已被停用，请联系管理员");
        }

        // Get user roles
        var roles = await _userManager.GetRolesAsync(user);

        // 单位菜单授权：按单位白名单裁剪角色并写入页面白名单（超级管理员 / 无配置行不裁剪）
        var unitResolve = await _unitAccessConfigService.ResolveRolesAsync(roles);
        var effectiveRoles = unitResolve.Roles;

        // Generate JWT token
        var token = await _jwtService.GenerateTokenAsync(new JwtGenerationRequest
        {
            UserId = user.Id,
            Email = user.Email ?? string.Empty,
            UserName = user.UserName ?? string.Empty,
            FullName = user.FullName,
            Roles = effectiveRoles,
            SecurityStamp = user.SecurityStamp,
            UnitRoutes = unitResolve.UnitRoutes
        });

        // Update last login time（本地时间：用户管理页直接显示，不做时区换算）
        user.LastLoginAt = DateTime.Now;
        await _userManager.UpdateAsync(user);

        // Get JWT settings
        var jwtSettings = _configuration.GetSection("JwtSettings").Get<JwtSettings>();

        // Return login response
        var refreshToken = await GenerateAndStoreRefreshTokenAsync(user.Id);
        if (!isAdmin)
            await LogLoginAsync(resolvedUserName, user.Id, true, null, ip, userAgent, fullName);
        var loginResponse = new LoginResponse
        {
            Token = token,
            RefreshToken = refreshToken.Token,
            Email = user.Email ?? string.Empty,
            UserName = user.UserName ?? string.Empty,
            Roles = effectiveRoles.ToList(),
            Expires = DateTime.UtcNow.AddMinutes(jwtSettings?.ExpireMinutes ?? 480),
            FullName = user.FullName ?? string.Empty
        };

        return ApiResponse<LoginResponse>.Ok(loginResponse);
    }

    /// <summary>
    /// 写入登录审计日志（成功/失败均记）。写入失败仅记警告，不得影响登录流程。
    /// </summary>
    private async Task LogLoginAsync(string? userName, string? userId, bool success, string? failReason, string? ip, string? userAgent, string? fullName = null)
    {
        try
        {
            _context.LoginLogs.Add(new LoginLog
            {
                UserName = TruncateText(userName, 100),
                FullName = TruncateOrNull(fullName, 100),
                UserId = TruncateOrNull(userId, 100),
                Success = success,
                FailReason = TruncateOrNull(failReason, 100),
                Ip = TruncateOrNull(ip, 45),
                UserAgent = TruncateOrNull(UserAgentHelper.Simplify(userAgent), 120)
            });
            await _context.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "写入登录日志失败");
        }
    }

    private static string TruncateText(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static string? TruncateOrNull(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return null;
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    /// <summary>
    /// Generate and store a refresh token
    /// </summary>
    private async Task<RefreshToken> GenerateAndStoreRefreshTokenAsync(string userId)
    {
        // Revoke old tokens for this user
        var oldTokens = await _context.RefreshTokens
            .Where(rt => rt.UserId == userId && !rt.IsRevoked)
            .ToListAsync();
        foreach (var old in oldTokens)
        {
            old.IsRevoked = true;
        }

        // Generate new refresh token
        var refreshToken = new RefreshToken
        {
            Token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)),
            UserId = userId,
            Expires = DateTime.UtcNow.AddDays(7),
            IsRevoked = false
        };

        _context.RefreshTokens.Add(refreshToken);
        await _context.SaveChangesAsync();

        return refreshToken;
    }

    /// <summary>
    /// Refresh token
    /// </summary>
    public async Task<ApiResponse<LoginResponse>> RefreshTokenAsync(string refreshToken)
    {
        // Parameter validation
        if (string.IsNullOrEmpty(refreshToken))
        {
            return ApiResponse<LoginResponse>.Fail("Refresh token cannot be empty");
        }

        // Find the stored refresh token
        var storedToken = await _context.RefreshTokens
            .FirstOrDefaultAsync(rt => rt.Token == refreshToken && !rt.IsRevoked);

        if (storedToken == null)
        {
            return ApiResponse<LoginResponse>.Fail("Invalid refresh token");
        }

        if (storedToken.Expires < DateTime.UtcNow)
        {
            storedToken.IsRevoked = true;
            await _context.SaveChangesAsync();
            return ApiResponse<LoginResponse>.Fail("Refresh token has expired, please login again");
        }

        // Revoke the current refresh token (rotation)
        storedToken.IsRevoked = true;

        // Find user
        var user = await _userManager.FindByIdAsync(storedToken.UserId);
        if (user == null || !user.IsActive)
        {
            await _context.SaveChangesAsync();
            return ApiResponse<LoginResponse>.Fail("User account does not exist or has been disabled");
        }

        // Get user roles
        var roles = await _userManager.GetRolesAsync(user);

        // 单位菜单授权：刷新令牌时同样按最新单位白名单重签
        var unitResolve = await _unitAccessConfigService.ResolveRolesAsync(roles);
        var effectiveRoles = unitResolve.Roles;

        // Generate new access token
        var token = await _jwtService.GenerateTokenAsync(new JwtGenerationRequest
        {
            UserId = user.Id,
            Email = user.Email ?? string.Empty,
            UserName = user.UserName ?? string.Empty,
            FullName = user.FullName,
            Roles = effectiveRoles,
            SecurityStamp = user.SecurityStamp,
            UnitRoutes = unitResolve.UnitRoutes
        });

        // Get JWT settings
        var jwtSettings = _configuration.GetSection("JwtSettings").Get<JwtSettings>();

        // Generate new refresh token
        var newRefreshToken = await GenerateAndStoreRefreshTokenAsync(user.Id);

        var loginResponse = new LoginResponse
        {
            Token = token,
            RefreshToken = newRefreshToken.Token,
            Email = user.Email ?? string.Empty,
            UserName = user.UserName ?? string.Empty,
            Roles = effectiveRoles.ToList(),
            Expires = DateTime.UtcNow.AddMinutes(jwtSettings?.ExpireMinutes ?? 480),
            FullName = user.FullName ?? string.Empty
        };

        return ApiResponse<LoginResponse>.Ok(loginResponse);
    }
}
