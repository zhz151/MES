namespace MES.Core.DTOs.Scheduling;

/// <summary>
/// 生产段落流转量分析 DTO — 按生产段落汇总（3 类配置驱动匹配待在产三维行）
/// </summary>
public class SectionParagraphFlowAnalysisDto
{
    /// <summary>段落配置 Id（SectionParagraphConfig.Id）</summary>
    public int Id { get; set; }

    /// <summary>生产段落（中文段落名）</summary>
    public string ParagraphName { get; set; } = null!;

    /// <summary>展示序号（配置表 DisplayOrder，前端排序键）</summary>
    public int DisplayOrder { get; set; }

    /// <summary>待在产重量（计算值，吨）</summary>
    public decimal? PendingTotal { get; set; }

    /// <summary>待在产批次计数（计算值，与 PendingTotal 同源：生产中 + 待产批次，前端显示为"x批y吨"）</summary>
    public int PendingBatchCount { get; set; }

    /// <summary>日流转设定（可编辑）</summary>
    public decimal? DailyFlowTarget { get; set; }

    /// <summary>可持续天数（计算值）</summary>
    public decimal? SustainableDays { get; set; }

    /// <summary>偏少天数值（可编辑）</summary>
    public decimal? LowerLimitDays { get; set; }

    /// <summary>过多天数值（可编辑）</summary>
    public decimal? UpperLimitDays { get; set; }

    /// <summary>状态判定：偏少/正常/过多（计算值，前端显示名"总况判定"）</summary>
    public string? StatusJudgment { get; set; }
}
