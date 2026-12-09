using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Scheduling;
using MES.Core.Interfaces.Scheduling;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Scheduling;

[ApiController]
[Route("api/batch-plan")]
[Authorize]
public class BatchPlanController : ControllerBase
{
    private readonly IBatchPlanService _service;

    public BatchPlanController(IBatchPlanService service)
    {
        _service = service;
    }

    /// <summary>
    /// 全量批次计划。sectionTab 支持多值（重复查询参数，如 ?sectionTab=a&amp;sectionTab=b）取并集；
    /// 不传或全空 = 全部。
    /// </summary>
    [HttpGet("all")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<ActionResult<ApiResponse<List<BatchPlanDto>>>> GetAll(
        [FromQuery] string[]? sectionTab = null)
    {
        var result = await _service.GetAllByTabsAsync(sectionTab);
        return Ok(ApiResponse<List<BatchPlanDto>>.Ok(result));
    }

    /// <summary>各工段 Tab 的批次数（键 = Tab Key），供前端隐藏无数据的 Tab 按钮。</summary>
    [HttpGet("section-tab-counts")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, int>>>> GetSectionTabCounts()
    {
        var result = await _service.GetSectionTabCountsAsync();
        return Ok(ApiResponse<Dictionary<string, int>>.Ok(result));
    }

    [HttpGet("summary")]
    [Authorize(Roles = Roles.Policies.BatchPlanSummaryView)]
    public async Task<ActionResult<ApiResponse<List<BatchPlanSummaryRowDto>>>> GetSummary()
    {
        var result = await _service.GetSummaryAsync();
        return Ok(ApiResponse<List<BatchPlanSummaryRowDto>>.Ok(result));
    }

    [HttpGet("section-tab-options")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<ActionResult<ApiResponse<List<BatchPlanSectionTabDto>>>> GetSectionTabOptions()
    {
        var result = await _service.GetSectionTabOptionsAsync();
        return Ok(ApiResponse<List<BatchPlanSectionTabDto>>.Ok(result));
    }

    [HttpPost("print-file")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<IActionResult> PrintFile([FromBody] BatchPlanPrintRequest request)
    {
        var pdfBytes = await _service.PrintFileAsync(request.Title, request.Items, request.Columns);
        return File(pdfBytes, "application/pdf", "生产执行计划.pdf");
    }

}
