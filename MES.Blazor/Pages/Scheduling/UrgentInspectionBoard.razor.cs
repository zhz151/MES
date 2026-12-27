using Microsoft.AspNetCore.Components;
using MES.Core.DTOs.Scheduling;

namespace MES.Blazor.Pages.Scheduling;

public partial class UrgentInspectionBoard : IDisposable
{
    /// <summary>每页条数（手机端卡片较高，每页少于桌面；2026-12-22 用户确认）</summary>
    private int PageSize => IsMobile ? 2 : 4;
    /// <summary>翻页间隔（秒）</summary>
    private const int PageFlipSeconds = 15;
    private const int TickSeconds = 1;

    /// <summary>手机端壳（MobileLayout）下传 IsMobile=true；桌面端 MainLayout 不提供 → 默认 false。</summary>
    [CascadingParameter(Name = "IsMobile")]
    private bool IsMobile { get; set; }

    private List<UrgentInspectionOrderDto> _all = new();
    private DateTime _now = DateTime.Now;
    private int _page;
    private int _tickCount;
    private bool _loading = true;
    private bool _reloading;
    private CancellationTokenSource? _cts;

    private int TotalPages => Math.Max(1, (int)Math.Ceiling(_all.Count / (double)PageSize));

    private bool HasPrevPage => _page > 0;
    private bool HasNextPage => _page + 1 < TotalPages;

    /// <summary>手动翻页（2026-12-22）：不循环，首/末页按钮禁用；点击后重置自动翻页计时</summary>
    private void PrevPage()
    {
        _tickCount = 0;
        if (_page > 0) _page--;
    }

    private void NextPage()
    {
        _tickCount = 0;
        if (_page + 1 < TotalPages) _page++;
    }

    /// <summary>桌面端页头「返回首页」（移动端 AppBar 已有首页图标）</summary>
    private void GoHome() => Navigation.NavigateTo("/");

    private List<UrgentInspectionOrderDto> GetPageItems()
        => _all.Skip(_page * PageSize).Take(PageSize).ToList();

    protected override async Task OnInitializedAsync()
    {
        await ReloadAsync();
        _loading = false;
        StartTimer();
    }

    private async Task ReloadAsync()
    {
        if (_reloading) return;
        _reloading = true;
        try
        {
            var result = await WorkOrderScheduleSvc.GetUrgentInspectionOrdersAsync();
            _all = result.Success && result.Data != null ? result.Data : new();
            _now = DateTime.Now;
            if (_page >= TotalPages) _page = 0;
        }
        finally
        {
            _reloading = false;
        }
    }

    private void StartTimer()
    {
        _cts = new CancellationTokenSource();
        _ = RunTimerAsync(_cts.Token);
    }

    private async Task RunTimerAsync(CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(TickSeconds));
            while (await timer.WaitForNextTickAsync(token))
            {
                if (token.IsCancellationRequested) return;
                await InvokeAsync(async () =>
                {
                    _tickCount++;
                    if (_tickCount >= PageFlipSeconds)
                    {
                        _tickCount = 0;
                        if (_page + 1 < TotalPages)
                        {
                            _page++;
                        }
                        else
                        {
                            // 末页翻页：自动重新拉取数据并回到第一页
                            await ReloadAsync();
                            _page = 0;
                        }
                    }
                    _now = DateTime.Now;
                    StateHasChanged();
                });
            }
        }
        catch (OperationCanceledException)
        {
            // 页面释放时取消
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }
}
