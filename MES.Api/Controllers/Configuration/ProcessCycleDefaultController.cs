using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Core.DTOs.Configuration;
using MES.Core.Interfaces.Configuration;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Configuration;

/// <summary>
/// 周期-默认天数（2026-11-04 自全局参数 DefaultValue 类目拆出，归属「生产参数」菜单）。
/// 单行配置：库存使用默认工艺周期 / 库料改制或无工时兜底工艺周期。
/// </summary>
[ApiController]
[Route("api/process-cycle-default")]
[Authorize]
public class ProcessCycleDefaultController : ControllerBase
{
    private readonly IProcessCycleDefaultService _service;

    public ProcessCycleDefaultController(IProcessCycleDefaultService service)
    {
        _service = service;
    }

    [HttpGet("get")]
    [Authorize(Roles = Roles.Policies.ProductionParamView)]
    public async Task<ActionResult<ApiResponse<ProcessCycleDefaultDto>>> Get()
    {
        var result = await _service.GetAsync();
        return Ok(ApiResponse<ProcessCycleDefaultDto>.Ok(result));
    }

    [HttpPost("save")]
    [Authorize(Roles = Roles.Policies.ProductionParamEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> Save([FromBody] ProcessCycleDefaultDto dto)
    {
        var result = await _service.SaveAsync(dto);
        return Ok(ApiResponse<bool>.Ok(result));
    }
}
