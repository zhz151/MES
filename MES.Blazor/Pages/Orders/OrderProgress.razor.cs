using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MES.Core.DTOs.Order;
using MES.Blazor.Services;

namespace MES.Blazor.Pages.Orders;

/// <summary>
/// 订单进度页 /orders/progress：按 ?salesOrderNo= 取数 + 页头动作（打印 / 返回订单列表）。
/// 树本体（含折叠与「投料产出」派生）已抽为 <c>Shared/OrderProgressTree.razor</c>，与首页「订单进度查询」卡共用；
/// ⚠️ 2026-12 起所有宿主统一「工单节点默认全部折叠」，由用户点开（本页 <c>Compact</c> 已不参与默认折叠判定）。
/// </summary>
public partial class OrderProgress
{
    [Inject] private OrderProgressService Service { get; set; } = null!;
    [Inject] private NavigationManager Nav { get; set; } = null!;

    private string? _orderNo;
    private OrderProgressTreeDto? _tree;
    private bool _loading = true;

    /// <summary>打印页脚日期（仅打印可见，点「打印」时刷新为当天）</summary>
    private DateTime _printDate = DateTime.Today;

    protected override async Task OnInitializedAsync()
    {
        _orderNo = ReadQuery("salesOrderNo");
        if (!string.IsNullOrWhiteSpace(_orderNo))
        {
            var resp = await Service.GetAsync(_orderNo!);
            if (resp.Success)
                _tree = resp.Data;
        }

        _loading = false;
    }

    private void Back() => Nav.NavigateTo("/orders");

    /// <summary>
    /// 打印当前所见（所见即所得：折叠工单的展开区本就不在 DOM 中，打印自然不会出现）。
    /// 打印前刷新页脚日期（.op-print-footer「打印日期：yyyy-MM-dd」，取打印当天）。
    ///
    /// ⚠️ 2026-10-16 由「就地 window.print + 页面内 @media print」改为「克隆 #op-print-area →
    /// 另开纯 HTML 窗口（printRawHtmlWithStyles）」：就地打印在「Edge × Debug 构建的 Blazor WASM」
    /// 组合下会触发 Edge 打印预览自身缺陷（<c>TypeError: Cannot read properties of undefined (reading 'media_size')</c>）。
    /// 新范式不经过 Blazor 的 JS 互操作栈发起打印，故绕开该缺陷；样式由 print.js 把当前页
    /// 外链样式表（app.css / MES.Blazor.styles.css）+ 内联 &lt;style&gt; 一并搬入新窗口来保证。
    /// </summary>
    private async Task OnPrintAsync()
    {
        _printDate = DateTime.Today;
        StateHasChanged();
        await Task.Yield();   // 让页脚日期先落到 DOM，再取 HTML

        var html = await JS.InvokeAsync<string>("getElementHtml", "#op-print-area");
        if (string.IsNullOrWhiteSpace(html))
            return;

        await JS.InvokeVoidAsync("printRawHtmlWithStyles", html, "订单进度树", "landscape");
    }

    private string? ReadQuery(string key)
    {
        var query = Nav.ToAbsoluteUri(Nav.Uri).Query;
        if (string.IsNullOrEmpty(query))
            return null;
        var pair = query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .FirstOrDefault(a => a.Length == 2 && string.Equals(a[0], key, StringComparison.OrdinalIgnoreCase));
        return pair is null ? null : Uri.UnescapeDataString(pair[1]);
    }
}
