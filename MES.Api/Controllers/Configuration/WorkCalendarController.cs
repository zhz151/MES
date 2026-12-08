using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Api.Services;
using MES.Core.DTOs.Configuration;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Configuration;

/// <summary>
/// 工作日历（2026-12-09，「生产参数」菜单的「周期-工作日历」页）。
/// 逐日维护「是否工作日」；预计完成日 / 理论截止投料日按此推算（周日休息为默认规则）。
/// </summary>
[ApiController]
[Route("api/work-calendar")]
[Authorize]
public class WorkCalendarController : ControllerBase
{
    private readonly IWorkCalendarService _service;

    public WorkCalendarController(IWorkCalendarService service)
    {
        _service = service;
    }

    /// <summary>按月查询（month 格式 yyyy-MM）</summary>
    [HttpGet("month")]
    [Authorize(Roles = Roles.Policies.ProductionParamView)]
    public async Task<ActionResult<ApiResponse<WorkCalendarMonthDto>>> GetMonth([FromQuery] string month)
    {
        var result = await _service.GetMonthAsync(month);
        return Ok(ApiResponse<WorkCalendarMonthDto>.Ok(result));
    }

    /// <summary>保存若干日期的工作日状态（按日期 upsert）</summary>
    [HttpPost("save")]
    [Authorize(Roles = Roles.Policies.ProductionParamEdit)]
    public async Task<ActionResult<ApiResponse<int>>> Save([FromBody] List<WorkCalendarDayDto> days)
    {
        var result = await _service.SaveDaysAsync(days);

        // 日历变更会改变全部工单的预计完成日 / 理论截止投料日 → 投递后台全量刷新读模型
        // （WES → OLS → WLS，与本项目午/晚兜底任务同一实现）。不在请求线程内同步重算，
        // 避免 40 秒级阻塞使保存请求挂起（前端「保存没反应」），保存结果立即返回。
        if (result > 0)
        {
            try
            {
                BackgroundJob.Enqueue<HangfireJobService>(job => job.FullProjectDataRefreshJob());
            }
            catch
            {
                // 后台投递失败不影响保存结果：日期的兜底全量刷新由 11:55 / 23:55 定时任务保证。
            }
        }

        return Ok(ApiResponse<int>.Ok(result));
    }
}
