using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Configuration;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Configuration;

/// <summary>
/// 单位信息（2027-01-01 新增，归属「系统参数」-「系统-单位信息」菜单）。
/// 单行配置：单位名称 + 系统标题（桌面/手机顶栏标题数据源）。
/// </summary>
[ApiController]
[Route("api/system-profile")]
[Authorize]
public class SystemProfileController : ControllerBase
{
    private readonly ISystemProfileService _service;

    public SystemProfileController(ISystemProfileService service)
    {
        _service = service;
    }

    /// <summary>读取单位信息（仅需登录：顶栏全局显示，全部登录用户都需要读取，同 api/print-title-config/get 先例）</summary>
    [HttpGet("get")]
    public async Task<ActionResult<ApiResponse<SystemProfileDto>>> Get()
    {
        var result = await _service.GetAsync();
        return Ok(ApiResponse<SystemProfileDto>.Ok(result));
    }

    [HttpPost("save")]
    [Authorize(Roles = Roles.Policies.ConfigurationEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> Save([FromBody] SystemProfileDto dto)
    {
        var result = await _service.SaveAsync(dto);
        return Ok(ApiResponse<bool>.Ok(result));
    }
}
