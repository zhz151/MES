using MES.Core.Enums;

namespace MES.Core.Helpers;

/// <summary>
/// 工单标识派生 Helper（合项次）
/// <para>合项次：订单项次表达式的压缩写法 —— 升序、去重、连续段用 "~" 压缩、段间用 ","，如 1~3 / 11,14~15 / 2</para>
/// </summary>
public static class WorkOrderIdentityHelper
{
    /// <summary>
    /// 格式化合项次：升序去重后压缩连续段。
    /// 例：{3,1,2} → "1~3"；{11,14,15} → "11,14~15"；{2} → "2"；空集 → ""
    /// </summary>
    public static string FormatCombinedItemNos(IEnumerable<int> sequences)
    {
        var ordered = sequences.Where(s => s > 0).Distinct().OrderBy(s => s).ToList();
        if (ordered.Count == 0) return string.Empty;

        var segments = new List<string>();
        var start = ordered[0];
        var prev = ordered[0];
        for (var i = 1; i < ordered.Count; i++)
        {
            var current = ordered[i];
            if (current == prev + 1)
            {
                prev = current;
                continue;
            }
            segments.Add(FormatSegment(start, prev));
            start = prev = current;
        }
        segments.Add(FormatSegment(start, prev));

        return string.Join(",", segments);
    }

    /// <summary>
    /// 解析合项次为项次列表（升序去重）。无法识别的片段忽略。
    /// </summary>
    public static List<int> ParseCombinedItemNos(string? combinedItemNos)
    {
        var result = new List<int>();
        if (string.IsNullOrWhiteSpace(combinedItemNos)) return result;

        foreach (var segment in combinedItemNos.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = segment.Split('~', StringSplitOptions.TrimEntries);
            if (parts.Length == 1)
            {
                if (int.TryParse(parts[0], out var single) && single > 0) result.Add(single);
                continue;
            }
            if (parts.Length == 2
                && int.TryParse(parts[0], out var from)
                && int.TryParse(parts[1], out var to)
                && from > 0 && to >= from)
            {
                for (var i = from; i <= to; i++) result.Add(i);
            }
        }

        return result.Distinct().OrderBy(x => x).ToList();
    }

    private static string FormatSegment(int start, int end)
        => start == end ? start.ToString() : $"{start}~{end}";
}
