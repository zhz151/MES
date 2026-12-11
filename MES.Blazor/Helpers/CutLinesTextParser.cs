using MES.Core.Constants;
using MES.Core.DTOs.Batch;

namespace MES.Blazor.Helpers;

/// <summary>
/// 「定尺明细」文本解析：`长度×支数`，多条用「、，,;；」分隔；预成切条目后缀 `(预)`。
/// 仅「定尺」工段可填写；长度须 &gt; 0、切后支数须 &gt; 0，同一批长度不可重复。
/// 供生产记录批量录入页与扫码报工页共用。
/// </summary>
public static class CutLinesTextParser
{
    public static bool TryParse(string? text, string sectionName,
        out List<SaveProductionRecordCutLineRequest> lines, out string error)
    {
        lines = new List<SaveProductionRecordCutLineRequest>();
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(text)) return true;

        if (sectionName != SectionKeys.CutToLength)
        {
            error = "只有「定尺」工段可以填写定尺明细";
            return false;
        }

        var segments = text.Split(new[] { '、', '，', ',', ';', '；' }, StringSplitOptions.RemoveEmptyEntries);
        var lengths = new HashSet<decimal>();
        foreach (var raw in segments)
        {
            var seg = raw.Trim();
            if (seg.Length == 0) continue;

            var isPreCut = false;
            if (seg.EndsWith("(预)") || seg.EndsWith("（预）"))
            {
                isPreCut = true;
                seg = seg[..^3].Trim();
            }

            var parts = seg.Split(new[] { '×', 'x', 'X', '*' }, StringSplitOptions.TrimEntries);
            if (parts.Length != 2)
            {
                error = $"定尺明细「{raw}」格式无效，应为「长度×支数」";
                return false;
            }
            if (!decimal.TryParse(parts[0], out var length) || length <= 0)
            {
                error = $"定尺明细「{raw}」的长度无效";
                return false;
            }
            if (!int.TryParse(parts[1], out var qty) || qty <= 0)
            {
                error = $"定尺明细「{raw}」的切后支数必须大于 0";
                return false;
            }
            if (!lengths.Add(length))
            {
                error = $"定尺明细中长度 {length.ToString("G29")} 重复";
                return false;
            }

            lines.Add(new SaveProductionRecordCutLineRequest
            {
                FinishedCutLength = length,
                PostCutQuantity = qty,
                IsPreCut = isPreCut ? true : (bool?)null,
                SortOrder = lines.Count + 1
            });
        }
        return true;
    }

    /// <summary>解析失败时返回空集合（调用方应先用 <see cref="TryParse"/> 做校验）。</summary>
    public static List<SaveProductionRecordCutLineRequest> Parse(string? text, string sectionName)
        => TryParse(text, sectionName, out var lines, out _)
            ? lines
            : new List<SaveProductionRecordCutLineRequest>();
}
