using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Core.DTOs.Configuration;
using MES.Core.Interfaces.Configuration;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Configuration;

/// <summary>
/// 订单上下文打印列布局配置控制器：「字段布局」面板全量加载/批量保存（全局共享）。
/// </summary>
[ApiController]
[Route(ApiEndpoints.OrderPrintColumnDefinition)]
[Authorize]
public class OrderPrintColumnDefinitionController : ControllerBase
{
    private readonly IOrderPrintColumnDefinitionService _service;

    public OrderPrintColumnDefinitionController(IOrderPrintColumnDefinitionService service)
    {
        _service = service;
    }

    /// <summary>全量配置（「字段布局」面板加载），按 BlockKey 升序 + ColumnIndex 升序</summary>
    [HttpGet("all")]
    [Authorize(Roles = Roles.Policies.OrderView)]
    public async Task<ActionResult<ApiResponse<List<OrderPrintColumnDefinitionDto>>>> GetAll()
    {
        var result = await _service.GetAllAsync();
        return Ok(ApiResponse<List<OrderPrintColumnDefinitionDto>>.Ok(result));
    }

    /// <summary>批量新增/更新（锚点 BlockKey+FieldKey），返回写入行数</summary>
    [HttpPost("save-all")]
    [Authorize(Roles = Roles.Policies.OrderEdit)]
    public async Task<ActionResult<ApiResponse<int>>> SaveAll([FromBody] List<OrderPrintColumnDefinitionDto> items)
    {
        var result = await _service.SaveAllAsync(items);
        return Ok(ApiResponse<int>.Ok(result));
    }
}
