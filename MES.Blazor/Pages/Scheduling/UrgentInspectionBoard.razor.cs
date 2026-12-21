using Microsoft.AspNetCore.Components;
using MES.Blazor.Services;
using MES.Core.DTOs.Scheduling;

namespace MES.Blazor.Pages.Scheduling;

public partial class UrgentInspectionBoard : IDisposable
{
    /// <summary>每页条数</summary>
    private const int PageSize = 4;
    /// <summary>翻页间隔（秒）</summary>
    private const int PageFlipSeconds = 15;
    private const int TickSeconds = 1;

    private List<UrgentInspectionOrderDto> _all = new();
    private DateTime _now = DateTime.Now;
    private int _page;
    private int _tickCount;
    private bool _loading = true;
    private bool _reloading;
    private CancellationTokenSource? _cts;

    private int TotalPages => Math.Max(1, (int)Math.Ceiling(_all.Count / (double)PageSize));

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
