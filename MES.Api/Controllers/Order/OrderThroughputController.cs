using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Order;
using MES.Core.Interfaces.Order;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Order;

/// <summary>
/// 生产投料产出（报表总览「业务总况」卡：按订单完成月聚合的投料 / 产出，口径对齐订单进度树简化版）
/// </summary>
[ApiController]
[Route("api/order/throughput-summary")]
[Authorize]
public class OrderThroughputController : ControllerBase
{
    private readonly IOrderThroughputQueryService _service;

    public OrderThroughputController(IOrderThroughputQueryService service)
    {
        _service = service;
    }

    /// <summary>
    /// 获取生产投料产出。日期区间 dateFrom / dateTo（yyyy-MM-dd）任一端有值即按
    /// 「订单真实完成日落入区间」取数并**聚合为单行**（行首列 = 所选范围文本），
    /// 两端皆空回落默认「最近 12 个月（含当月）」并按完成月分行。
    /// </summary>
    [HttpGet]
    [Authorize(Roles = Roles.Policies.OrderView)]
    public async Task<ActionResult<ApiResponse<OrderThroughputSummaryDto>>> GetSummary(
        [FromQuery] DateTime? dateFrom = null,
        [FromQuery] DateTime? dateTo = null)
    {
        var result = await _service.GetMonthlySummaryAsync(dateFrom, dateTo);
        return Ok(ApiResponse<OrderThroughputSummaryDto>.Ok(result));
    }

    /// <summary>
    /// 「工单数」单元格下钻明细：该行口径内的订单清单（订单头 + 投料产出六项量 + 四比率 + 工单级明细）。
    /// 默认模式传 month（yyyy-MM，为空则返回空列表）；日期区间模式传 dateFrom / dateTo（任一端有值即生效，
    /// 此时忽略 month、返回区间内全部订单）。与月度行同口径，故卡片合计恒等于报表行对应列。
    /// </summary>
    [HttpGet("orders")]
    [Authorize(Roles = Roles.Policies.OrderView)]
    public async Task<ActionResult<ApiResponse<List<OrderThroughputOrderDto>>>> GetOrderDetails(
        [FromQuery] string? month = null,
        [FromQuery] DateTime? dateFrom = null,
        [FromQuery] DateTime? dateTo = null)
    {
        var result = await _service.GetOrderDetailsAsync(month, dateFrom, dateTo);
        return Ok(ApiResponse<List<OrderThroughputOrderDto>>.Ok(result));
    }
}
