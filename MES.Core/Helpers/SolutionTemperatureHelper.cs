using System.Globalization;
using System.Text.RegularExpressions;

namespace MES.Core.Helpers;

/// <summary>
/// 建议固溶温度计算 — 取「热处理温度」文本中温度区间的中间值
/// </summary>
/// <remarks>
/// 解析规则（与迁移 AddSuggestedSolutionTempToStandardGradeMapping 的存量回填同口径）：
/// 抽取文本中的全部数字 ——
/// <list type="bullet">
/// <item>恰好 2 个 → 取二者中间值（如 "1020~1100" → 1060）</item>
/// <item>恰好 1 个 → 取该值本身（单点工艺）</item>
/// <item>0 个，或 3 个以上 → 无法确定唯一区间（如「固溶1050~1100，时效800~850」），返回 null</item>
/// </list>
/// 不做任何舍入（守「禁止 Round 截断精度」规范）：两数之和为奇数时保留 .5，如 "1025~1126" → 1075.5。
/// </remarks>
public static class SolutionTemperatureHelper
{
    private static readonly Regex NumberRegex = new(@"\d+(?:\.\d+)?", RegexOptions.Compiled);

    /// <summary>取中间值；无法解析时返回 null</summary>
    public static decimal? GetMidpoint(string? heatTreatment)
        => TryGetMidpoint(heatTreatment, out var midpoint) ? midpoint : null;

    /// <summary>取中间值；无法解析时返回 false</summary>
    public static bool TryGetMidpoint(string? heatTreatment, out decimal midpoint)
    {
        midpoint = 0m;
        if (string.IsNullOrWhiteSpace(heatTreatment)) return false;

        var matches = NumberRegex.Matches(heatTreatment);
        if (matches.Count == 1)
        {
            return decimal.TryParse(matches[0].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out midpoint);
        }

        if (matches.Count != 2) return false;

        if (!decimal.TryParse(matches[0].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var first)) return false;
        if (!decimal.TryParse(matches[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var second)) return false;

        midpoint = (first + second) / 2m;
        return true;
    }
}
