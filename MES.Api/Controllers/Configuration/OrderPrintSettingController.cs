using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Core.DTOs.Configuration;
using MES.Core.Interfaces.Configuration;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Configuration;

/// <summary>
/// 订单上下文打印配置控制器：销售订单/技术要求「打印设置」对话框全量加载/批量保存（全局共享）。
/// </summary>
[ApiController]
[Route(ApiEndpoints.OrderPrintSetting)]
[Authorize]
public class OrderPrintSettingController : ControllerBase
{
    private readonly IOrderPrintSettingService _service;

    public OrderPrintSettingController(IOrderPrintSettingService service)
    {
        _service = service;
    }

    /// <summary>全量配置（「打印设置」对话框加载），按 Key 升序</summary>
    [HttpGet("all")]
    [Authorize(Roles = Roles.Policies.OrderView)]
    public async Task<ActionResult<ApiResponse<List<OrderPrintSettingDto>>>> GetAll()
    {
        var result = await _service.GetAllAsync();
        return Ok(ApiResponse<List<OrderPrintSettingDto>>.Ok(result));
    }

    /// <summary>批量新增/更新（锚点 Key），返回写入行数</summary>
    [HttpPost("save-all")]
    [Authorize(Roles = Roles.Policies.OrderEdit)]
    public async Task<ActionResult<ApiResponse<int>>> SaveAll([FromBody] List<OrderPrintSettingDto> items)
    {
        var result = await _service.SaveAllAsync(items);
        return Ok(ApiResponse<int>.Ok(result));
    }
}
