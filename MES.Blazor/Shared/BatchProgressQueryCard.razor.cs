using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Services;
using MES.Blazor.Helpers;

namespace MES.Blazor.Shared;

/// <summary>
/// 首页「生产批次进度查询」卡：卡内输入生产批号 → 就地渲染「批次执行进度」（非链接跳转）。
/// 先按生产批号换出批次 Id（<c>GET api/batch/by-batch-no/{batchNo}</c>），再交给
/// <see cref="BatchProgressCard"/> 取 <c>GET api/batch/{id}/tracking</c>；两个端点自 2026-09-14 起均仅需登录
/// （不带 BatchView 档），以满足「首页人人可查」。
/// 打印（2026-12-19）：所见即所得 —— 克隆 #bpq-print-area → printRawHtmlWithStyles 另开窗口（横版）。
/// </summary>
public partial class BatchProgressQueryCard
{
    /// <summary>手机端壳（MobileLayout）下传 IsMobile=true；桌面端 MainLayout 不提供 → 默认 false。</summary>
    [CascadingParameter(Name = "IsMobile")]
    private bool IsMobile { get; set; }

    [Inject] private BatchService BatchService { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private string? _batchNo;
    private string? _resolvedBatchNo;
    private int _batchId;
    private bool _loading;
    private bool _searched;

    /// <summary>打印页脚时间（仅打印可见，点「打印」时刷新为当前时间）</summary>
    private DateTime _printDate = DateTime.Now;

    private string CardClass => IsMobile ? "mh-card pa-3" : "pa-4 home-stack-card";
    private int CardElevation => IsMobile ? 0 : 1;
    private Typo TitleTypo => IsMobile ? Typo.subtitle1 : Typo.h6;

    /// <summary>「清除」按钮可用性：输入框有内容或已查询过即有事可清，避免空态下按钮常亮。</summary>
    private bool CanClear => _searched || !string.IsNullOrEmpty(_batchNo);

    /// <summary>回车即查</summary>
    private async Task OnBatchNoEnter(KeyboardEventArgs e)
    {
        if (e.Key == "Enter")
            await QueryAsync();
    }

    /// <summary>
    /// 取消查询：清空输入框与结果区，回到「未查询」空态（纯前端复位，不触后端、不影响批次详情页）。
    /// </summary>
    private void Clear()
    {
        _batchNo = null;
        _resolvedBatchNo = null;
        _batchId = 0;
        _searched = false;
    }

    /// <summary>
    /// 打印当前所见（2026-12-19）：克隆 #bpq-print-area → printRawHtmlWithStyles 另开纯 HTML 窗口（横版）。
    /// </summary>
    private async Task OnPrintAsync()
    {
        _printDate = DateTime.Now;
        StateHasChanged();
        await Task.Yield();   // 让页脚日期先落到 DOM，再取 HTML

        var html = await JS.InvokeAsync<string>("getElementHtml", "#bpq-print-area");
        if (string.IsNullOrWhiteSpace(html))
            return;

        var baseTitle = PrintTitleDisplayHelper.Resolve("批次执行进度");
        var title = string.IsNullOrWhiteSpace(_resolvedBatchNo)
            ? baseTitle
            : $"{baseTitle} {_resolvedBatchNo}";
        await JS.InvokeVoidAsync("printRawHtmlWithStyles", html, title, "landscape");
    }

    private async Task QueryAsync()
    {
        var batchNo = _batchNo?.Trim();
        if (string.IsNullOrEmpty(batchNo))
            return;

        _loading = true;
        _searched = true;
        _batchId = 0;           // 换号先清旧批次，避免查询失败时残留上一批的进度
        _resolvedBatchNo = null;
        try
        {
            var resp = await BatchService.GetByBatchNoAsync(batchNo);
            if (resp.Success && resp.Data != null)
            {
                _batchId = resp.Data.Id;
                _resolvedBatchNo = resp.Data.ProductionBatchNo;
            }
        }
        finally
        {
            _loading = false;
        }
    }
}
