using System.Collections.Generic;
using MES.Core.Constants;
using MES.Core.Enums;

namespace MES.Core.Helpers;

/// <summary>
/// 班次判定工具 — 按时刻自动判定班次，扫码报工端统一使用，无需手工选择。
/// 时间窗由配置表 ShiftThreshold 驱动（DayShiftStartHour 默认 6 / MiddleShiftStartHour 默认 18）：
/// 白班 [6, 18) / 中班 [18, 24) / 夜班 [0, 6)。
/// 后端由 API 启动 + ConfigParameterService 写操作刷新静态快照；前端由 DisplayMapPreloader 预加载注入。
/// </summary>
public static class ShiftHelper
{
    /// <summary>白班开始时刻（0~23 时，默认 6）</summary>
    public static int DayShiftStartHour { get; private set; } = (int)ShiftThresholdKeys.DayShiftStartHourDefault;

    /// <summary>中班开始时刻（0~23 时，默认 18）</summary>
    public static int MiddleShiftStartHour { get; private set; } = (int)ShiftThresholdKeys.MiddleShiftStartHourDefault;

    /// <summary>按配置表映射注入班次时间窗（null / 缺项 / 越界 → 回退默认值）</summary>
    public static void ApplyConfig(IReadOnlyDictionary<string, decimal>? map)
    {
        DayShiftStartHour = ShiftThresholdKeys.ResolveHour(
            map != null && map.TryGetValue(ShiftThresholdKeys.DayShiftStartHourKey, out var d) ? d : null,
            ShiftThresholdKeys.DayShiftStartHourDefault);
        MiddleShiftStartHour = ShiftThresholdKeys.ResolveHour(
            map != null && map.TryGetValue(ShiftThresholdKeys.MiddleShiftStartHourKey, out var m) ? m : null,
            ShiftThresholdKeys.MiddleShiftStartHourDefault);
    }

    /// <summary>
    /// 按时刻判定班次
    /// </summary>
    public static ShiftType GetShiftByTime(DateTime? time = null)
    {
        var hour = (time ?? DateTime.Now).Hour;
        if (hour >= DayShiftStartHour && hour < MiddleShiftStartHour)
            return ShiftType.DayShift;
        return hour >= MiddleShiftStartHour ? ShiftType.MiddleShift : ShiftType.NightShift;
    }
}
