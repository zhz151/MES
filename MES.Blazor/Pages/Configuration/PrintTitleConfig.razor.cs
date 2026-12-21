using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Helpers;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Configuration;

/// <summary>
/// 系统-打印配置（2026-12-20 新增，归属「系统参数」菜单）。
/// 统一标题前缀 + 按打印模式分组的细类标题覆盖；保存后刷新前端 Helper 并推给 JS。
/// </summary>
public partial class PrintTitleConfig
{
    [CascadingParameter] private Task<AuthenticationState>? AuthenticationState { get; set; }

    private PrintTitleConfigDto? _formData;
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

    private IEnumerable<PrintTitleItemDto> GetItemsByMode(string mode) =>
        _formData?.Items.Where(i => i.PrintMode == mode) ?? Enumerable.Empty<PrintTitleItemDto>();

    /// <summary>生效预览：前缀 + (配置标题 ?? 默认标题)，已带前缀不重复叠加（与 PrintTitleResolver 同口径）。</summary>
    private string PreviewTitle(PrintTitleItemDto item)
    {
        var resolved = string.IsNullOrWhiteSpace(item.Title) ? item.DefaultTitle : item.Title.Trim();
        var prefix = _formData?.TitlePrefix?.Trim();
        if (!string.IsNullOrEmpty(prefix)
            && !resolved.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            resolved = prefix + resolved;
        }
        return resolved;
    }

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var result = await PrintTitleConfigService.GetAsync();
            if (result.Success && result.Data != null)
            {
                _formData = result.Data;
                await ApplyClientAsync(_formData);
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
        var prefix = _formData.TitlePrefix?.Trim();
        if (!string.IsNullOrEmpty(prefix) && prefix.Length > 50)
            errors.Add("「统一标题前缀」不得超过 50 个字符");
        if (!string.IsNullOrWhiteSpace(_formData.Remark) && _formData.Remark.Trim().Length > 200)
            errors.Add("「备注」不得超过 200 个字符");
        if (_formData.ListMinFontSize < PrintLayoutDefaults.ListMinFontSizeMin || _formData.ListMinFontSize > PrintLayoutDefaults.ListMinFontSizeMax)
            errors.Add($"列表打印「最小字号」须在 {PrintLayoutDefaults.ListMinFontSizeMin}~{PrintLayoutDefaults.ListMinFontSizeMax} pt 之间");
        if (!PrintLayoutOrientations.IsValid(_formData.ListPageOrientation))
            errors.Add("列表打印「纸张方向」取值非法");
        if (_formData.ListTitleFontSize < PrintLayoutDefaults.ListTitleFontSizeMin || _formData.ListTitleFontSize > PrintLayoutDefaults.ListTitleFontSizeMax)
            errors.Add($"列表打印「标题字号」须在 {PrintLayoutDefaults.ListTitleFontSizeMin}~{PrintLayoutDefaults.ListTitleFontSizeMax} pt 之间");
        if (_formData.ListHeaderFontSize < PrintLayoutDefaults.ListHeaderFontSizeMin || _formData.ListHeaderFontSize > PrintLayoutDefaults.ListHeaderFontSizeMax)
            errors.Add($"列表打印「表头字号」须在 {PrintLayoutDefaults.ListHeaderFontSizeMin}~{PrintLayoutDefaults.ListHeaderFontSizeMax} pt 之间");
        if (_formData.ListDataFontSize < PrintLayoutDefaults.ListDataFontSizeMin || _formData.ListDataFontSize > PrintLayoutDefaults.ListDataFontSizeMax)
            errors.Add($"列表打印「数据字号」须在 {PrintLayoutDefaults.ListDataFontSizeMin}~{PrintLayoutDefaults.ListDataFontSizeMax} pt 之间");
        if (!PrintHeaderAligns.IsValid(_formData.ListHeaderAlign))
            errors.Add("列表打印「表头对齐」取值非法");
        if (!PrintDataAligns.IsValid(_formData.ListDataAlign))
            errors.Add("列表打印「数据对齐」取值非法");
        if (!PrintLayoutFonts.IsValid(_formData.ListFontFamily))
            errors.Add("列表打印「字体族」取值非法");
        if (_formData.ListPageMargin < PrintLayoutDefaults.ListPageMarginMin || _formData.ListPageMargin > PrintLayoutDefaults.ListPageMarginMax)
            errors.Add($"列表打印「页边距」须在 {PrintLayoutDefaults.ListPageMarginMin}~{PrintLayoutDefaults.ListPageMarginMax} pt 之间");
        if (!string.IsNullOrWhiteSpace(_formData.ListNullDisplayText)
            && _formData.ListNullDisplayText.Trim().Length > PrintLayoutDefaults.ListNullDisplayTextMaxLength)
            errors.Add($"列表打印「空值占位符」不得超过 {PrintLayoutDefaults.ListNullDisplayTextMaxLength} 个字符");
        foreach (var item in _formData.Items)
        {
            if (!string.IsNullOrWhiteSpace(item.Title) && item.Title.Trim().Length > 200)
                errors.Add($"「{item.DisplayName}」配置标题不得超过 200 个字符");
        }
        if (errors.Any()) { Snackbar.Add(string.Join("；", errors), Severity.Warning); return; }

        _saving = true;
        StateHasChanged();

        try
        {
            var result = await PrintTitleConfigService.SaveAsync(_formData);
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

    /// <summary>把配置注入前端打印标题 / 页脚 Helper 并推给 JS（当前会话即时生效）。</summary>
    private async Task ApplyClientAsync(PrintTitleConfigDto dto)
    {
        PrintTitleDisplayHelper.ApplyConfig(dto);
        PrintFooterDisplayHelper.ApplyConfig(dto, PrintFooterDisplayHelper.OperatorName);
        try
        {
            var js = JS;
            await js.InvokeVoidAsync("setPrintTitleConfig",
                dto.TitlePrefix ?? string.Empty,
                PrintTitleDisplayHelper.BuildOverridesByDefaultTitle(dto));
            await js.InvokeVoidAsync("setPrintFooterConfig",
                PrintFooterDisplayHelper.OperatorName,
                dto.FooterShowOperator,
                dto.FooterShowPrintTime);
            await js.InvokeVoidAsync("setPrintListLayoutConfig",
                PrintLayoutOrientations.Normalize(dto.ListPageOrientation),
                dto.ListMinFontSize,
                dto.ListShowSequenceColumn);
        }
        catch (Exception ex) { Console.WriteLine($"打印配置推送 JS 失败：{ex.Message}"); }
    }
}
