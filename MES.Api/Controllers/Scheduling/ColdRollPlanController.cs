using MES.Core.DTOs.Order;
using MES.Core.DTOs.Scheduling;
using MES.Core.Interfaces.Scheduling;
using MES.Core.Models;
using MES.Shared.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MES.Api.Controllers.Scheduling;

/// <summary>
/// 冷轧计划看板 — 按规格维度聚合生产批次的时间桶重量分布
/// </summary>
[ApiController]
[Route("api/cold-roll-plan")]
[Authorize]
public class ColdRollPlanController : ControllerBase
{
    private readonly IColdRollPlanService _coldRollPlanService;

    public ColdRollPlanController(IColdRollPlanService coldRollPlanService)
    {
        _coldRollPlanService = coldRollPlanService;
    }

    /// <summary>
    /// 获取冷轧计划看板数据
    /// </summary>
    [HttpGet("plan")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<IActionResult> GetPlan([FromQuery] string? sectionFilter)
    {
        var data = await _coldRollPlanService.GetPlanAsync(sectionFilter);
        return Ok(ApiResponse<List<ColdRollPlanRowDto>>.Ok(data));
    }

    /// <summary>
    /// 获取冷轧排程汇总（分档与主列表统一：在轧/待轧 各分 总量/优先急/顺位急/待料急/余量）
    /// </summary>
    [HttpGet("summary")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<IActionResult> GetScheduleSummary([FromQuery] string? sectionFilter, [FromQuery] int? maxDiff)
    {
        var data = await _coldRollPlanService.GetScheduleSummaryAsync(sectionFilter, maxDiff);
        return Ok(ApiResponse<List<ColdRollPlanSummaryDto>>.Ok(data));
    }

    /// <summary>
    /// 获取冷轧排程排机估算（按轧机类型聚合：冷轧5060/冷轧2030/冷轧三辊/冷拔）
    /// </summary>
    [HttpGet("machine-estimate")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<IActionResult> GetMachineEstimate()
    {
        var data = await _coldRollPlanService.GetMachineEstimateAsync();
        return Ok(ApiResponse<List<ColdRollMachineEstimateDto>>.Ok(data));
    }

    /// <summary>
    /// 获取冷轧排程建议（半自动）：机台类型组级 优先急锁定 → 流转保底 → 产能平衡 三步决策
    /// </summary>
    [HttpGet("suggestion")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<IActionResult> GetScheduleSuggestion()
    {
        var data = await _coldRollPlanService.GetScheduleSuggestionAsync();
        return Ok(ApiResponse<List<ColdRollScheduleSuggestionDto>>.Ok(data));
    }

    /// <summary>
    /// 打印冷轧排程列表（打印选中：前端按当前可见列组装 Items，直接返回 PDF 文件）
    /// </summary>
    [HttpPost("print-list-file")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<IActionResult> PrintListFile([FromBody] OrderPrintListRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));
        var pdfBytes = await _coldRollPlanService.PrintColdRollPlanListAsync(request.Title, request.Items, request.Columns);
        return File(pdfBytes, "application/pdf", "冷轧排程.pdf");
    }

}
