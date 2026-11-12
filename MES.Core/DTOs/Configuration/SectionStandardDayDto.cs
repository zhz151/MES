namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 工段标准天数（「周期-工段天数」页）。
/// 行集来自「结构-工段」中已启用的工段（LEFT JOIN 标准天数表），
/// 未配置天数的工段 Id=0、StandardDays=0，保存时按 SectionKey 新增。
/// </summary>
public class SectionStandardDayDto
{
    /// <summary>标准天数行 Id（0 = 该工段尚未配置天数）</summary>
    public int Id { get; set; }

    /// <summary>工段稳定 Key（来自「结构-工段」，不可在此修改）</summary>
    public string SectionKey { get; set; } = string.Empty;

    /// <summary>工段名称（来自「结构-工段」，只读）</summary>
    public string SectionName { get; set; } = string.Empty;

    /// <summary>显示顺序（来自「结构-工段」，只读）</summary>
    public int DisplayOrder { get; set; }

    /// <summary>标准生产天数（工量/工艺周期累加基准）</summary>
    public double StandardDays { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
