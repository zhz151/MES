// 文件路径: MES.Api/Controllers/AuthController.cs
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Interfaces.Auth;
using MES.Core.Models;
using MES.Core.DTOs.Auth;

namespace MES.Api.Controllers.Infrastructure;

[ApiController]
[Route("api/auth")]
[Authorize]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;

    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> Login([FromBody] LoginRequest loginRequest)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<LoginResponse>.Fail("请求参数无效"));

        // 登录审计：取真实客户端 IP（UseForwardedHeaders 之后即 nginx 转发的真实来源）与 User-Agent
        var ipAddress = HttpContext?.Connection?.RemoteIpAddress;
        if (ipAddress != null && ipAddress.IsIPv4MappedToIPv6)
            ipAddress = ipAddress.MapToIPv4();
        var ip = ipAddress?.ToString();

        var userAgentHeader = HttpContext?.Request?.Headers["User-Agent"];
        var userAgent = string.IsNullOrWhiteSpace(userAgentHeader.ToString()) ? null : userAgentHeader.ToString();

        var result = await _authService.LoginAsync(loginRequest, ip, userAgent);
        return Ok(result);
    }

    [AllowAnonymous]
    [HttpPost("refresh-token")]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> RefreshToken([FromBody] RefreshTokenRequest refreshTokenRequest)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<LoginResponse>.Fail("请求参数无效"));
        var result = await _authService.RefreshTokenAsync(refreshTokenRequest.RefreshToken);
        return Ok(result);
    }
}
