using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;
using MES.Blazor.Services;
using MES.Core.DTOs.Configuration;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Configuration;

/// <summary>
/// 周期-默认天数（2026-11-04 自全局参数 DefaultValue 类目拆出，归属「生产参数」菜单）。
/// 单行配置：保存后后端全量刷新工单执行读模型与用料计划总览。
/// </summary>
public partial class ProcessCycleDefault
{
    [CascadingParameter] private Task<AuthenticationState>? AuthenticationState { get; set; }

    private ProcessCycleDefaultDto? _formData;
    private bool _loading = true;
    private bool _saving;
    private bool _canEdit = true;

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
        try
        {
            var result = await ProcessCycleDefaultService.GetAsync();
            if (result.Success && result.Data != null)
            {
                _formData = result.Data;
            }
            else
            {
                Snackbar.Add(result.Message ?? "加载配置失败", Severity.Error);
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

    private async Task SaveAsync()
    {
        if (_formData == null) return;

        var errors = new List<string>();
        if (_formData.StandardCycle < 0 || _formData.StandardCycle > 365)
            errors.Add("「库存使用」须在 0~365 天之间");
        if (_formData.DefaultProcessCycle < 0 || _formData.DefaultProcessCycle > 365)
            errors.Add("「库料改制/无工时」须在 0~365 天之间");
        if (_formData.BufferDays < 0 || _formData.BufferDays > 30)
            errors.Add("「缓冲天数」须在 0~30 天之间");
        if (_formData.InspectionFixedDays < 0 || _formData.InspectionFixedDays > 30)
            errors.Add("「检验固定天数」须在 0~30 天之间");
        if (errors.Any()) { Snackbar.Add(string.Join("；", errors), Severity.Warning); return; }

        _saving = true;
        StateHasChanged();

        try
        {
            var result = await ProcessCycleDefaultService.SaveAsync(_formData);
            if (result.Success)
            {
                Snackbar.Add("保存成功", Severity.Success);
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
