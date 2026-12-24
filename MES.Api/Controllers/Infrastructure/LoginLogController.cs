using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Auth;
using MES.Core.Interfaces.Auth;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Infrastructure;

/// <summary>
/// 登录日志查询（只读；入口在用户管理页「登录日志」弹窗）
/// </summary>
[ApiController]
[Route("api/login-log")]
[Authorize(Roles = Roles.Policies.UserView)]
public class LoginLogController : ControllerBase
{
    private readonly ILoginLogService _loginLogService;

    public LoginLogController(ILoginLogService loginLogService)
    {
        _loginLogService = loginLogService;
    }

    [HttpGet("list")]
    public async Task<ActionResult<ApiResponse<PagedResult<LoginLogDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] bool? success = null,
        [FromQuery] DateTime? dateFrom = null,
        [FromQuery] DateTime? dateTo = null,
        [FromQuery] bool isDescending = true)
    {
        var result = await _loginLogService.GetPagedAsync(pageIndex, pageSize, keyword, success, dateFrom, dateTo, isDescending);
        return Ok(ApiResponse<PagedResult<LoginLogDto>>.Ok(result, "查询成功"));
    }
}
