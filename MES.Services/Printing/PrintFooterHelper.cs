using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MES.Services.Printing;

/// <summary>
/// 统一页脚（「系统-打印配置」）：标准 PDF 每页底部统一显示「打印人 / 打印时间 / 第 X 页 / 共 Y 页」，
/// 三个开关由 PrintLayoutResolver 快照驱动（默认全开）。
/// 覆盖：TablePrintHelper（列表 PDF）+ 7 个标准单据 PDF；质量证明书/销售订单/工艺流转卡页脚保持不动。
/// </summary>
public static class PrintFooterHelper
{
    /// <summary>由 Program.cs 启动时注入，用于解析当前登录打印人（不改动各打印调用链签名）</summary>
    public static IHttpContextAccessor? HttpContextAccessor { get; set; }

    /// <summary>解析当前登录账号（与 CurrentUserService.GetUserName 同口径；无登录上下文回落 system）</summary>
    public static string ResolveOperator()
    {
        var user = HttpContextAccessor?.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true) return "system";
        var name = user.Identity?.Name;
        if (string.IsNullOrWhiteSpace(name)) name = user.FindFirst(ClaimTypes.Name)?.Value;
        if (string.IsNullOrWhiteSpace(name)) name = user.FindFirst("name")?.Value;
        if (string.IsNullOrWhiteSpace(name)) name = user.FindFirst(ClaimTypes.Email)?.Value;
        if (string.IsNullOrWhiteSpace(name)) name = user.FindFirst("email")?.Value;
        return string.IsNullOrWhiteSpace(name) ? "system" : name.Trim();
    }

    /// <summary>页脚左侧文案（按开关拼接，中间全角空格分隔；全关返回空串）</summary>
    public static string BuildLeftText(DateTime printTime, string? operatorName = null)
    {
        var parts = new List<string>();
        if (PrintLayoutResolver.FooterShowOperator)
            parts.Add($"打印人：{operatorName ?? ResolveOperator()}");
        if (PrintLayoutResolver.FooterShowPrintTime)
            parts.Add($"打印时间：{printTime:yyyy-MM-dd HH:mm}");
        return string.Join("　", parts);
    }

    /// <summary>
    /// 渲染统一页脚：横线 + 左文案 + 右页码（三个开关由 PrintLayoutResolver 决定，全关则不占位）。
    /// </summary>
    public static void Compose(IContainer container, float fontSize = 8f,
        string? lineColor = null, float linePaddingVertical = 3f, float rowPaddingTop = 5f,
        string? operatorName = null)
    {
        var leftText = BuildLeftText(DateTime.Now, operatorName);
        var showPage = PrintLayoutResolver.FooterShowPageNumber;
        if (string.IsNullOrEmpty(leftText) && !showPage)
        {
            container.Height(1);
            return;
        }

        container.Column(col =>
        {
            col.Item().PaddingVertical(linePaddingVertical).LineHorizontal(1).LineColor(lineColor ?? Colors.Black);
            col.Item().PaddingTop(rowPaddingTop).Row(row =>
            {
                if (!string.IsNullOrEmpty(leftText))
                    row.RelativeItem().Text(leftText).FontSize(fontSize);
                else
                    row.RelativeItem();

                if (showPage)
                {
                    row.RelativeItem().AlignRight().Text(t =>
                    {
                        t.Span("第 ").FontSize(fontSize);
                        t.CurrentPageNumber().FontSize(fontSize);
                        t.Span(" 页 / 共 ").FontSize(fontSize);
                        t.TotalPages().FontSize(fontSize);
                        t.Span(" 页").FontSize(fontSize);
                    });
                }
            });
        });
    }
}
