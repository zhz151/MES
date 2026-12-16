namespace MES.Core.Constants;

/// <summary>
/// 通知去重阈值配置键（ConfigParameter 类目 NotificationThreshold，2026-12-16 新增）。
/// </summary>
public static class NotificationThresholdKeys
{
    public const string Category = "NotificationThreshold";

    /// <summary>工单变更通知去重窗口(小时)：同一工单该窗口内不重复通知（原硬编码 24 小时）</summary>
    public const string WorkOrderChangedDedupeHoursKey = "WorkOrderChangedDedupeHours";
    public const decimal WorkOrderChangedDedupeHoursDefault = 24m;

    /// <summary>订单变更通知去重窗口(分钟)：同一订单该窗口内不重复通知（原硬编码 5 分钟）</summary>
    public const string OrderChangedDedupeMinutesKey = "OrderChangedDedupeMinutes";
    public const decimal OrderChangedDedupeMinutesDefault = 5m;

    public static int ResolveHours(decimal? configured)
        => configured is > 0 ? (int)System.Math.Clamp(configured.Value, 1m, 8760m) : (int)WorkOrderChangedDedupeHoursDefault;

    public static int ResolveMinutes(decimal? configured)
        => configured is > 0 ? (int)System.Math.Clamp(configured.Value, 1m, 525600m) : (int)OrderChangedDedupeMinutesDefault;
}
