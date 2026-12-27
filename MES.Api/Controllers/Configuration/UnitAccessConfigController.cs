using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Configuration;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Configuration;

/// <summary>
/// 单位授权配置（「系统-单位授权」页，2026-12-28，仅超级管理员可访问）。
/// 单行配置：单位管理员账号 / 页面白名单 / 数据工具实体清单。
/// </summary>
[ApiController]
[Route("api/unit-access-config")]
[Authorize]
public class UnitAccessConfigController : ControllerBase
{
    private readonly IUnitAccessConfigService _service;

    public UnitAccessConfigController(IUnitAccessConfigService service)
    {
        _service = service;
    }

    [HttpGet("get")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<ActionResult<ApiResponse<UnitAccessConfigDto>>> Get()
    {
        var result = await _service.GetAsync();
        return Ok(ApiResponse<UnitAccessConfigDto>.Ok(result));
    }

    [HttpPost("save")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<ActionResult<ApiResponse<bool>>> Save([FromBody] UnitAccessConfigDto dto)
    {
        var result = await _service.SaveAsync(dto);
        return Ok(ApiResponse<bool>.Ok(result));
    }
}
