using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Configuration;

namespace MES.Blazor.Pages.Configuration;

public partial class StandardWorkDays
{
    private MudTable<StandardWorkDayDto>? table;
    private List<StandardWorkDayDto> _pageItems = new();
    private int _totalCount;
    private string _searchKeyword = string.Empty;
    private bool _isArrowNavSetup;
    private int _currentPage = 1;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;

    // 排序状态
    private string sortColumn = "DisplayOrder";
    private bool sortDescending = false;

    // ========== 列选择管理 ==========
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.Visible).ToList();

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        new() { Key = "SectionName", Width = "80",     Label = "工段名称",   SortKey = "sectionname",     FilterType = null, IsRequired = true },
        new() { Key = "SectionKey", Width = "60",      Label = "稳定 Key",   SortKey = "sectionkey",      FilterType = null },
        new() { Key = "DisplayOrder", Width = "60",    Label = "显示顺序",   SortKey = "displayorder",    FilterType = null, IsRequired = true },
        new() { Key = "IsEnabled", Width = "60",       Label = "启用",       SortKey = "isenabled",       FilterType = null },
        new() { Key = "Remark", Width = "160",          Label = "备注",       SortKey = "remark",          FilterType = null },
    };

    // ========== 服务端数据加载 ==========

    private async Task<TableData<StandardWorkDayDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "displayorder";

            // 首次加载覆盖页码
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

            var result = await StandardWorkDayService.GetPagedAsync(query);

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<StandardWorkDayDto> { Items = _pageItems, TotalItems = _totalCount };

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
        return new TableData<StandardWorkDayDto>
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

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync("standard_work_days", null, _allColumns);
    }

    private async Task ResetColumnDisplay()
    {
        var defaults = GetAllColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns);
        _allColumns = defaults;
        await SaveColumnPrefs();
        if (table != null) await table.ReloadServerData();
    }

    private async Task MoveColumnUp(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    private async Task MoveColumnDown(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("standard_work_days", null);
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

        // 恢复排序/搜索状态
        var savedState = await PageState.LoadAsync("standard_work_days");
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
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#standard-work-days-list-table"))
                _isArrowNavSetup = false;
        }
    }

    // ========== 内联编辑 ==========

    private HashSet<int> _editingIds = new();
    private Dictionary<int, EditCache> _editCache = new();
    private bool _isSaving;

    private class EditCache
    {
        public string SectionName { get; set; } = string.Empty;
        public string? SectionKey { get; set; }
        public int DisplayOrder { get; set; }
        public bool IsEnabled { get; set; } = true;
        public string? Remark { get; set; }
    }

    // 编辑中的新增行 ID
    private void StartEdit(StandardWorkDayDto item)
    {
        if (!_editingIds.Add(item.Id)) return;
        _editCache[item.Id] = new EditCache
        {
            SectionName = item.SectionName,
            SectionKey = item.SectionKey,
            DisplayOrder = item.DisplayOrder,
            IsEnabled = item.IsEnabled,
            Remark = item.Remark
        };
    }

    private void CancelEdit(StandardWorkDayDto item)
    {
        _editingIds.Remove(item.Id);
        _editCache.Remove(item.Id);
    }

    private async Task SaveEdit(StandardWorkDayDto item)
    {
        if (!_editCache.TryGetValue(item.Id, out var cache)) return;

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(cache.SectionName)) errors.Add("工段名称不能为空");
        if (cache.DisplayOrder <= 0) errors.Add("显示顺序必须大于0");
        if (errors.Any()) { Snackbar.Add(string.Join("；", errors), Severity.Warning); return; }

        _isSaving = true;
        StateHasChanged();

        try
        {
            // SectionKey 为空时按工段名称自动反查填充（历史数据/新增行保底）
            var sectionKey = cache.SectionKey;
            if (string.IsNullOrWhiteSpace(sectionKey))
            {
                sectionKey = SectionDefs.PropertyToName
                    .FirstOrDefault(kv => string.Equals(kv.Value, cache.SectionName, StringComparison.OrdinalIgnoreCase))
                    .Key;

                // 反查不到（自定义名且无预置 Key）时阻止保存，避免产生无 Key 行
                if (string.IsNullOrWhiteSpace(sectionKey))
                {
                    Snackbar.Add($"工段名\"{cache.SectionName}\"不在预置 32 生产工段中，无法自动映射稳定 Key；请改用预置工段名，或复用\"备用1/烘烤\"槽位改名", Severity.Warning);
                    return;
                }
            }

            var dto = new StandardWorkDayDto
            {
                Id = item.Id,
                SectionName = cache.SectionName,
                SectionKey = sectionKey,
                DisplayOrder = cache.DisplayOrder,
                IsEnabled = cache.IsEnabled,
                Remark = cache.Remark
            };

            var result = await StandardWorkDayService.SaveAsync(dto);
            if (result.Success)
            {
                _editingIds.Remove(item.Id);
                _editCache.Remove(item.Id);
                // 工段名可能已改：立即重取全站「Key→显示中文」映射，避免其它页面沿用旧名
                await StandardWorkDayService.RefreshSectionNameMapAsync();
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
        await PageState.SaveAsync("standard_work_days", state);
    }
}
