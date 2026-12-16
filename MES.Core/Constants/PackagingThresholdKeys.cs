namespace MES.Core.Constants;

/// <summary>
/// 包装入库阈值配置键（ConfigParameter 类目 PackagingThreshold）。
/// 2026-12-16 起：包装入库重量容差由硬编码改为配置驱动（默认 0.05kg，与原硬编码一致）。
/// </summary>
public static class PackagingThresholdKeys
{
    public const string Category = "PackagingThreshold";

    /// <summary>包装入库重量比较容差(kg)：入库容量校验与候选查询「已入完」判定共用</summary>
    public const string WeightToleranceKey = "WeightTolerance";
    public const decimal WeightToleranceDefault = 0.05m;

    /// <summary>解析重量容差：非正回退默认 0.05，上限 1000kg</summary>
    public static decimal ResolveWeightTolerance(decimal? configured)
        => configured is > 0 ? System.Math.Clamp(configured.Value, 0.001m, 1000m) : WeightToleranceDefault;
}
