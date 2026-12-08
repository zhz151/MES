using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;
using MES.Blazor.Services;
using MES.Core.DTOs.Configuration;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Configuration;

/// <summary>
/// 周期-工作日历（2026-12-09，归属「生产参数」菜单）。
/// 逐日维护是否工作日；保存后后端重算读模型（预计完成日 / 理论截止投料日按工作日推进）。
/// </summary>
public partial class WorkCalendar
{
    private static readonly string[] WeekHeaders = { "一", "二", "三", "四", "五", "六", "日" };

    [CascadingParameter] private Task<AuthenticationState>? AuthenticationState { get; set; }

    private DateTime _monthStart = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private List<WorkCalendarDayDto> _days = new();
    private int _leadingBlanks;
    private int _workdayCount;
    private int _restdayCount;
    private bool _loading = true;
    private bool _saving;
    private bool _dirty;
    private bool _canEdit = true;

    private string _monthLabel => $"{_monthStart:yyyy年M月}";

    protected override async Task OnInitializedAsync()
    {
        var state = await AuthenticationState!;
        var user = state.User;
        _canEdit = Roles.Policies.ProductionParamEdit
            .Split(',')
            .Any(user.IsInRole);

        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading = true;
        _dirty = false;
        try
        {
            var result = await WorkCalendarService.GetMonthAsync(_monthStart.ToString("yyyy-MM"));
            if (result.Success && result.Data != null)
            {
                _days = result.Data.Days;
                // 周一为第一列：DayOfWeek 周日=0 → 6 个空格
                _leadingBlanks = ((int)_monthStart.DayOfWeek + 6) % 7;
                RecalculateCounts();
            }
            else
            {
                Snackbar.Add(result.Message ?? "加载工作日历失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _loading = false;
        }
    }

    private void ToggleDay(WorkCalendarDayDto day)
    {
        if (!_canEdit || _loading || _saving) return;
        day.IsWorkday = !day.IsWorkday;
        _dirty = true;
        RecalculateCounts();
    }

    private void ResetDefaultAsync()
    {
        if (!_canEdit) return;
        foreach (var day in _days)
            day.IsWorkday = day.Date.DayOfWeek != DayOfWeek.Sunday;
        _dirty = true;
        RecalculateCounts();
    }

    private void RecalculateCounts()
    {
        _workdayCount = _days.Count(d => d.IsWorkday);
        _restdayCount = _days.Count - _workdayCount;
    }

    private async Task PrevMonthAsync()
    {
        _monthStart = _monthStart.AddMonths(-1);
        await LoadAsync();
    }

    private async Task NextMonthAsync()
    {
        _monthStart = _monthStart.AddMonths(1);
        await LoadAsync();
    }

    private async Task SaveAsync()
    {
        if (!_dirty || _days.Count == 0) return;

        _saving = true;
        StateHasChanged();
        try
        {
            var result = await WorkCalendarService.SaveAsync(_days);
            if (result.Success)
            {
                Snackbar.Add("保存成功，已在后台按新日历重算工期（稍后自动生效）", Severity.Success);
                await LoadAsync();
            }
            else
            {
                Snackbar.Add(result.Message ?? "保存失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"保存失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _saving = false;
            StateHasChanged();
        }
    }
}
