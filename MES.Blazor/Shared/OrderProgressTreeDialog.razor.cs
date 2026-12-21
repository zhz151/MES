using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MES.Core.DTOs.Order;
using MES.Blazor.Helpers;
using MudBlazor;

namespace MES.Blazor.Shared;

/// <summary>
/// 订单进度树弹窗（2026-09-16）：报表页「生产投料产出-工单数」下钻卡片内点「查看进度树」时**就地弹出**
/// （不跳转 /orders/progress、不离开报表页）。
/// 树本体复用 <see cref="OrderProgressTree"/>（全部工单默认折叠），取数由调用方完成后经
/// <see cref="Tree"/> 传入（先取后弹，弹窗只渲染）。
/// 打印（2026-12-19）：所见即所得 —— 克隆 #op-dialog-print-area → printRawHtmlWithStyles 另开纯 HTML 窗口；
/// print.js 会把当前页外链样式表（含 scoped CSS 的 MES.Blazor.styles.css）一并搬入，故树的版式不丢。
/// </summary>
public partial class OrderProgressTreeDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    /// <summary>进度树数据（null = 该订单无工单数据，显示提示行）</summary>
    [Parameter] public OrderProgressTreeDto? Tree { get; set; }

    /// <summary>只渲染该工单（null = 整棵订单树）；「工单执行」页点工单号时传入，弹窗只出该工单的二级卡及其下方内容。</summary>
    [Parameter] public string? WorkOrderNo { get; set; }

    /// <summary>打印页脚日期（仅打印可见，点「打印」时刷新为当天）</summary>
    private DateTime _printDate = DateTime.Now;

    /// <summary>是否有可打印/可展示的数据（树为空或指定工单不存在时无数据）</summary>
    private bool HasData => Tree != null
        && (string.IsNullOrEmpty(WorkOrderNo)
            || Tree.WorkOrders.Any(w => string.Equals(w.WorkOrderNo, WorkOrderNo, StringComparison.OrdinalIgnoreCase)));

    /// <summary>打印标题（屏幕隐藏、打印显示；工单模式只渲染该工单，须在标题带上订单号/工单号）</summary>
    private string PrintTitle => string.IsNullOrEmpty(WorkOrderNo)
        ? $"{PrintTitleDisplayHelper.Resolve("订单进度树")} {Tree?.SalesOrderNo}"
        : $"{PrintTitleDisplayHelper.Resolve("工单进度树")} {WorkOrderNo}（订单 {Tree?.SalesOrderNo}）";

    private void Close() => MudDialog.Close();

    /// <summary>打印当前所见（折叠工单的展开区本就不在 DOM 中，打印自然不会出现）</summary>
    private async Task OnPrintAsync()
    {
        _printDate = DateTime.Now;
        StateHasChanged();
        await Task.Yield();   // 让页脚日期先落到 DOM，再取 HTML

        var html = await JS.InvokeAsync<string>("getElementHtml", "#op-dialog-print-area");
        if (string.IsNullOrWhiteSpace(html))
            return;

        await JS.InvokeVoidAsync("printRawHtmlWithStyles", html,
            string.IsNullOrEmpty(WorkOrderNo) ? "订单进度树" : "工单进度树", "landscape");
    }
}
