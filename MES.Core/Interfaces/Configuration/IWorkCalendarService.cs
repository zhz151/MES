using MES.Core.DTOs.Configuration;

namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 工作日历服务（2026-12-09）—— 逐日维护「是否工作日」，供工期按工作日折算。
/// 表内无记录时回落默认规则：周日休息、其余工作。
/// </summary>
public interface IWorkCalendarService
{
    /// <summary>按月查询（自动确保该月有记录；每项含全部自然日）</summary>
    Task<WorkCalendarMonthDto> GetMonthAsync(string month);

    /// <summary>保存若干日期的工作日状态（按日期 upsert）</summary>
    Task<int> SaveDaysAsync(List<WorkCalendarDayDto> days);

    /// <summary>确保窗口（今日 −6 个月 ~ 今日 +12 个月）内每一天都有记录，缺失按默认规则补齐</summary>
    Task EnsureWindowAsync();
}
