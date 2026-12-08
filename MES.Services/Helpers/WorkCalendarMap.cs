using Microsoft.EntityFrameworkCore;
using MES.Data;

namespace MES.Services.Helpers;

/// <summary>
/// 固定时间的两段式分解（2026-12-09 工作日历）：
/// <see cref="WaitDays"/> = 自然日等待（原料到货 / 成品回厂 / 委外要求回收日，日历日直接相加）；
/// <see cref="ProductionDays"/> = 生产日（按工作日历逐日推进）。<see cref="Total"/> = 显示口径（两者直加）。
/// </summary>
public readonly record struct WorkDaysBreakdown(int WaitDays, int ProductionDays)
{
    public int Total => WaitDays + ProductionDays;
}

/// <summary>
/// 工作日历换算器（纯内存，2026-12-09）。
/// 数据源 = WorkCalendarDays 表；窗口内按登记值，窗口外/无记录回落默认规则（周日休息、其余工作）。
/// </summary>
public sealed class WorkCalendarMap
{
    private const int MaxIterations = 200000;

    private readonly HashSet<int> _restDays = new();
    private readonly HashSet<int> _workDays = new();
    private readonly int _minDayNumber = int.MaxValue;
    private readonly int _maxDayNumber = int.MinValue;

    /// <summary>空日历（全部按默认规则：周日休息）</summary>
    public static readonly WorkCalendarMap Empty = new(Array.Empty<(DateTime, bool)>());

    public WorkCalendarMap(IEnumerable<(DateTime Date, bool IsWorkday)> rows)
    {
        foreach (var (date, isWorkday) in rows)
        {
            var dn = DateOnly.FromDateTime(date).DayNumber;
            if (isWorkday) _workDays.Add(dn);
            else _restDays.Add(dn);
            if (dn < _minDayNumber) _minDayNumber = dn;
            if (dn > _maxDayNumber) _maxDayNumber = dn;
        }
    }

    public bool IsWorkday(DateTime date)
    {
        var dn = DateOnly.FromDateTime(date).DayNumber;
        if (dn >= _minDayNumber && dn <= _maxDayNumber)
        {
            if (_workDays.Contains(dn)) return true;
            if (_restDays.Contains(dn)) return false;
        }
        return date.DayOfWeek != DayOfWeek.Sunday;
    }

    /// <summary>从 from 起向后推进 workDays 个工作日（from 本身不计；0 返回 from 当天）</summary>
    public DateTime AddWorkDays(DateTime from, int workDays)
    {
        if (workDays <= 0) return from.Date;
        var d = from.Date;
        var remaining = workDays;
        for (var i = 0; i < MaxIterations && remaining > 0; i++)
        {
            d = d.AddDays(1);
            if (IsWorkday(d)) remaining--;
        }
        return d;
    }

    /// <summary>从 from 起向前回退 workDays 个工作日（from 本身不计；0 返回 from 当天）</summary>
    public DateTime SubtractWorkDays(DateTime from, int workDays)
    {
        if (workDays <= 0) return from.Date;
        var d = from.Date;
        var remaining = workDays;
        for (var i = 0; i < MaxIterations && remaining > 0; i++)
        {
            d = d.AddDays(-1);
            if (IsWorkday(d)) remaining--;
        }
        return d;
    }

    /// <summary>加载整表（窗口外回落默认规则，故一次全量即可覆盖所有换算）</summary>
    public static async Task<WorkCalendarMap> LoadAsync(AppDbContext context, CancellationToken ct = default)
    {
        var rows = await context.WorkCalendarDays
            .AsNoTracking()
            .Select(x => new { x.Date, x.IsWorkday })
            .ToListAsync(ct);
        return new WorkCalendarMap(rows.Select(r => (r.Date, r.IsWorkday)));
    }
}
