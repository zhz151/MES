using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;
using MES.Blazor.Services;
using MES.Core.DTOs.Configuration;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Configuration;

/// <summary>
/// 系统-附件保留期（2026-11-04 自全局参数 AttachmentRetention 类目拆出，归属「系统参数」菜单）。
/// 单行配置：清理开关 / 批大小 / 生产记录·检验记录·巡检·自检反馈·轧拉坯称重·维修记录·理化检验·轧拉首检 八类照片保留年数。
/// </summary>
public partial class AttachmentRetentionConfig
{
    [CascadingParameter] private Task<AuthenticationState>? AuthenticationState { get; set; }

    private AttachmentRetentionConfigDto? _formData;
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
            var result = await AttachmentRetentionConfigService.GetAsync();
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
        if (_formData.BatchSize < 1 || _formData.BatchSize > 5000)
            errors.Add("「每批删除行数」须在 1~5000 之间");
        CheckYears(errors, _formData.ProductionRecordYears, "生产记录照片");
        CheckYears(errors, _formData.QualityInspectionYears, "检验记录照片");
        CheckYears(errors, _formData.InspectionPatrolYears, "巡检照片");
        CheckYears(errors, _formData.NonconformingFeedbackYears, "自检反馈照片");
        CheckYears(errors, _formData.BatchWeighingYears, "轧拉坯称重照片");
        CheckYears(errors, _formData.RepairOrderYears, "维修记录照片");
        CheckYears(errors, _formData.QualityTestYears, "理化检验/炉号登记照片");
        CheckYears(errors, _formData.ColdRollDrawFirstInspectionYears, "轧拉首检照片");
        if (errors.Any()) { Snackbar.Add(string.Join("；", errors), Severity.Warning); return; }

        _saving = true;
        StateHasChanged();

        try
        {
            var result = await AttachmentRetentionConfigService.SaveAsync(_formData);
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

    private static void CheckYears(List<string> errors, int years, string label)
    {
        if (years < 0 || years > 50)
            errors.Add($"「{label}」保留年数须在 0~50 之间（0 表示不清理）");
    }
}
