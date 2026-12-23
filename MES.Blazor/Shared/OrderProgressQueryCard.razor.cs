using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.DTOs.Order;
using MES.Blazor.Services;
using MES.Blazor.Helpers;

namespace MES.Blazor.Shared;

/// <summary>
/// 首页「订单进度查询」卡：卡内输入订单号 / 客户简称 / 业务员 → 就地渲染订单进度树（非链接跳转）。
/// 2026-12-22 搜索升级：先调 <c>GET api/order/progress/search?keyword=</c> 模糊匹配（订单号 / 客户简称 / 业务员，任一命中），
/// 精确订单号命中则直接渲染进度树；否则列出候选订单，点选后再渲染该订单进度树。
/// 数据源 <c>GET api/order/progress?salesOrderNo=</c> / <c>GET api/order/progress/search?keyword=</c>，均仅需登录（不带 OrderView 档），
/// 以满足「首页人人可查」（首页本身只有 [Authorize]，若挂角色档会让无订单权限的用户一查就 403）。
/// 打印（2026-12-19）：所见即所得 —— 克隆 #opq-print-area → printRawHtmlWithStyles 另开窗口（横版）。
/// </summary>
public partial class OrderProgressQueryCard
{
    /// <summary>手机端壳（MobileLayout）下传 IsMobile=true；桌面端 MainLayout 不提供 → 默认 false。</summary>
    [CascadingParameter(Name = "IsMobile")]
    private bool IsMobile { get; set; }

    [Inject] private OrderProgressService Service { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private const int MinKeywordLength = 2;

    private string? _orderNo;
    private OrderProgressTreeDto? _tree;
    private List<OrderProgressSearchItemDto>? _candidates;
    private string? _message;
    private bool _loading;
    private bool _searched;

    /// <summary>打印页脚日期（仅打印可见，点「打印」时刷新为当天）</summary>
    private DateTime _printDate = DateTime.Now;

    private string CardClass => IsMobile ? "mh-card pa-3" : "pa-4 home-stack-card";
    private int CardElevation => IsMobile ? 0 : 1;
    private Typo TitleTypo => IsMobile ? Typo.subtitle1 : Typo.h6;

    /// <summary>「清除」按钮可用性：输入框有内容或已查询过即有事可清，避免空态下按钮常亮。</summary>
    private bool CanClear => _searched || !string.IsNullOrEmpty(_orderNo);

    /// <summary>回车即查</summary>
    private async Task OnOrderNoEnter(KeyboardEventArgs e)
    {
        if (e.Key == "Enter")
            await QueryAsync();
    }

    /// <summary>
    /// 取消查询：清空输入框与结果区，回到「未查询」空态（纯前端复位，不触后端、不影响 /orders/progress 页面）。
    /// </summary>
    private void Clear()
    {
        _orderNo = null;
        _tree = null;
        _candidates = null;
        _message = null;
        _searched = false;
    }

    /// <summary>
    /// 打印当前所见（2026-12-19）：克隆 #opq-print-area → printRawHtmlWithStyles 另开纯 HTML 窗口（横版）；
    /// 折叠工单的展开区本就不在 DOM 中，打印自然不会出现。
    /// </summary>
    private async Task OnPrintAsync()
    {
        _printDate = DateTime.Now;
        StateHasChanged();
        await Task.Yield();   // 让页脚日期先落到 DOM，再取 HTML

        var html = await JS.InvokeAsync<string>("getElementHtml", "#opq-print-area");
        if (string.IsNullOrWhiteSpace(html))
            return;

        var baseTitle = PrintTitleDisplayHelper.Resolve("订单进度树");
        var title = string.IsNullOrWhiteSpace(_tree?.SalesOrderNo)
            ? baseTitle
            : $"{baseTitle} {_tree!.SalesOrderNo}";
        await JS.InvokeVoidAsync("printRawHtmlWithStyles", html, title, "landscape");
    }

    private async Task QueryAsync()
    {
        var keyword = _orderNo?.Trim();
        if (string.IsNullOrEmpty(keyword))
            return;

        _searched = true;
        _tree = null;   // 换单先清旧树，避免查询失败时残留上一单结果
        _candidates = null;
        _message = null;

        if (keyword.Length < MinKeywordLength)
        {
            _message = $"请输入至少 {MinKeywordLength} 个字符（订单号 / 客户 / 业务员）";
            return;
        }

        _loading = true;
        try
        {
            var resp = await Service.SearchAsync(keyword);
            var items = resp.Success && resp.Data != null ? resp.Data : new List<OrderProgressSearchItemDto>();
            if (items.Count == 0)
            {
                _message = "未找到匹配的订单，请核对订单号 / 客户 / 业务员。";
                return;
            }

            // 精确命中订单号 → 直接渲染进度树（快路径体验不变）；否则列出候选供点选
            var exact = items.FirstOrDefault(x => x.IsExactMatch);
            if (exact != null)
                await LoadTreeAsync(exact.OrderNumber);
            else
                _candidates = items;
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>候选订单点选 → 渲染该订单进度树</summary>
    private async Task OnSelectCandidateAsync(OrderProgressSearchItemDto item)
    {
        _loading = true;
        _candidates = null;
        _message = null;
        _tree = null;
        try
        {
            await LoadTreeAsync(item.OrderNumber);
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>按订单号取进度树；订单存在但尚未生成工单时给业务提示</summary>
    private async Task LoadTreeAsync(string orderNumber)
    {
        var resp = await Service.GetAsync(orderNumber);
        _tree = resp.Success ? resp.Data : null;
        if (_tree == null)
            _message = "该订单尚未生成工单。";
    }
}
