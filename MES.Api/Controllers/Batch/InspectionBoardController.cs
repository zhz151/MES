using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Batch;
using MES.Core.Interfaces.Batch;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Batch;

/// <summary>
/// 成检看板只读查询控制器（批次执行上下文）。
/// 2026-11-04：数据源 100% 核心表，供报表总览等非计划上下文消费，删除计划排程不影响本端点。
/// </summary>
[ApiController]
[Route("api/inspection-board")]
[Authorize]
public class InspectionBoardController : ControllerBase
{
    private readonly IInspectionBoardQueryService _service;

    public InspectionBoardController(IInspectionBoardQueryService service)
    {
        _service = service;
    }

    /// <summary>看板行（待检验 / 检验中 / 完成检验待入库）</summary>
    [HttpGet("kanban")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<FinalInspectionPlanDto>>>> GetKanban()
    {
        var result = await _service.GetKanbanAsync();
        return Ok(ApiResponse<List<FinalInspectionPlanDto>>.Ok(result));
    }
}
