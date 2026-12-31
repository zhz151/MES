using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;
using MES.Blazor.Helpers;
using MES.Blazor.Services;
using MES.Core.DTOs.Configuration;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Configuration;

/// <summary>
/// 系统-单位信息（2027-01-01 新增，归属「系统参数」菜单）。
/// 单行配置：单位名称 + 系统标题（顶栏标题数据源）。
/// 保存成功后调 SystemProfileDisplay.ApplyConfig 触发顶栏即时刷新。
/// </summary>
public partial class SystemProfile
{
    [CascadingParameter] private Task<AuthenticationState>? AuthenticationState { get; set; }

    private SystemProfileDto? _formData;
    private bool _loading = true;
    private bool _saving;
    private bool _canEdit = true;

    protected override async Task OnInitializedAsync()
    {
        var state = await AuthenticationState!;
        var user = state.User;
        _canEdit = Roles.Policies.ConfigurationEdit
            .Split(',')
            .Any(user.IsInRole);

        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var result = await SystemProfileService.GetAsync();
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
        if (string.IsNullOrWhiteSpace(_formData.CompanyName))
            errors.Add("「单位名称」不能为空");
        else if (_formData.CompanyName.Trim().Length > 100)
            errors.Add("「单位名称」长度不能超过 100 个字符");
        if (string.IsNullOrWhiteSpace(_formData.SystemTitle))
            errors.Add("「系统标题」不能为空");
        else if (_formData.SystemTitle.Trim().Length > 50)
            errors.Add("「系统标题」长度不能超过 50 个字符");
        if (_formData.Remark != null && _formData.Remark.Trim().Length > 200)
            errors.Add("「备注」长度不能超过 200 个字符");
        if (errors.Any()) { Snackbar.Add(string.Join("；", errors), Severity.Warning); return; }

        _saving = true;
        StateHasChanged();

        try
        {
            var result = await SystemProfileService.SaveAsync(_formData);
            if (result.Success)
            {
                Snackbar.Add("保存成功", Severity.Success);
                await LoadAsync();
                SystemProfileDisplay.ApplyConfig(_formData);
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
