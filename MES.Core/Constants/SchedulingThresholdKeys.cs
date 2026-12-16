namespace MES.Core.Constants;

/// <summary>
/// 排程阈值配置键（ConfigParameter 类目 SchedulingThreshold，2026-12-16 新增）。
/// </summary>
public static class SchedulingThresholdKeys
{
    public const string Category = "SchedulingThreshold";

    /// <summary>冷轧排程「近期」窗口(天)：PositionDiff ≤ 该值视为近期（原硬编码 6 天）</summary>
    public const string ColdRollNearDaysKey = "ColdRollNearDays";
    public const decimal ColdRollNearDaysDefault = 6m;

    /// <summary>解析近期窗口天数：非正回退默认 6，上限 365</summary>
    public static int ResolveColdRollNearDays(decimal? configured)
        => configured is > 0 ? (int)System.Math.Clamp(configured.Value, 1m, 365m) : (int)ColdRollNearDaysDefault;
}
