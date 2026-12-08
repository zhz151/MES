namespace MES.Core.DTOs.Configuration;

/// <summary>工作日历单日（2026-12-09，逐日维护是否工作日）</summary>
public class WorkCalendarDayDto
{
    public int Id { get; set; }

    /// <summary>日期（仅日期部分有效）</summary>
    public DateTime Date { get; set; }

    /// <summary>是否工作日</summary>
    public bool IsWorkday { get; set; }

    public string? Remark { get; set; }

    public DateTime? UpdatedTime { get; set; }
}

/// <summary>工作日历月度查询结果</summary>
public class WorkCalendarMonthDto
{
    /// <summary>当月逐日（按日期升序，含月初到月末全部自然日）</summary>
    public List<WorkCalendarDayDto> Days { get; set; } = new();

    /// <summary>工作日数</summary>
    public int WorkdayCount { get; set; }

    /// <summary>休息日数</summary>
    public int RestdayCount { get; set; }
}
