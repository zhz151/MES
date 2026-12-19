using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.DTOs.Order;

namespace MES.Blazor.Shared;

/// <summary>
/// 生产投料产出「工单数」单元格下钻弹窗（2026-09-16，2026-12 简化为工单平铺列表）：
/// 一行一个工单（工单号 / 投料量 / 产出成品 / 备料 / 余料 / 次品 / 废品 / 总产出率 / 正品率 / 余备率 / 次废率），
/// 点击工单号就地弹出该工单所属订单的进度树。
/// 口径对齐订单进度树简化版：仅荒管/半成品/库料改制三类生产批次，不扣退货。
///
/// ⚠️ 数据由调用方（报表总览页）**取好后经 <see cref="Items"/> 传入**，本组件全程同步渲染（无加载态、无 spinner）。
/// ⚠️ 打印走 <c>getElementHtml</c>（剔除 <c>.print-hide</c> 后代）+ <c>printRawHtml</c>，**不重新请求**；
///    样式一律内联，保证打印窗口（不加载 app.css / scoped CSS）下版式不丢。
/// </summary>
public partial class ThroughputOrdersDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    /// <summary>弹窗标题（同时作为打印标题）</summary>
    [Parameter] public string Title { get; set; } = "生产投料产出明细";

    /// <summary>期间副标题（如「2026-03」；区间模式为所选范围文本）</summary>
    [Parameter] public string PeriodText { get; set; } = "";

    /// <summary>该单元格（行）对应的订单明细（调用方预取，与报表行同源同口径）</summary>
    [Parameter] public List<OrderThroughputOrderDto> Items { get; set; } = new();

    /// <summary>
    /// 「查看进度树」回调（传订单号）。取数与弹窗统一由调用方（报表总览页）处理——
    /// 本组件不注入 <see cref="IDialogService"/>，避免「弹窗内再弹窗」的层级依赖集中在页面一处。
    /// </summary>
    [Parameter] public EventCallback<string> OnViewProgressTree { get; set; }

    /// <summary>工单平铺行（订单下各工单按 OrderNumber 带出，用于点击时定位所属订单进度树）</summary>
    private sealed record WorkOrderRow(string OrderNumber, OrderThroughputWorkOrderDto WorkOrder);

    private List<WorkOrderRow> WorkOrderRows
        => Items.SelectMany(o => o.WorkOrders.Select(w => new WorkOrderRow(o.OrderNumber, w))).ToList();

    private async Task PrintAsync()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getElementHtml", "#throughput-orders-print");
            if (string.IsNullOrWhiteSpace(html)) return;
            await JS.InvokeVoidAsync("printRawHtml", html, Title, "landscape");
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败：{ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private void Close() => MudDialog.Close();

    /// <summary>工单号（无工单号的批次归入空串，显示占位）</summary>
    private static string WorkOrderLabel(string? workOrderNo)
        => string.IsNullOrWhiteSpace(workOrderNo) ? "（未指定工单）" : workOrderNo;

    /// <summary>重量显示：与报表行同口径（四舍五入取整，不用列表截断）</summary>
    private static string FmtWeight(decimal kg)
        => Math.Round(kg, 0, MidpointRounding.AwayFromZero).ToString("0");

    /// <summary>比率显示：0~1 转百分数一位小数；分母 ≤0（null）显示占位符</summary>
    private static string FmtRate(decimal? ratio)
        => ratio.HasValue ? Math.Round(ratio.Value * 100m, 1, MidpointRounding.AwayFromZero).ToString("0.0") + "%" : "—";
}
