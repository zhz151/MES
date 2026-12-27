using Microsoft.AspNetCore.Components;
using MES.Core.DTOs.Quality;

namespace MES.Blazor.Pages.Scheduling;

/// <summary>
/// 设备轧拉看板（2026-12-23）：设备台账中关联工段含「冷轧 / 冷拔」的设备，
/// 取窗口内（配置 EquipmentThreshold/ScanActiveWindowHours，默认 12h）最新扫码首检/扫码报工记录，
/// 两时间最大值超窗或无记录 → 「设备空置」；紧急等级关联产检执行计划；
/// 仿急批跟踪看板样式（深色全屏 + 自动翻页）。
/// </summary>
public partial class ColdRollDrawEquipmentBoard : IDisposable
{
    /// <summary>每页条数：电脑端默认 12 台、手机端 3 台（2026-12-23 用户指定）</summary>
    private int PageSize => IsMobile ? 3 : 12;
    /// <summary>翻页间隔（秒）</summary>
    private const int PageFlipSeconds = 15;
    /// <summary>时钟刷新间隔（秒）</summary>
    private const int TickSeconds = 1;

    /// <summary>手机端壳（MobileLayout）下传 IsMobile=true；桌面端 MainLayout 不提供 → 默认 false。</summary>
    [CascadingParameter(Name = "IsMobile")]
    private bool IsMobile { get; set; }

    private List<ColdRollDrawEquipmentBoardDto> _all = new();
    private DateTime _now = DateTime.Now;
    private int _page;
    private int _tickCount;
    private bool _loading = true;
    private bool _reloading;
    private CancellationTokenSource? _cts;

    private int TotalPages => Math.Max(1, (int)Math.Ceiling(_all.Count / (double)PageSize));

    private bool HasPrevPage => _page > 0;
    private bool HasNextPage => _page + 1 < TotalPages;

    /// <summary>手动翻页：不循环，首/末页按钮禁用；点击后重置自动翻页计时</summary>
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

    private List<ColdRollDrawEquipmentBoardDto> GetPageItems()
        => _all.Skip(_page * PageSize).Take(PageSize).ToList();

    private int GetPageRowCount()
        => Math.Min(PageSize, Math.Max(0, _all.Count - _page * PageSize));

    private static string Dash(string? text) => string.IsNullOrEmpty(text) ? "-" : text;

    /// <summary>紧急等级配色（与生产执行计划 G13「等级」列一致：1 红 / 2 绿 / 3 琥珀 / 4-5 灰）</summary>
    private static string GetLevelCss(int level) => level switch
    {
        1 => "crb-lvl-1",
        2 => "crb-lvl-2",
        3 => "crb-lvl-3",
        4 => "crb-lvl-4",
        _ => "crb-lvl-5",
    };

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
            _all = await FirstInspectionSvc.GetEquipmentBoardAsync();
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
                            _now = DateTime.Now;
                        }
                        else
                        {
                            // 末页翻页：自动重新拉取数据并回到第一页
                            await ReloadAsync();
                            _page = 0;
                        }
                    }
                    else
                    {
                        _now = DateTime.Now;
                    }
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
