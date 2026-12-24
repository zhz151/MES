using Microsoft.AspNetCore.Components.Rendering;

namespace MES.Blazor.Helpers;

/// <summary>
/// 列表长文本单元格截断（2026-12-24 方案 A）：与 app.css 的 .cell-clamp 配套
/// （max-width:240px 单行省略），title 属性悬停显示全文。
/// 仅用于展示态；内联编辑态的输入控件不截断。
/// </summary>
public static class CellClampHelper
{
    public static void AddClampedText(RenderTreeBuilder builder, string? text, int seq = 0)
    {
        builder.OpenElement(seq, "div");
        builder.AddAttribute(seq + 1, "class", "cell-clamp");
        builder.AddAttribute(seq + 2, "title", text ?? string.Empty);
        builder.AddContent(seq + 3, text);
        builder.CloseElement();
    }
}
