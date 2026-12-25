using MudBlazor;
using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;

namespace MES.Blazor.Pages.Configuration;

public partial class SectionParagraphConfigSettings
{
    private List<SectionParagraphConfigDto> _items = new();
    private bool _isLoading;
    private bool _isSaving;

    // ========== 3 类筛选 Tab（段落由 3 类配置自动生成，仅参数可编辑，按类筛选查看） ==========
    private List<(string Key, string Display)> _categoryTabs = new()
    {
        ("", "全部"),
        (ParagraphCategoryTypes.Cold, "冷轧"),
        (ParagraphCategoryTypes.Section, "普通工段"),
        (ParagraphCategoryTypes.Fixed, "检验"),
    };
    private string? _selectedCategory;
    private List<SectionParagraphConfigDto> _visibleItems => string.IsNullOrEmpty(_selectedCategory)
        ? _items
        : _items.Where(x => x.CategoryType == _selectedCategory).ToList();

    // ========== 主表编辑状态 ==========
    private HashSet<int> _editingIds = new();
    private Dictionary<int, SectionParagraphConfigDto> _editCache = new();

    protected override async Task OnInitializedAsync()
    {
        await InitColumnsAsync();
        await LoadDataAsync();
    }

    // ========== 列显示管理 ==========

    private const string ColumnPrefsKey = "section_paragraph_config_settings";
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns => _allColumns.Where(c => c.Visible).ToList();

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        new() { Key = "ParagraphName",   Width = "60", Label = "段落类别",   SortKey = "paragraphname" },
        new() { Key = "CategoryType",    Width = "60", Label = "类型",       SortKey = "categorytype" },
        new() { Key = "DisplayOrder",    Width = "60", Label = "序号",       SortKey = "displayorder" },
        new() { Key = "SubstituteByMode", Width = "60", Label = "替代关系",  SortKey = "substitutebymode" },
        new() { Key = "DailyFlowTarget", Width = "60", Label = "日流转设定", SortKey = "dailyflowtarget" },
        new() { Key = "LowerLimitDays",  Width = "60", Label = "偏少天数值", SortKey = "lowerlimitdays" },
        new() { Key = "UpperLimitDays",  Width = "60", Label = "过多天数值", SortKey = "upperlimitdays" },
        new() { Key = "Remark",          Width = "60", Label = "备注",       SortKey = "remark" },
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

    private async Task LoadDataAsync()
    {
        _isLoading = true;
        try
        {
            var result = await Service.GetSettingsAsync();
            if (result.Success && result.Data != null)
            {
                _items = result.Data;
            }
            else
            {
                Snackbar.Add(result.Message ?? "获取数据失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void SetCategoryFilter(string? category)
    {
        _selectedCategory = category;
    }

    /// <summary>可替代的生产模式下拉项：同属冷轧类、排除自身。</summary>
    private IEnumerable<(string Key, string Name)> ColdModeOptions(string? selfKey)
        => _items
            .Where(x => x.CategoryType == ParagraphCategoryTypes.Cold
                        && !string.IsNullOrEmpty(x.ParagraphKey)
                        && !string.Equals(x.ParagraphKey, selfKey, StringComparison.OrdinalIgnoreCase))
            .Select(x => (Key: x.ParagraphKey!, x.ParagraphName));

    /// <summary>替代关系显示：由生产模式 Key 反查中文名，找不到回退 Key 本身。</summary>
    private string GetModeDisplayName(string? modeKey)
    {
        if (string.IsNullOrEmpty(modeKey)) return "-";
        var found = _items.FirstOrDefault(x => string.Equals(x.ParagraphKey, modeKey, StringComparison.OrdinalIgnoreCase));
        return found?.ParagraphName ?? modeKey;
    }

    // ========== 主表编辑（仅参数：日流转设定/偏少/过多天数/备注，段落由配置自动生成） ==========

    private void StartEdit(SectionParagraphConfigDto item)
    {
        if (!_editingIds.Add(item.Id)) return;
        _editCache[item.Id] = new SectionParagraphConfigDto
        {
            // 完整复制（含段落名/Key/类型/序号）：PUT 走 [ApiController] ModelState 校验，非空引用类型
            // ParagraphName 缺失会触发「The ParagraphName field is required」→ 400（2026-08-31 修复）
            Id = item.Id,
            ParagraphName = item.ParagraphName,
            ParagraphKey = item.ParagraphKey,
            CategoryType = item.CategoryType,
            DisplayOrder = item.DisplayOrder,
            DailyFlowTarget = item.DailyFlowTarget,
            LowerLimitDays = item.LowerLimitDays,
            UpperLimitDays = item.UpperLimitDays,
            SubstituteByMode = item.SubstituteByMode,
            Remark = item.Remark,
        };
    }

    private void CancelEdit(SectionParagraphConfigDto item)
    {
        _editingIds.Remove(item.Id);
        _editCache.Remove(item.Id);
    }

    private async Task SaveEdit(SectionParagraphConfigDto item)
    {
        if (!_editCache.TryGetValue(item.Id, out var cache)) return;

        _isSaving = true;
        try
        {
            var result = await Service.SaveSettingAsync(cache);
            if (result.Success)
            {
                item.DailyFlowTarget = cache.DailyFlowTarget;
                item.LowerLimitDays = cache.LowerLimitDays;
                item.UpperLimitDays = cache.UpperLimitDays;
                item.SubstituteByMode = cache.SubstituteByMode;
                item.Remark = cache.Remark;

                _editingIds.Remove(item.Id);
                _editCache.Remove(item.Id);
                Snackbar.Add("保存成功", Severity.Success);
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
        }
    }
}
