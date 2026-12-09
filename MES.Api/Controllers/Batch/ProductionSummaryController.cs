using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Batch;
using MES.Core.Interfaces.Batch;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Batch;

/// <summary>
/// 生产量汇总（批次执行上下文）：数据源仅核心表（生产记录 / 委外回收），按「工段 + 生产模式」聚合；
/// 检验项与过程检验/成检数据不入本汇总（由质量上下文「检验记录」卡承接）。
/// 消费者：批次生产记录页、报表总览；计划排程「批次计划」页仍走 api/batch-plan/summary（转发同一实现）。
/// </summary>
[ApiController]
[Route("api/production-summary")]
[Authorize]
public class ProductionSummaryController : ControllerBase
{
    private readonly IProductionSummaryQueryService _service;

    public ProductionSummaryController(IProductionSummaryQueryService service)
    {
        _service = service;
    }

    [HttpGet("recent")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<BatchPlanSummaryRowDto>>>> GetRecent()
    {
        var result = await _service.GetRecentSummaryAsync();
        return Ok(ApiResponse<List<BatchPlanSummaryRowDto>>.Ok(result));
    }

    [HttpGet("monthly")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<BatchPlanMonthlySummaryRowDto>>>> GetMonthly()
    {
        var result = await _service.GetMonthlySummaryAsync();
        return Ok(ApiResponse<List<BatchPlanMonthlySummaryRowDto>>.Ok(result));
    }
}
