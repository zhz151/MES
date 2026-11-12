using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Interfaces.WorkOrder;
using MES.Shared.Constants;

namespace MES.Api.Controllers.WorkOrder;

/// <summary>
/// 待投料量汇总端点（2026-10-15 起：原「原锁计划及执行」列表页连同其 list/print-file/set-pre-execute-flags
/// 三端点已删除 —— 该页从未挂菜单、实际无人使用；本类名因路由与前端 Service 保持沿用）。
/// 现存两端点由 报表总览 Tab3「原料需求」矩阵 与 工单用料页「待投料量汇总」卡 消费。
/// </summary>
[ApiController]
[Route("api/raw-material-lock-plan")]
[Authorize]
public class RawMaterialLockPlanAndExecutionController : ControllerBase
{
    private readonly IRawMaterialLockPlanAndExecutionService _service;

    public RawMaterialLockPlanAndExecutionController(IRawMaterialLockPlanAndExecutionService service)
    {
        _service = service;
    }

    [HttpGet("pending-summary")]
    // 用料计划总览页（WorkOrderView）复用该待投料量汇总卡片，放宽为 排程/工单 双域 OR 策略
    [Authorize(Roles = $"{Roles.Policies.SchedulingView},{Roles.Policies.WorkOrderView}")]
    public async Task<ActionResult<ApiResponse<RawMaterialLockPendingSummaryDto>>> GetPendingSummary(
        [FromQuery] bool splitRows = false)
    {
        var result = await _service.GetPendingSummaryAsync(splitRows);
        return Ok(ApiResponse<RawMaterialLockPendingSummaryDto>.Ok(result));
    }

    [HttpGet("pending-orders")]
    // 与 pending-summary 同策略（能看见矩阵卡片者即可下钻，避免「看得到格子点不开清单」）
    [Authorize(Roles = $"{Roles.Policies.SchedulingView},{Roles.Policies.WorkOrderView}")]
    public async Task<ActionResult<ApiResponse<List<PendingMaterialOrderDto>>>> GetPendingOrders(
        [FromQuery] string remarkKey,
        [FromQuery] string? urgencyKey = null,
        [FromQuery] bool purchaseOnly = false)
    {
        var result = await _service.GetPendingOrderDetailsAsync(remarkKey, urgencyKey ?? string.Empty, purchaseOnly);
        return Ok(ApiResponse<List<PendingMaterialOrderDto>>.Ok(result));
    }
}
