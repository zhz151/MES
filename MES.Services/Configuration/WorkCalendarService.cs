using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Configuration;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Configuration;

namespace MES.Services.Configuration;

/// <summary>
/// 工作日历服务（2026-12-09，归属「生产参数」菜单的「周期-工作日历」页）。
/// 逐日维护「是否工作日」：表内无记录 → 周日休息、其余工作。
/// 保存只写库并立即返回；预计完成日 / 理论截止投料日的重算由控制器投递后台任务
/// （FullProjectDataRefreshJob：WES → OLS → WLS 全量刷新）异步完成，避免阻塞保存请求。
/// </summary>
public class WorkCalendarService : IWorkCalendarService
{
    // 窗口：今日 −6 个月 ~ 今日 +12 个月（双向，覆盖回溯期与前瞻期；超出窗口按默认规则回落）
    private const int WindowMonthsBack = 6;
    private const int WindowMonthsForward = 12;

    private readonly AppDbContext _context;

    public WorkCalendarService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<WorkCalendarMonthDto> GetMonthAsync(string month)
    {
        if (!DateTime.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var monthStart))
            throw new BusinessException("月份格式须为 yyyy-MM");

        var start = DateOnly.FromDateTime(monthStart);
        var end = new DateOnly(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month));

        // 该月自身先补齐（支持翻到窗口外的月份），再确保标准窗口完整
        await EnsureRangeAsync(start, end);
        await EnsureWindowAsync();

        var startDt = start.ToDateTime(TimeOnly.MinValue);
        var endDt = end.ToDateTime(TimeOnly.MinValue);
        var rows = await _context.WorkCalendarDays
            .AsNoTracking()
            .Where(x => x.Date >= startDt && x.Date <= endDt)
            .OrderBy(x => x.Date)
            .ToListAsync();
        var map = rows.ToDictionary(x => DateOnly.FromDateTime(x.Date));

        var days = new List<WorkCalendarDayDto>(end.DayNumber - start.DayNumber + 1);
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            if (map.TryGetValue(d, out var e))
            {
                days.Add(new WorkCalendarDayDto
                {
                    Id = e.Id,
                    Date = e.Date,
                    IsWorkday = e.IsWorkday,
                    Remark = e.Remark,
                    UpdatedTime = e.UpdatedTime.DateTime,
                });
            }
            else
            {
                // 理论不会走到（EnsureRange 已补齐），兜底按默认规则
                days.Add(new WorkCalendarDayDto
                {
                    Date = d.ToDateTime(TimeOnly.MinValue),
                    IsWorkday = d.DayOfWeek != DayOfWeek.Sunday,
                });
            }
        }

        return new WorkCalendarMonthDto
        {
            Days = days,
            WorkdayCount = days.Count(x => x.IsWorkday),
            RestdayCount = days.Count(x => !x.IsWorkday),
        };
    }

    public async Task<int> SaveDaysAsync(List<WorkCalendarDayDto> days)
    {
        if (days == null || days.Count == 0) return 0;

        var normalized = days
            .GroupBy(d => d.Date.Date)
            .Select(g => g.Last())
            .ToList();
        if (normalized.Any(d => d.Date.Year < 2000 || d.Date.Year > 2100))
            throw new BusinessException("日期超出可维护范围（2000~2100 年）");

        var min = normalized.Min(d => d.Date.Date);
        var max = normalized.Max(d => d.Date.Date);
        var existing = await _context.WorkCalendarDays
            .Where(x => x.Date >= min && x.Date <= max)
            .ToListAsync();
        var byDate = existing.ToDictionary(x => x.Date.Date);

        foreach (var d in normalized)
        {
            if (byDate.TryGetValue(d.Date.Date, out var e))
            {
                e.IsWorkday = d.IsWorkday;
                e.Remark = d.Remark;
            }
            else
            {
                _context.WorkCalendarDays.Add(new WorkCalendarDay
                {
                    Date = d.Date.Date,
                    IsWorkday = d.IsWorkday,
                    Remark = d.Remark,
                });
            }
        }

        // 只写库并立即返回；读模型重算由控制器投递后台任务（FullProjectDataRefreshJob）异步完成，
        // 避免 40 秒级全量重算阻塞保存请求（前端表现为「保存没反应」）。
        return await _context.SaveChangesAsync();
    }

    public async Task EnsureWindowAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        await EnsureRangeAsync(today.AddMonths(-WindowMonthsBack), today.AddMonths(WindowMonthsForward));
    }

    /// <summary>补齐 [start, end] 内缺失的自然日（默认规则：周日休息）</summary>
    private async Task EnsureRangeAsync(DateOnly start, DateOnly end)
    {
        var startDt = start.ToDateTime(TimeOnly.MinValue);
        var endDt = end.ToDateTime(TimeOnly.MinValue);

        var existingDates = await _context.WorkCalendarDays
            .AsNoTracking()
            .Where(x => x.Date >= startDt && x.Date <= endDt)
            .Select(x => x.Date)
            .ToListAsync();
        var have = existingDates.Select(d => DateOnly.FromDateTime(d)).ToHashSet();

        var missing = new List<WorkCalendarDay>();
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            if (!have.Contains(d))
            {
                missing.Add(new WorkCalendarDay
                {
                    Date = d.ToDateTime(TimeOnly.MinValue),
                    IsWorkday = d.DayOfWeek != DayOfWeek.Sunday,
                });
            }
        }

        if (missing.Count > 0)
        {
            _context.WorkCalendarDays.AddRange(missing);
            await _context.SaveChangesAsync();
        }
    }
}
