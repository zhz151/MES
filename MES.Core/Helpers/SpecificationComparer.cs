using System.Globalization;
using System.Text.RegularExpressions;

namespace MES.Core.Helpers;

/// <summary>
/// 规格文本等价比较：抽取两侧全部数值段逐个按 decimal 比较。
/// 口径（2026-11-25 用户拍板「数值序列比较」）：
/// 1. 全角转半角后再解析；
/// 2. 符号（Φ / × / * / X / 空格 / 逗号等）一律忽略，只看数值序列；
/// 3. 数值段个数不同 → 不等；个数相同且逐个相等 → 相等；
/// 4. 任一侧为空或无任何数值段 → 无法判定，返回 <c>null</c>。
/// 例：<c>Φ108×6</c> 与 <c>108*6</c> 相等；<c>Φ108×6</c> 与 <c>Φ108×5</c> 不等。
/// </summary>
public static class SpecificationComparer
{
    private static readonly Regex NumberPattern = new(@"\d+(?:\.\d+)?", RegexOptions.Compiled);

    /// <summary>
    /// 比较两侧规格文本是否等价。
    /// </summary>
    /// <returns>true = 等价；false = 不等价；null = 任一侧为空或无数值段，无法判定。</returns>
    public static bool? AreEquivalent(string? left, string? right)
    {
        var leftNumbers = ExtractNumbers(left);
        var rightNumbers = ExtractNumbers(right);
        if (leftNumbers == null || rightNumbers == null) return null;
        if (leftNumbers.Count != rightNumbers.Count) return false;

        for (var i = 0; i < leftNumbers.Count; i++)
        {
            if (leftNumbers[i] != rightNumbers[i]) return false;
        }

        return true;
    }

    /// <summary>抽取规格文本中的全部数值段（按出现顺序）。空文本或无数字返回 null。</summary>
    public static List<decimal>? ExtractNumbers(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var normalized = TextWidthHelper.ToHalfWidth(text);
        if (string.IsNullOrWhiteSpace(normalized)) return null;

        var result = new List<decimal>();
        foreach (Match match in NumberPattern.Matches(normalized))
        {
            if (decimal.TryParse(match.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
                result.Add(value);
        }

        return result.Count == 0 ? null : result;
    }
}
