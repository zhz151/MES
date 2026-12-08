namespace MES.Data.Entities.Configuration;

/// <summary>
/// 工作日历（2026-12-09）—— 「周期」域参数，逐日登记「是否工作日」，供预计完成日 / 理论截止投料日按工作日折算。
/// 表内无记录 → 回落默认规则（周日休息、其余工作）；窗口外日期同样回落默认规则。
/// 不用 HasDefaultValue（IsWorkday=false 是真实业务值「休息日」，须走哨兵语义由代码显式赋值）。
/// </summary>
public class WorkCalendarDay : BaseEntity
{
    /// <summary>日期（仅日期部分有效，全表唯一）</summary>
    public DateTime Date { get; set; }

    /// <summary>是否工作日（true=上班、false=休息）</summary>
    public bool IsWorkday { get; set; }

    /// <summary>备注（如「国庆调休」「盘点停工」）</summary>
    public string? Remark { get; set; }
}
