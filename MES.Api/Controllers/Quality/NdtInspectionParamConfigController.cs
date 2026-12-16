using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Quality;
using MES.Core.Interfaces.Quality;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Quality;

/// <summary>
/// 无损检验报告参数默认值配置（涡流 / 超声波各一行）。
/// 新建无损检验报告页右上角「参数配置」弹窗读写；读写均按新建页权限 QualityEdit。
/// </summary>
[ApiController]
[Route("api/ndt-inspection-param-config")]
[Authorize]
public class NdtInspectionParamConfigController : ControllerBase
{
    private readonly INdtInspectionParamConfigService _service;

    public NdtInspectionParamConfigController(INdtInspectionParamConfigService service) => _service = service;

    [HttpGet("get")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse<List<NdtInspectionParamConfigDto>>>> Get()
    {
        var result = await _service.GetAllAsync();
        return Ok(ApiResponse<List<NdtInspectionParamConfigDto>>.Ok(result));
    }

    [HttpPost("save")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> Save([FromBody] List<NdtInspectionParamConfigDto> configs)
    {
        if (configs == null || configs.Count == 0)
            return BadRequest(ApiResponse<bool>.Fail("参数配置不能为空"));
        var result = await _service.SaveAsync(configs);
        return Ok(ApiResponse<bool>.Ok(result, "保存成功"));
    }
}
