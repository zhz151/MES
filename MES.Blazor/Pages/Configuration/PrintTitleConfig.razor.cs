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
/// 按打印模式分组的细类配置标题（不再使用统一标题前缀）+ 统一页脚 / 列表打印约定；保存后刷新前端 Helper 并推给 JS。
/// </summary>
public partial class PrintTitleConfig
{
    [CascadingParameter] private Task<AuthenticationState>? AuthenticationState { get; set; }

    private PrintTitleConfigDto? _formData;
    private bool _loading = true;
    private bool _saving;
    private bool _canEdit = true;

    /// <summary>第 4 类只读展示：其它标题（不在本表配置）</summary>
    private sealed record OtherTitleInfo(string Title, string Source);

    private static readonly List<OtherTitleInfo> OtherTitles = new()
    {
        new("质量证明书（单据）", "质量证明书「打印设置」→ 页眉标题"),
        new("工艺流转卡", "工艺流转卡打印页「打印版式」→ 主标题"),
        new("批次执行进度", "动态标题（无配置入口）"),
        new("定尺子表", "动态标题（无配置入口）"),
        new("定尺明细", "动态标题（无配置入口）"),
        new("定尺明细汇总", "动态标题（无配置入口）"),
        new("工单进度树", "动态标题（无配置入口）"),
    };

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
