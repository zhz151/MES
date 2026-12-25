using System.Globalization;
using System.Text.RegularExpressions;

namespace MES.Services.Helpers;

/// <summary>
/// 标准牌号化学成分单元格范围解析与判定。
/// 支持形态：纯数字 / ≤x / &lt;x / ≥x / &gt;x（含全角 ＞）/ a~b / k×C% / k×C%~b / k×(C+N)% / k×(C+N)%~b / ＞k×C%。
/// 空、-、remainder 或无法解析的单元格一律跳过（不误判）。
/// </summary>
public static class GradeCompositionParser
{
    public enum CheckOutcome
    {
        Skipped,
        Matched,
        NotMatched
    }

    public sealed class Bounds
    {
        public decimal? Min { get; init; }
        public bool MinInclusive { get; init; } = true;
        public decimal? Max { get; init; }
        public bool MaxInclusive { get; init; } = true;
    }

    private static readonly Regex CarbonFormula = new(
        @"^(\d+(?:\.\d+)?)\s*[×xX*]\s*C\s*%?$", RegexOptions.Compiled);

    private static readonly Regex CarbonNitrogenFormula = new(
        @"^(\d+(?:\.\d+)?)\s*[×xX*]\s*\(\s*C\s*\+\s*N\s*\)\s*%?$", RegexOptions.Compiled);

    /// <summary>
    /// 解析单元格为上下界；空/跳过量/无法解析返回 null
    /// </summary>
    public static Bounds? Parse(string? raw, decimal? carbon, decimal? nitrogen)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        if (s == "-" || s == "—" || s == "–" || s.Equals("remainder", StringComparison.OrdinalIgnoreCase))
            return null;

        var parts = s.Split(new[] { '~', '～' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Length > 2) return null;

        if (parts.Length == 1)
        {
            var (op, expr) = SplitOperator(parts[0]);
            var value = ParseValue(expr, carbon, nitrogen);
            if (!value.HasValue) return null;
            return op switch
            {
                "<=" => new Bounds { Max = value, MaxInclusive = true },
                "<" => new Bounds { Max = value, MaxInclusive = false },
                ">=" => new Bounds { Min = value, MinInclusive = true },
                ">" => new Bounds { Min = value, MinInclusive = false },
                _ => new Bounds { Min = value, MinInclusive = true, Max = value, MaxInclusive = true }
            };
        }

        var (loOp, loExpr) = SplitOperator(parts[0]);
        var (hiOp, hiExpr) = SplitOperator(parts[1]);
        var lo = ParseValue(loExpr, carbon, nitrogen);
        var hi = ParseValue(hiExpr, carbon, nitrogen);
        if (!lo.HasValue || !hi.HasValue) return null;

        return new Bounds
        {
            Min = lo,
            MinInclusive = loOp != ">",
            Max = hi,
            MaxInclusive = hiOp != "<"
        };
    }

    /// <summary>
    /// 判定实测值是否符合单元格要求（实测值缺失/单元格跳过 → Skipped）
    /// </summary>
    public static CheckOutcome CheckValue(string? raw, decimal? actual, decimal? carbon, decimal? nitrogen)
    {
        if (!actual.HasValue) return CheckOutcome.Skipped;

        var bounds = Parse(raw, carbon, nitrogen);
        if (bounds == null) return CheckOutcome.Skipped;

        if (bounds.Min.HasValue)
        {
            if (bounds.MinInclusive ? actual.Value < bounds.Min.Value : actual.Value <= bounds.Min.Value)
                return CheckOutcome.NotMatched;
        }

        if (bounds.Max.HasValue)
        {
            if (bounds.MaxInclusive ? actual.Value > bounds.Max.Value : actual.Value >= bounds.Max.Value)
                return CheckOutcome.NotMatched;
        }

        return CheckOutcome.Matched;
    }

    /// <summary>
    /// 解析下限要求（如 ≥34 / &gt;=34 / 34）；无法解析返回 null
    /// </summary>
    public static decimal? ParseLowerBoundRequirement(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var (op, expr) = SplitOperator(raw);
        if (op is "<" or "<=") return null;
        return ParseValue(expr, null, null);
    }

    /// <summary>
    /// 标准单元格展示文本：公式单元格（k×C% / k×(C+N)%）附计算值，如 "10×C%=0.3"；其余原样返回
    /// </summary>
    public static string FormatStandardText(string? raw, decimal? carbon, decimal? nitrogen)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var s = raw.Trim();
        var parts = s.Split(new[] { '~', '～' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var hasFormula = parts.Any(p => IsFormulaExpr(SplitOperator(p).expr));
        if (!hasFormula) return s;

        var bounds = Parse(s, carbon, nitrogen);
        if (bounds == null) return s;
        return $"{s}={FormatBounds(bounds)}";
    }

    private static bool IsFormulaExpr(string expr)
    {
        var e = expr.Trim();
        return CarbonFormula.IsMatch(e) || CarbonNitrogenFormula.IsMatch(e);
    }

    private static string FormatBounds(Bounds bounds)
    {
        if (bounds.Min.HasValue && bounds.Max.HasValue && bounds.Min.Value == bounds.Max.Value)
            return bounds.Min.Value.ToString("G29", CultureInfo.InvariantCulture);
        if (bounds.Min.HasValue && bounds.Max.HasValue)
            return $"{bounds.Min.Value.ToString("G29", CultureInfo.InvariantCulture)}~{bounds.Max.Value.ToString("G29", CultureInfo.InvariantCulture)}";
        if (bounds.Min.HasValue)
            return $"{(bounds.MinInclusive ? "≥" : ">")}{bounds.Min.Value.ToString("G29", CultureInfo.InvariantCulture)}";
        if (bounds.Max.HasValue)
            return $"{(bounds.MaxInclusive ? "≤" : "<")}{bounds.Max.Value.ToString("G29", CultureInfo.InvariantCulture)}";
        return string.Empty;
    }

    private static (string op, string expr) SplitOperator(string part)
    {
        var p = part.Trim();
        if (p.StartsWith(">=")) return (">=", p[2..].Trim());
        if (p.StartsWith("≥")) return (">=", p[1..].Trim());
        if (p.StartsWith("<=")) return ("<=", p[2..].Trim());
        if (p.StartsWith("≤")) return ("<=", p[1..].Trim());
        if (p.StartsWith("＞")) return (">", p[1..].Trim());
        if (p.StartsWith("＜")) return ("<", p[1..].Trim());
        if (p.StartsWith(">")) return (">", p[1..].Trim());
        if (p.StartsWith("<")) return ("<", p[1..].Trim());
        return ("", p);
    }

    private static decimal? ParseValue(string expr, decimal? carbon, decimal? nitrogen)
    {
        if (string.IsNullOrWhiteSpace(expr)) return null;
        var e = expr.Trim();

        if (decimal.TryParse(e, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var num))
            return num;

        var m = CarbonFormula.Match(e);
        if (m.Success)
        {
            if (!carbon.HasValue) return null;
            return decimal.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * carbon.Value;
        }

        var m2 = CarbonNitrogenFormula.Match(e);
        if (m2.Success)
        {
            if (!carbon.HasValue || !nitrogen.HasValue) return null;
            return decimal.Parse(m2.Groups[1].Value, CultureInfo.InvariantCulture) * (carbon.Value + nitrogen.Value);
        }

        return null;
    }
}
