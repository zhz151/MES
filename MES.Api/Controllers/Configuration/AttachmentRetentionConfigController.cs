using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Configuration;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Configuration;

/// <summary>
/// 附件保留期配置（2026-11-04 自全局参数 AttachmentRetention 类目拆出，归属「系统参数」菜单）。
/// 单行配置：清理开关 / 批大小 / 四类附件保留年数。
/// </summary>
[ApiController]
[Route("api/attachment-retention-config")]
[Authorize]
public class AttachmentRetentionConfigController : ControllerBase
{
    private readonly IAttachmentRetentionConfigService _service;

    public AttachmentRetentionConfigController(IAttachmentRetentionConfigService service)
    {
        _service = service;
    }

    [HttpGet("get")]
    [Authorize(Roles = Roles.Policies.ConfigurationView)]
    public async Task<ActionResult<ApiResponse<AttachmentRetentionConfigDto>>> Get()
    {
        var result = await _service.GetAsync();
        return Ok(ApiResponse<AttachmentRetentionConfigDto>.Ok(result));
    }

    [HttpPost("save")]
    [Authorize(Roles = Roles.Policies.ConfigurationEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> Save([FromBody] AttachmentRetentionConfigDto dto)
    {
        var result = await _service.SaveAsync(dto);
        return Ok(ApiResponse<bool>.Ok(result));
    }
}
