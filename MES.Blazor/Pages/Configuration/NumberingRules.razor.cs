using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor;
using MES.Blazor.Services;
using MES.Core.DTOs.Configuration;
using MES.Core.Enums;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Configuration;

/// <summary>
/// 系统-单据编号规则（2026-12-21 独立配置表 NumberingRuleConfigs，每类单据一行，共 17 条）。
/// 编号拼装：{前缀}{前缀日期分隔符}{日期}{流水分隔符}{补零流水}。
/// </summary>
public partial class NumberingRules
{
    [CascadingParameter] private Task<AuthenticationState>? AuthenticationState { get; set; }

    private List<NumberingRuleConfigDto> _allRows = new();
    private List<NumberingRuleConfigDto> _displayRows = new();
    private bool _loading = true;
    private bool _canEdit;
    private string _searchKeyword = string.Empty;

    private readonly HashSet<string> _editingKeys = new();
    private readonly Dictionary<string, EditCache> _editCache = new();
    private bool _isSaving;

    private class EditCache
    {
        public string Prefix { get; set; } = "";
        public string DateFormat { get; set; } = "";
        public string PrefixDateSeparator { get; set; } = "";
        public string SeqSeparator { get; set; } = "";
        public int SeqDigits { get; set; }
        public NumberingEditMode EditMode { get; set; } = NumberingEditMode.ReadOnly;
        public string? Remark { get; set; }
    }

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

    // ========== 列显示管理 ==========

    private const string ColumnPrefsKey = "numbering_rules";

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns => _allColumns.Where(c => c.Visible).ToList();

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        new() { Key = "DisplayOrder",        Width = "60", Label = "显示顺序",     SortKey = "displayorder" },
        new() { Key = "DisplayName",         Width = "60", Label = "规则名称",     SortKey = "displayname" },
        new() { Key = "RuleKey",             Width = "60", Label = "规则Key",      SortKey = "rulekey" },
        new() { Key = "Prefix",              Width = "60", Label = "编号前缀",     SortKey = "prefix" },
        new() { Key = "DateFormat",          Width = "60", Label = "日期格式",     SortKey = "dateformat" },
        new() { Key = "PrefixDateSeparator", Width = "60", Label = "前缀日期分隔符", SortKey = "prefixdateseparator" },
        new() { Key = "SeqSeparator",        Width = "60", Label = "流水分隔符",   SortKey = "seqseparator" },
        new() { Key = "SeqDigits",           Width = "60", Label = "流水位数",     SortKey = "seqdigits" },
        new() { Key = "EditMode",            Width = "60", Label = "编号方式",     SortKey = "editmode" },
        new() { Key = "SampleText",          Width = "60", Label = "示例编号",     SortKey = "sampletext" },
        new() { Key = "MaxLength",           Width = "60", Label = "最大长度",     SortKey = "maxlength" },
        new() { Key = "Remark",              Width = "60", Label = "备注",         SortKey = "remark" },
    };

    private async Task InitColumnsAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync(ColumnPrefsKey, null);
        if (saved.Count > 0)
        {
            foreach (var s in saved)
            {
                var match = _allColumns.FirstOrDefault(c => c.Key == s.Key);
                if (match != null)
                {
                    match.Visible = s.Visible;
                    match.UserWidth = s.UserWidth;
                }
            }
            var reordered = new List<ColumnDef>();
            foreach (var s in saved)
            {
                var match = _allColumns.FirstOrDefault(c => c.Key == s.Key);
                if (match != null && !reordered.Contains(match))
                    reordered.Add(match);
            }
            foreach (var c in _allColumns)
            {
                if (!reordered.Contains(c))
                    reordered.Add(c);
            }
            _allColumns = reordered;
        }
    }

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync(ColumnPrefsKey, null, _allColumns);
    }

    private async Task ResetColumnDisplay()
    {
        var defaults = GetAllColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns);
        _allColumns = defaults;
        await SaveColumnPrefs();
    }

    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();

    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    private async Task LoadAsync()
    {
        _loading = true;
        try
        {
            var result = await NumberingRuleConfigService.GetAllAsync();
            if (result.Success && result.Data != null)
            {
                _allRows = result.Data.OrderBy(r => r.DisplayOrder).ToList();
                ApplyFilter();
            }
            else
            {
                Snackbar.Add(result.Message ?? "加载编号规则失败", Severity.Error);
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

    private void ApplyFilter()
    {
        if (string.IsNullOrWhiteSpace(_searchKeyword))
        {
            _displayRows = _allRows.ToList();
            return;
        }
        var kw = _searchKeyword.Trim();
        _displayRows = _allRows
            .Where(r =>
                r.DisplayName.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                r.RuleKey.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                r.Prefix.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                (r.Remark != null && r.Remark.Contains(kw, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    private void OnSearchChanged(string value)
    {
        _searchKeyword = value ?? string.Empty;
        ApplyFilter();
    }

    private static string DateFormatLabel(string? value)
        => string.IsNullOrEmpty(value) ? "无" : value;

    private static string SeparatorLabel(string? value)
        => string.IsNullOrEmpty(value) ? "无" : value;

    private void StartEdit(NumberingRuleConfigDto item)
    {
        if (!_canEdit) return;
        if (!_editingKeys.Add(item.RuleKey)) return;
        _editCache[item.RuleKey] = new EditCache
        {
            Prefix = item.Prefix,
            DateFormat = item.DateFormat,
            PrefixDateSeparator = item.PrefixDateSeparator,
            SeqSeparator = item.SeqSeparator,
            SeqDigits = item.SeqDigits,
            EditMode = item.EditMode,
            Remark = item.Remark,
        };
    }

    private void CancelEdit(NumberingRuleConfigDto item)
    {
        _editingKeys.Remove(item.RuleKey);
        _editCache.Remove(item.RuleKey);
    }

    /// <summary>按当前编辑缓存拼出示例编号（与后端 NumberingRuleDefinition.BuildPrefix/FormatSample 同口径）</summary>
    private static string BuildSample(EditCache cache)
    {
        var prefix = cache.Prefix ?? "";
        if (!string.IsNullOrEmpty(cache.DateFormat))
            prefix += (cache.PrefixDateSeparator ?? "") + DateTime.Now.ToString(cache.DateFormat, CultureInfo.InvariantCulture);
        prefix += cache.SeqSeparator ?? "";
        var digits = cache.SeqDigits is >= 1 and <= 9 ? cache.SeqDigits : 3;
        return prefix + 1.ToString().PadLeft(digits, '0');
    }

    /// <summary>最坏长度（日期段按格式满位），与后端保存校验同口径</summary>
    private static int ComputeMaxLength(EditCache cache)
    {
        var prefix = cache.Prefix ?? "";
        var dateMax = cache.DateFormat switch
        {
            "yy" => 2,
            "yyMM" => 4,
            "yyMMdd" => 6,
            "yyyyMMdd" => 8,
            _ => 0,
        };
        return prefix.Length
            + (dateMax > 0 ? (cache.PrefixDateSeparator ?? "").Length + dateMax : 0)
            + (cache.SeqSeparator ?? "").Length
            + cache.SeqDigits;
    }

    private async Task SaveEdit(NumberingRuleConfigDto item)
    {
        if (!_editCache.TryGetValue(item.RuleKey, out var cache)) return;

        var errors = new List<string>();
        var prefix = (cache.Prefix ?? "").Trim();
        if (prefix.Length > 20 || !prefix.All(char.IsAsciiLetterOrDigit))
            errors.Add("编号前缀只能包含字母或数字（最长 20 位）");
        if (cache.SeqDigits < 1 || cache.SeqDigits > 9)
            errors.Add("流水号位数须在 1~9 之间");
        if ((cache.Remark ?? "").Trim().Length > 200)
            errors.Add("备注最长 200 字符");
        if (errors.Count == 0)
        {
            var maxLen = ComputeMaxLength(new EditCache
            {
                Prefix = prefix,
                DateFormat = cache.DateFormat,
                PrefixDateSeparator = cache.PrefixDateSeparator,
                SeqSeparator = cache.SeqSeparator,
                SeqDigits = cache.SeqDigits,
            });
            if (maxLen > item.MaxLength)
                errors.Add($"拼装后编号最大长度 {maxLen} 超过字段列宽上限 {item.MaxLength}");
        }
        if (errors.Count > 0)
        {
            Snackbar.Add(string.Join("；", errors), Severity.Warning);
            return;
        }

        _isSaving = true;
        StateHasChanged();
        try
        {
            var request = new NumberingRuleConfigSaveRequest
            {
                RuleKey = item.RuleKey,
                Prefix = prefix,
                DateFormat = cache.DateFormat ?? "",
                PrefixDateSeparator = string.IsNullOrEmpty(cache.DateFormat) ? "" : (cache.PrefixDateSeparator ?? ""),
                SeqSeparator = cache.SeqSeparator ?? "",
                SeqDigits = cache.SeqDigits,
                EditMode = item.SupportsEditMode ? cache.EditMode : NumberingEditMode.ReadOnly,
                Remark = cache.Remark,
            };
            var result = await NumberingRuleConfigService.SaveAsync(request);
            if (result.Success)
            {
                _editingKeys.Remove(item.RuleKey);
                _editCache.Remove(item.RuleKey);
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
            _isSaving = false;
            StateHasChanged();
        }
    }
}
