using System.Net;
using System.Text;

namespace MES.Blazor.Helpers;

/// <summary>
/// 核料单打印（纯前端，不落库）。
/// 计划员勾选待用库存批次后打印给仓库，由仓库按「放置框架」翻找实物并反馈；
/// 勾选内容不落库，故不影响满足率、也不进仓库待处理列表。
/// </summary>
public static class InventoryCheckSheetPrintHelper
{
    public static string BuildHtml(
        string title,
        IReadOnlyList<(string Label, string Value)> meta,
        IReadOnlyList<string> headers,
        IReadOnlyList<string[]> rows,
        DateTime printedAt)
    {
        var sb = new StringBuilder();

        sb.Append("<style>@page{margin:10mm 8mm 10mm 8mm;}</style>");

        sb.Append("<div style=\"font-family:'Microsoft YaHei',Arial,sans-serif;color:#000;padding:4px 6px;\">");
        sb.Append($"<div style=\"font-size:18pt;font-weight:700;text-align:center;margin-bottom:2px;\">{Escape(PrintTitleDisplayHelper.Resolve(title))}</div>");
        var footerText = PrintFooterDisplayHelper.BuildText(printedAt);
        if (!string.IsNullOrWhiteSpace(footerText))
            sb.Append($"<div style=\"text-align:right;font-size:9pt;margin-bottom:4px;\">{Escape(footerText)}</div>");

        // 单头信息（每行 3 项，便于仓库一眼看清是哪张工单、什么料）
        sb.Append("<table style=\"width:100%;border-collapse:collapse;font-size:10pt;margin-bottom:6px;\">");
        for (var i = 0; i < meta.Count; i += 3)
        {
            sb.Append("<tr>");
            for (var j = i; j < Math.Min(i + 3, meta.Count); j++)
                sb.Append($"<td style=\"border:none;padding:2px 6px;\"><b>{Escape(meta[j].Label)}：</b>{Escape(meta[j].Value)}</td>");
            sb.Append("</tr>");
        }
        sb.Append("</table>");

        // 明细
        sb.Append("<table style=\"width:100%;border-collapse:collapse;font-size:9pt;\"><thead><tr>");
        foreach (var header in headers)
            sb.Append($"<th style=\"border:1px solid #000;background:#f0f0f0;padding:3px 4px;text-align:center;white-space:nowrap;\">{Escape(header)}</th>");
        sb.Append("</tr></thead><tbody>");
        foreach (var row in rows)
        {
            sb.Append("<tr>");
            foreach (var cell in row)
                sb.Append($"<td style=\"border:1px solid #000;padding:5px 4px;text-align:center;\">{Escape(cell)}</td>");
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table>");

        sb.Append("</div>");

        return sb.ToString();
    }

    private static string Escape(string? value) =>
        string.IsNullOrEmpty(value) ? "" : WebUtility.HtmlEncode(value);
}
