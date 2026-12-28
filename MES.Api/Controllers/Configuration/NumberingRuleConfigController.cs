using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Configuration;
using MES.Core.Enums;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Configuration;

/// <summary>
/// 单据编号规则配置（2026-12-21 独立配置表 NumberingRuleConfigs，挂在「系统参数」菜单下）。
/// 每类单据一行（17 条），RuleKey 只读；可改前缀/日期格式/分隔符/流水位数/备注。
/// </summary>
[ApiController]
[Route("api/numbering-rule-config")]
[Authorize]
public class NumberingRuleConfigController : ControllerBase
{
    private readonly INumberingRuleConfigService _service;

    public NumberingRuleConfigController(INumberingRuleConfigService service)
    {
        _service = service;
    }

    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.ConfigurationView)]
    public async Task<ActionResult<ApiResponse<List<NumberingRuleConfigDto>>>> GetAll()
    {
        var result = await _service.GetAllAsync();
        return Ok(ApiResponse<List<NumberingRuleConfigDto>>.Ok(result));
    }

    /// <summary>
    /// 各规则生效编号方式（RuleKey → ReadOnly/Editable）。仅需登录：供订单/批次新建页判断单号能否手工录入。
    /// </summary>
    [HttpGet("edit-modes")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<Dictionary<string, NumberingEditMode>>>> GetEditModes()
    {
        var result = await _service.GetEditModesAsync();
        return Ok(ApiResponse<Dictionary<string, NumberingEditMode>>.Ok(result));
    }

    [HttpPost("save")]
    [Authorize(Roles = Roles.Policies.ConfigurationEdit)]
    public async Task<ActionResult<ApiResponse<NumberingRuleConfigDto>>> Save([FromBody] NumberingRuleConfigSaveRequest request)
    {
        var result = await _service.SaveAsync(request);
        return Ok(ApiResponse<NumberingRuleConfigDto>.Ok(result));
    }
}
