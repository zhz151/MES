using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Helpers;
using MES.Blazor.Services;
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

        await InitColumnsAsync();
        await LoadAsync();
    }

    // ========== 列显示管理（标题配置表 + 其它标题表 各一套） ==========

    private const string TitleColumnPrefsKey = "print_title_config_titles";
    private const string OtherColumnPrefsKey = "print_title_config_others";

    private List<ColumnDef> _titleColumns = new();
    private List<ColumnDef> _visibleTitleColumns => _titleColumns.Where(c => c.Visible).ToList();
    private List<ColumnDef> _otherColumns = new();
    private List<ColumnDef> _visibleOtherColumns => _otherColumns.Where(c => c.Visible).ToList();

    private static List<ColumnDef> GetTitleColumnDefs() => new()
    {
        new() { Key = "DisplayName",  Width = "60", Label = "细类", SortKey = "displayname" },
        new() { Key = "DefaultTitle", Width = "60", Label = "默认标题", SortKey = "defaulttitle" },
        new() { Key = "Title",        Width = "60", Label = "配置标题", SortKey = "title" },
    };

    private static List<ColumnDef> GetOtherColumnDefs() => new()
    {
        new() { Key = "Title",  Width = "60", Label = "标题", SortKey = "title" },
        new() { Key = "Source", Width = "60", Label = "维护入口", SortKey = "source" },
    };

    private async Task InitColumnsAsync()
    {
        _titleColumns = await LoadColumnsAsync(TitleColumnPrefsKey, GetTitleColumnDefs());
        _otherColumns = await LoadColumnsAsync(OtherColumnPrefsKey, GetOtherColumnDefs());
    }

    private async Task<List<ColumnDef>> LoadColumnsAsync(string key, List<ColumnDef> columnDefs)
    {
        var saved = await ColumnPrefs.LoadAsync(key, null);
        if (saved.Count == 0) return columnDefs;
        foreach (var s in saved)
        {
            var match = columnDefs.FirstOrDefault(c => c.Key == s.Key);
            if (match != null)
            {
                match.Visible = s.Visible;
                match.UserWidth = s.UserWidth;
            }
        }
        var reordered = new List<ColumnDef>();
        foreach (var s in saved)
        {
            var match = columnDefs.FirstOrDefault(c => c.Key == s.Key);
            if (match != null && !reordered.Contains(match))
                reordered.Add(match);
        }
        foreach (var c in columnDefs)
        {
            if (!reordered.Contains(c))
                reordered.Add(c);
        }
        return reordered;
    }

    private async Task OnTitleColumnToggle(ColumnDef col) => await ColumnPrefs.SaveAsync(TitleColumnPrefsKey, null, _titleColumns);

    private async Task OnTitleColumnMoveUp(ColumnDef col) => await ColumnPrefs.SaveAsync(TitleColumnPrefsKey, null, _titleColumns);

    private async Task OnTitleColumnMoveDown(ColumnDef col) => await ColumnPrefs.SaveAsync(TitleColumnPrefsKey, null, _titleColumns);

    private async Task ResetTitleColumns()
    {
        var defaults = GetTitleColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _titleColumns);
        _titleColumns = defaults;
        await ColumnPrefs.SaveAsync(TitleColumnPrefsKey, null, _titleColumns);
    }

    private async Task OnOtherColumnToggle(ColumnDef col) => await ColumnPrefs.SaveAsync(OtherColumnPrefsKey, null, _otherColumns);

    private async Task OnOtherColumnMoveUp(ColumnDef col) => await ColumnPrefs.SaveAsync(OtherColumnPrefsKey, null, _otherColumns);

    private async Task OnOtherColumnMoveDown(ColumnDef col) => await ColumnPrefs.SaveAsync(OtherColumnPrefsKey, null, _otherColumns);

    private async Task ResetOtherColumns()
    {
        var defaults = GetOtherColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _otherColumns);
        _otherColumns = defaults;
        await ColumnPrefs.SaveAsync(OtherColumnPrefsKey, null, _otherColumns);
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
