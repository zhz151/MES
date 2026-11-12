namespace MES.Core.Helpers;

/// <summary>
/// 重量值「最多 1 位小数、四舍五入」的单一出口（2026-09-25 全仓统一）。
/// <para>落点三处，共用本 helper 保证口径一致：</para>
/// <list type="number">
///   <item>写入侧：<c>AppDbContext.SaveChangesAsync</c> 对所有 Added/Modified 实体的重量属性统一取整（覆盖全部 Service / 数据工具导入 / 读模型重算路径）。</item>
///   <item>导出侧：<c>DataExportService</c> 写 Excel 前取整。</item>
///   <item>显示侧：前端 <c>DisplayHelper.FormatWeight1</c> 系列。</item>
/// </list>
/// <para>⚠️ 取整会打破「Σ各段 == 叶重」等守恒等式的末位（≤0.05×N），属已知且已确认接受的代价。</para>
/// </summary>
public static class WeightRoundingHelper
{
    /// <summary>重量统一保留的小数位数。</summary>
    public const int Decimals = 1;

    /// <summary>
    /// 重量值四舍五入到 1 位小数（四舍五入＝<see cref="MidpointRounding.AwayFromZero"/>）。
    /// </summary>
    public static decimal Round(decimal value) => Math.Round(value, Decimals, MidpointRounding.AwayFromZero);

    /// <summary>可空重量值四舍五入到 1 位小数，null 原样返回。</summary>
    public static decimal? Round(decimal? value) => value.HasValue ? Round(value.Value) : null;

    /// <summary>
    /// 显式补充的重量列（名称不含 Weight，但语义为重量）。
    /// </summary>
    private static readonly HashSet<string> ExtraWeightProperties = new(StringComparer.Ordinal)
    {
        // 工单执行读模型：各工段待加工重量
        "PendingSectionRoughTube",
        "PendingSectionThreeRoll",
        "PendingSection20Roll",
        "PendingSection30Roll",
        "PendingSection50Roll",
        "PendingSection60Roll",
        "PendingSectionDrawBench",
        "PendingSectionWarehouseFix",

        // 产能/排程的吨位参数（吨/日）
        "DailyOutput",
        "EstimatedDailyOutput",
        "DailyOutputTons",
        "DailyCapacity",
        "DailyFlowTarget",
    };

    /// <summary>
    /// 判定属性是否为「重量」语义：属性名含 Weight（大小写不敏感），或命中显式补充清单。
    /// </summary>
    public static bool IsWeightProperty(string? propertyName)
    {
        if (string.IsNullOrEmpty(propertyName))
            return false;

        if (propertyName.Contains("Weight", StringComparison.OrdinalIgnoreCase))
            return true;

        return ExtraWeightProperties.Contains(propertyName);
    }
}
