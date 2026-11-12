using System.Globalization;

namespace MES.Core.Helpers;

/// <summary>
/// 生产模式行自动填充计算 —— 批次新建 / 批次编辑两页共用
/// </summary>
/// <remarks>
/// 三项自动建议值（调用方写入后用户可手工改写，不设「手改保护」）：
/// <list type="bullet">
/// <item>内模规 = 制造规格「外径 − 2 × 壁厚」（冷轧工段有值时计算）</item>
/// <item>热处理温度 = 「牌号对照」表建议固溶温度 + 标注 ±10℃（固溶 / 光亮退火有值时计算）</item>
/// <item>热处理保温 = 壁厚 × 2.5，四舍五入取整（分钟）</item>
/// </list>
/// 全部依赖「制造规格」（口径为「外径*壁厚」）；解析失败一律返回 null，调用方按「留空」处理。
/// </remarks>
public static class ProcessGroupAutoFillHelper
{
    /// <summary>制造规格分隔符：半角 * 为主，兼容 × / x / X</summary>
    private static readonly char[] SpecSeparators = { '*', '×', 'x', 'X' };

    /// <summary>保温时间系数（保温 = 壁厚 × 2.5）</summary>
    private const decimal SoakFactor = 2.5m;

    /// <summary>
    /// 解析「外径*壁厚」制造规格；格式不符时返回 false
    /// </summary>
    public static bool TryParseSpecification(string? manufacturingSpec, out decimal outerDiameter, out decimal wallThickness)
    {
        outerDiameter = 0m;
        wallThickness = 0m;
        if (string.IsNullOrWhiteSpace(manufacturingSpec)) return false;

        var parts = manufacturingSpec.Split(SpecSeparators, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;

        return decimal.TryParse(parts[0].Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out outerDiameter)
            && decimal.TryParse(parts[1].Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out wallThickness);
    }

    /// <summary>
    /// 内模规 = 外径 − 2 × 壁厚；制造规格为空或格式不符时返回 null
    /// </summary>
    public static string? BuildInnerDieSpec(string? manufacturingSpec)
    {
        if (!TryParseSpecification(manufacturingSpec, out var outerDiameter, out var wallThickness)) return null;
        return FormatOneDecimal(outerDiameter - 2m * wallThickness);
    }

    /// <summary>
    /// 热处理保温 = 壁厚 × 2.5，四舍五入取整（分钟）；制造规格为空或格式不符时返回 null
    /// </summary>
    public static string? BuildHeatTreatmentSoak(string? manufacturingSpec)
    {
        if (!TryParseSpecification(manufacturingSpec, out _, out var wallThickness)) return null;
        var minutes = decimal.Round(wallThickness * SoakFactor, 0, MidpointRounding.AwayFromZero);
        return minutes.ToString("0", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 热处理温度 = 建议固溶温度 + 标注 ±10℃（如 925 → "925±10℃"）；无建议值时返回 null
    /// </summary>
    public static string? BuildHeatTreatmentTemp(decimal? suggestedSolutionTemp)
    {
        if (suggestedSolutionTemp is null) return null;
        return $"{FormatOneDecimal(suggestedSolutionTemp.Value)}±10℃";
    }

    /// <summary>最多保留 1 位小数（AwayFromZero），尾零去除</summary>
    private static string FormatOneDecimal(decimal value)
        => decimal.Round(value, 1, MidpointRounding.AwayFromZero).ToString("0.#", CultureInfo.InvariantCulture);
}
