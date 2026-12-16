namespace MES.Core.Constants;

/// <summary>
/// 班次时间窗配置键（ConfigParameter 类目 ShiftThreshold，2026-12-16 新增）。
/// 白班 [DayShiftStartHour, MiddleShiftStartHour) / 中班 [MiddleShiftStartHour, 24) / 夜班 [0, DayShiftStartHour)。
/// </summary>
public static class ShiftThresholdKeys
{
    public const string Category = "ShiftThreshold";

    /// <summary>白班开始时刻(0~23 时)，默认 6</summary>
    public const string DayShiftStartHourKey = "DayShiftStartHour";
    public const decimal DayShiftStartHourDefault = 6m;

    /// <summary>中班开始时刻(0~23 时)，默认 18</summary>
    public const string MiddleShiftStartHourKey = "MiddleShiftStartHour";
    public const decimal MiddleShiftStartHourDefault = 18m;

    public static int ResolveHour(decimal? configured, decimal defaultValue)
        => configured is >= 0 and <= 23 ? (int)configured.Value : (int)defaultValue;
}
