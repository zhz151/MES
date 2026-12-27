using Microsoft.AspNetCore.Components;
using MES.Core.Constants;
using MES.Core.DTOs.Scheduling;

namespace MES.Blazor.Pages.Scheduling;

public partial class UrgentBatchBoard : IDisposable
{
    /// <summary>每页条数（手机端卡片较高，每页默认 2 条；2026-12-22 用户确认）</summary>
    private int PageSize => IsMobile ? 2 : 10;
    /// <summary>翻页间隔（秒）</summary>
    private const int PageFlipSeconds = 15;
    /// <summary>时钟与延迟时间刷新间隔（秒）</summary>
    private const int TickSeconds = 1;

    /// <summary>手机端壳（MobileLayout）下传 IsMobile=true；桌面端 MainLayout 不提供 → 默认 false。</summary>
    [CascadingParameter(Name = "IsMobile")]
    private bool IsMobile { get; set; }

    private List<UrgentBatchBoardDto> _all = new();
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

    private List<UrgentBatchBoardDto> GetPageItems()
        => _all.Skip(_page * PageSize).Take(PageSize).ToList();

    private int GetPageRowCount()
        => Math.Min(PageSize, Math.Max(0, _all.Count - _page * PageSize));

    private static string Dash(string? text) => string.IsNullOrEmpty(text) ? "-" : text;

    /// <summary>工段 Key → 固定色相（按 SectionKeys.All 规范序黄金角散列，同工段恒定、不同工段互异）</summary>
    private static readonly Dictionary<string, int> SectionHueMap = BuildSectionHueMap();

    private static Dictionary<string, int> BuildSectionHueMap()
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < SectionKeys.All.Length; i++)
            map[SectionKeys.All[i]] = (int)(i * 137.508) % 360;
        return map;
    }

    /// <summary>「下一工段」专属配色（深色看板底）：按工段 Key 稳定映射；空/哨兵"-"不染色</summary>
    private static string GetNextSectionStyle(string? nextSectionName)
    {
        if (string.IsNullOrWhiteSpace(nextSectionName) || nextSectionName == "-") return string.Empty;
        var key = SectionKeys.ToKey(nextSectionName);
        int hue;
        if (key != null && SectionHueMap.TryGetValue(key, out var mapped))
        {
            hue = mapped;
        }
        else
        {
            // 未登记名称：按字符串稳定散列取色，保证同一工段颜色一致
            unchecked
            {
                int hash = 17;
                foreach (var ch in nextSectionName.Trim()) hash = hash * 31 + ch;
                hue = Math.Abs(hash % 360);
            }
        }
        return $"background: hsl({hue}, 62%, 28%); color: hsl({hue}, 95%, 82%); font-weight: 700;";
    }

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
            _all = await BatchPlanSvc.GetGrabOrderBoardAsync();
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
                        // 每秒按本地时钟重算「延迟时间」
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
