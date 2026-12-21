using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Core.DTOs.Scheduling;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Interfaces.Scheduling;
using MES.Shared.Constants;
using System.Text.Json;

namespace MES.Api.Controllers.Scheduling;

[ApiController]
[Route("api/workorder-schedule")]
[Authorize]
public class WorkOrderScheduleController : ControllerBase
{
    private readonly IWorkOrderScheduleService _service;

    public WorkOrderScheduleController(IWorkOrderScheduleService service)
    {
        _service = service;
    }

    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<ActionResult<ApiResponse<PagedResult<WorkOrderScheduleDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        QueryParams query = new() { PageIndex = pageIndex, PageSize = pageSize, Keyword = keyword, SortBy = string.IsNullOrEmpty(sortBy) ? "WorkOrderNo" : sortBy, IsDescending = isDescending };
        if (!string.IsNullOrEmpty(filters))
            query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        var result = await _service.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<WorkOrderScheduleDto>>.Ok(result));
    }

    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _service.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result));
    }

    /// <summary>产检急单（工单排程页卡片 + 产检急单看板共用，仅需登录）</summary>
    [HttpGet("urgent-inspection-board")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<UrgentInspectionOrderDto>>>> GetUrgentInspectionOrders()
    {
        var result = await _service.GetUrgentInspectionOrdersAsync();
        return Ok(ApiResponse<List<UrgentInspectionOrderDto>>.Ok(result));
    }

    [HttpPost("save-plan")]
    [Authorize(Roles = Roles.Policies.SchedulingEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> SavePlan([FromBody] SaveWorkOrderPlanRequest request)
    {
        var result = await _service.SavePlanAsync(request);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    [HttpPost("plan-all")]
    [Authorize(Roles = Roles.Policies.SchedulingEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> PlanAll([FromBody] QueryParams query)
    {
        var result = await _service.PlanScheduleAllAsync(query);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    [HttpPost("plan-adjustment-keep")]
    [Authorize(Roles = Roles.Policies.SchedulingEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> PlanAdjustmentKeep([FromBody] QueryParams query)
    {
        var result = await _service.PlanScheduleKeepAdjustmentAsync(query);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    [HttpPost("print-file")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<IActionResult> PrintFile([FromBody] WorkOrderSchedulePrintRequest request)
    {
        var pdfBytes = await _service.PrintFileAsync(request.Title, request.Items, request.Columns);
        return File(pdfBytes, "application/pdf", "工单计划.pdf");
    }
}
