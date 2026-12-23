namespace MES.Core.Constants;

/// <summary>
/// 设备阈值配置键（ConfigParameter 类目 EquipmentThreshold，2026-12-16 新增）。
/// 照片上限（维修记录）、新建设备默认点检/保养周期天数。
/// </summary>
public static class EquipmentThresholdKeys
{
    public const string Category = "EquipmentThreshold";

    /// <summary>维修记录照片张数上限（按记录计数，默认 4）</summary>
    public const string PhotoMaxPerRecordKey = "PhotoMaxPerRecord";
    public const decimal PhotoMaxPerRecordDefault = 4m;

    /// <summary>新建设备默认点检周期(天)，默认 7</summary>
    public const string DefaultInspectionCycleDaysKey = "DefaultInspectionCycleDays";
    public const decimal DefaultInspectionCycleDaysDefault = 7m;

    /// <summary>新建设备默认保养周期(天)，默认 30</summary>
    public const string DefaultMaintCycleDaysKey = "DefaultMaintCycleDays";
    public const decimal DefaultMaintCycleDaysDefault = 30m;

    /// <summary>
    /// 设备轧拉看板「在产活跃窗口」(小时，默认 12)：扫码首检 / 扫码报工最新时间距当前超过该窗口 → 设备空置。
    /// 可依班次时长（8 / 12 / 14 …）调整。
    /// </summary>
    public const string ScanActiveWindowHoursKey = "ScanActiveWindowHours";
    public const decimal ScanActiveWindowHoursDefault = 12m;

    /// <summary>解析照片张数上限：非正回退默认 4，上限 1000</summary>
    public static int ResolvePhotoMaxPerRecord(decimal? configured)
        => configured is > 0 ? (int)System.Math.Clamp(configured.Value, 1m, 1000m) : (int)PhotoMaxPerRecordDefault;

    /// <summary>解析周期天数：非正回退默认值，上限 3650</summary>
    public static int ResolveCycleDays(decimal? configured, decimal defaultValue)
        => configured is > 0 ? (int)System.Math.Clamp(configured.Value, 1m, 3650m) : (int)defaultValue;

    /// <summary>解析活跃窗口小时：非正回退默认 12，上限 168</summary>
    public static int ResolveScanActiveWindowHours(decimal? configured)
        => configured is > 0 ? (int)System.Math.Clamp(configured.Value, 1m, 168m) : (int)ScanActiveWindowHoursDefault;
}
