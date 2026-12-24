using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.DTOs.Configuration;
using MES.Core.Models;

namespace MES.Blazor.Pages.Configuration;

/// <summary>
/// 周期-工段天数（2026-11-04 自「结构-工段」拆出，归属「生产参数」菜单）。
/// 行集来自后端 LEFT JOIN：只含「结构-工段」中已启用的工段。
/// </summary>
public partial class SectionStandardDays
{
    private MudTable<SectionStandardDayDto>? table;
    private List<SectionStandardDayDto> _pageItems = new();
    private int _totalCount;
    private string _searchKeyword = string.Empty;
    private bool _isArrowNavSetup;
    private int _currentPage = 1;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;

    private string sortColumn = "DisplayOrder";
    private bool sortDescending = false;

    // ========== 列选择管理 ==========
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns => _allColumns.Where(c => c.Visible).ToList();

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        new() { Key = "SectionName", Width = "80",     Label = "工段名称",   SortKey = "sectionname",     FilterType = null, IsRequired = true },
        new() { Key = "SectionKey", Width = "60",      Label = "稳定 Key",   SortKey = "sectionkey",      FilterType = null },
        new() { Key = "DisplayOrder", Width = "60",    Label = "显示顺序",   SortKey = "displayorder",    FilterType = null },
        new() { Key = "StandardDays", Width = "60",    Label = "标准天数",   SortKey = "standarddays",    FilterType = null, IsRequired = true },
        new() { Key = "Remark", Width = "160",          Label = "备注",       SortKey = "remark",          FilterType = null },
    };

    // ========== 服务端数据加载 ==========

    private async Task<TableData<SectionStandardDayDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "displayorder";

            if (_isFirstLoad)
            {
                state.Page = _restoredPageIndex;
                _isFirstLoad = false;
            }

            if (_resetToFirstPage)
            {
                state.Page = 0;
                _resetToFirstPage = false;
            }

            var query = new QueryParams
            {
                PageIndex = state.Page + 1,
                PageSize = state.PageSize,
                Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                SortBy = sortBy,
                IsDescending = sortDescending
            };

            var result = await SectionStandardDayService.GetPagedAsync(query);

            if (version != _loadVersion)
                return new TableData<SectionStandardDayDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                _totalCount = result.Data.TotalCount;
                _currentPage = state.Page + 1;
            }
            else
            {
                _pageItems = new();
                _totalCount = 0;
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            _pageItems = new();
            _totalCount = 0;
        }

        await SavePageStateAsync();
        return new TableData<SectionStandardDayDto>
        {
            Items = _pageItems,
            TotalItems = _totalCount
        };
    }

    // ========== 排序和搜索 ==========

    private async Task ToggleSort(string sortKey)
    {
        if (sortColumn == sortKey)
            sortDescending = !sortDescending;
        else
        {
            sortColumn = sortKey;
            sortDescending = false;
        }
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnSearchChanged(string value)
    {
        _searchKeyword = value ?? string.Empty;
        _resetToFirstPage = true;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync("section_standard_days", null, _allColumns);
    }

    private async Task ResetColumnDisplay()
    {
        var defaults = GetAllColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns);
        _allColumns = defaults;
        await SaveColumnPrefs();
        if (table != null) await table.ReloadServerData();
    }

    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();

    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("section_standard_days", null);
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

        var savedState = await PageState.LoadAsync("section_standard_days");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "DisplayOrder";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
            _restoredPageIndex = Math.Max(0, savedState.PageIndex - 1);
        }

        if (savedState != null && table != null)
            await table.ReloadServerData();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#section-standard-days-list-table"))
                _isArrowNavSetup = false;
        }
    }

    // ========== 内联编辑 ==========
    // 以 SectionKey 作为行标识（Id 可能为 0 = 尚未配置天数行）

    private HashSet<string> _editingKeys = new();
    private Dictionary<string, EditCache> _editCache = new();
    private bool _isSaving;

    private class EditCache
    {
        public double StandardDays { get; set; }
        public string? Remark { get; set; }
    }

    private void StartEdit(SectionStandardDayDto item)
    {
        if (!_editingKeys.Add(item.SectionKey)) return;
        _editCache[item.SectionKey] = new EditCache
        {
            StandardDays = item.StandardDays,
            Remark = item.Remark
        };
    }

    private void CancelEdit(SectionStandardDayDto item)
    {
        _editingKeys.Remove(item.SectionKey);
        _editCache.Remove(item.SectionKey);
    }

    private async Task SaveEdit(SectionStandardDayDto item)
    {
        if (!_editCache.TryGetValue(item.SectionKey, out var cache)) return;

        var errors = new List<string>();
        if (cache.StandardDays < 0 || cache.StandardDays > 365)
            errors.Add("标准天数须在 0~365 天之间");
        if (errors.Any()) { Snackbar.Add(string.Join("；", errors), Severity.Warning); return; }

        _isSaving = true;
        StateHasChanged();

        try
        {
            var dto = new SectionStandardDayDto
            {
                Id = item.Id,
                SectionKey = item.SectionKey,
                SectionName = item.SectionName,
                DisplayOrder = item.DisplayOrder,
                StandardDays = cache.StandardDays,
                Remark = cache.Remark
            };

            var result = await SectionStandardDayService.SaveAsync(dto);
            if (result.Success)
            {
                _editingKeys.Remove(item.SectionKey);
                _editCache.Remove(item.SectionKey);
                Snackbar.Add("保存成功", Severity.Success);
                if (table != null) await table.ReloadServerData();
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

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPage
        };
        await PageState.SaveAsync("section_standard_days", state);
    }
}
