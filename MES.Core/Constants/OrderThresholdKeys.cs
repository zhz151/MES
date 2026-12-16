namespace MES.Core.Constants;

/// <summary>
/// 订单阈值配置键（ConfigParameter 类目 OrderThreshold，2026-12-16 新增）。
/// </summary>
public static class OrderThresholdKeys
{
    public const string Category = "OrderThreshold";

    /// <summary>投料产出总况默认统计月数（近 N 个月，原硬编码 12）</summary>
    public const string ThroughputWindowMonthsKey = "ThroughputWindowMonths";
    public const decimal ThroughputWindowMonthsDefault = 12m;

    public static int ResolveThroughputWindowMonths(decimal? configured)
        => configured is > 0 ? (int)System.Math.Clamp(configured.Value, 1m, 120m) : (int)ThroughputWindowMonthsDefault;
}
