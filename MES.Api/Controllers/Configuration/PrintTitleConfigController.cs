using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Configuration;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Configuration;

/// <summary>
/// 打印配置（2026-12-20 新增，归属「系统参数」菜单「系统-打印配置」页）。
/// 各细类配置标题 + 统一页脚 / 列表打印约定；保存后即时刷新 PrintTitleResolver 静态快照。
/// </summary>
[ApiController]
[Route("api/print-title-config")]
[Authorize]
public class PrintTitleConfigController : ControllerBase
{
    private readonly IPrintTitleConfigService _service;

    public PrintTitleConfigController(IPrintTitleConfigService service)
    {
        _service = service;
    }

    // 仅需登录：前端 DisplayMapPreloader 启动时对所有已登录用户拉取（同 config-map 端点先例），
    // 否则无 ConfigurationView 权限的用户前端 HTML 报表打印拿不到细类配置标题。
    [HttpGet("get")]
    public async Task<ActionResult<ApiResponse<PrintTitleConfigDto>>> Get()
    {
        var result = await _service.GetAsync();
        return Ok(ApiResponse<PrintTitleConfigDto>.Ok(result));
    }

    [HttpPost("save")]
    [Authorize(Roles = Roles.Policies.ConfigurationEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> Save([FromBody] PrintTitleConfigDto dto)
    {
        var result = await _service.SaveAsync(dto);
        return Ok(ApiResponse<bool>.Ok(result));
    }
}
