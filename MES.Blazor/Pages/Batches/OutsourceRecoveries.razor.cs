using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Models;
using MES.Blazor.Shared;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Shared;
using System.Text.Json;
using MES.Core.Constants;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Batches;

public partial class OutsourceRecoveries
{
    private MudTable<OutsourceRecoveryDto>? table;
    private List<OutsourceRecoveryDto> _pageItems = new();
    private int _totalCount;
    private HashSet<int> selectedIds = new();
    private bool _isArrowNavSetup;
    private bool allSelected
    {
        get => _pageItems.Any() && _pageItems.All(i => selectedIds.Contains(i.Id));
        set
        {
            if (value)
            {
                foreach (var item in _pageItems)
                    selectedIds.Add(item.Id);
            }
            else
            {
                selectedIds.Clear();
            }
            StateHasChanged();
        }
    }
    private int _currentPageIndex;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;

    private string sortColumn = "recoverydate";
    private bool sortDescending = true;

    // ========== 内联编辑 ==========

    private readonly HashSet<int> _editingIds = new();
    private readonly Dictionary<int, EditCache> _editCache = new();
    private bool _isSaving;

    private class EditCache
    {
        public string? RecoveryDateText { get; set; }
        public int? RecoveryQuantity { get; set; }
        public decimal? RecoveryWeight { get; set; }
        public int? UnprocessedQuantity { get; set; }
        public decimal? UnprocessedWeight { get; set; }
        public string? OperatorName { get; set; }
        public string? Remark { get; set; }
    }

    // 回收人候选（报工职责=委外经办；无人配置该职责时回退全员；搜索并入全部启用员工）
    private List<string> _operatorNames = new();
    private List<string> _allActiveNames = new();

    private async Task LoadOperatorCandidatesAsync()
    {
        var all = await EmployeeService.GetAllActiveAsync();
        var allEmp = all.Success && all.Data != null
            ? all.Data
            : new List<MES.Core.DTOs.Configuration.EmployeeDto>();
        _allActiveNames = allEmp
            .Select(e => e.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var r = await EmployeeService.GetByDutyAsync(ReportDutyKeys.OutsourceHandling);
        var list = r.Success && r.Data is { Count: > 0 } ? r.Data : allEmp;
        _operatorNames = list
            .Select(e => e.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private Task<IEnumerable<string>> SearchOperatorAsync(string? value)
    {
        var term = value?.Trim();
        if (string.IsNullOrWhiteSpace(term))
            return Task.FromResult<IEnumerable<string>>(_operatorNames);
        var filtered = _operatorNames
            .Where(n => n.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToList();
        // 下拉打开时 value 就是当前已保存姓名：精确命中本人一项时仍返回全部候选，便于改选职责内其他人
        if (filtered.Count == 1 && string.Equals(filtered[0], term, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult<IEnumerable<string>>(_operatorNames);
        // 关键字再并入全部启用员工命中项（允许临时支援的非本职责人员被搜到）
        var seen = filtered.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var n in _allActiveNames)
        {
            if (n.Contains(term, StringComparison.OrdinalIgnoreCase) && seen.Add(n))
                filtered.Add(n);
        }
        // 原值为档案外姓名时过滤为空，仍展示全部候选，保证可重新选人
        return Task.FromResult<IEnumerable<string>>(filtered.Count > 0 ? filtered : _operatorNames);
    }

    // ========== 分页汇总 ==========
    private Dictionary<string, string> _pageSums = new();

    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "SendQuantity", "SendWeight",
        "RecoveryQuantity", "RecoveryWeight",
        "UnprocessedQuantity", "UnprocessedWeight",
    };

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // 空值筛选哨兵（与 ExcelFilter 组件/后端 QueryableExtensions 约定一致）
    private const string FilterNull = "__EXCEL_FILTER_NULL__";

    // ========== 列定义 ==========

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    private const string StorageKey = "outsource-recoveries";

    // 列偏好版本号：默认列显隐收敛后 +1，强制旧持久化失效（key=col_prefs_outsource-recoveries_v2）
    private const string ColumnPrefsVersion = "v2";

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // ===== 委外信息（导航属性冗余字段）=====
        new() { Key = "ProductionBatchNo",             Label = "生产批号",       SortKey = "productionbatchno",             FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "TagNo",               Label = "挂牌号",         SortKey = "tagno",               FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "ProcessName",         Label = "生产模式",       SortKey = "processname",         FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "SectionName",         Label = "工段名称",       SortKey = "sectionname",         FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "PlantGrade",          Label = "工厂牌号",       SortKey = "plantgrade",          FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "ManufacturingSpec",   Label = "制造规格",       SortKey = "manufacturingspec",   FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "OutsourceSpec",       Label = "委外规格",       SortKey = "outsourcespec",       FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "OutsourceVendor",     Label = "委外单位",       SortKey = "outsourcevendor",     FilterType = "string", Width = "120", GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "SendQuantity",        Label = "发出支数",       SortKey = "sendquantity",                              Width = "80",  GroupKey = 1, GroupName = "委外信息" },
        new() { Key = "SendWeight",          Label = "发出重量",       SortKey = "sendweight",                                Width = "80",  GroupKey = 1, GroupName = "委外信息" },
        // ===== 回收信息 =====
        new() { Key = "RecoveryDate",        Label = "回收日期",       SortKey = "recoverydate",        FilterType = "date",   Width = "120", GroupKey = 2, GroupName = "回收信息" },
        new() { Key = "RecoveryQuantity",    Label = "正常回收(支)",   SortKey = "recoveryquantity",                           Width = "80",  GroupKey = 2, GroupName = "回收信息" },
        new() { Key = "RecoveryWeight",      Label = "正常回收(重)",   SortKey = "recoveryweight",                             Width = "80",  GroupKey = 2, GroupName = "回收信息" },
        new() { Key = "UnprocessedQuantity", Label = "非正常回收(支)", SortKey = "unprocessedquantity",                       Width = "80",  GroupKey = 2, GroupName = "回收信息" },
        new() { Key = "UnprocessedWeight",   Label = "非正常回收(重)", SortKey = "unprocessedweight",                         Width = "80",  GroupKey = 2, GroupName = "回收信息" },
        new() { Key = "OperatorName",        Label = "回收人",         SortKey = "operatorname",        FilterType = "string", Width = "100", GroupKey = 2, GroupName = "回收信息" },
        new() { Key = "Remark",              Label = "回收备注",       SortKey = "remark",              FilterType = "string", Width = "120", GroupKey = 2, GroupName = "回收信息" },
        new() { Key = "DataSource",          Label = "数据来源",       SortKey = "datasource",          FilterType = "enum",   Width = "80",  GroupKey = 2, GroupName = "回收信息", Visible = false,
            EnumOptions = DisplayHelper.GetDataSourceOptions() },
        new() { Key = "UpdatedTime",         Label = "更新时间",       SortKey = "updatedtime",         FilterType = "date",   Width = "120", GroupKey = 2, GroupName = "回收信息", Visible = false },
    };

    // ========== 分页汇总计算 ==========

    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_pageItems.Count == 0) return;

        var props = typeof(OutsourceRecoveryDto)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .ToDictionary(p => p.Name, p => p);

        foreach (var col in _visibleColumns.Where(c => _summableColumnKeys.Contains(c.Key)))
        {
            if (!props.TryGetValue(col.Key, out var prop)) continue;

            var type = prop.PropertyType;
            try
            {
                if (type == typeof(int))
                {
                    var sum = _pageItems.Sum(item => (int)(prop.GetValue(item) ?? 0));
                    _pageSums[col.Key] = sum.ToString();
                }
                else if (type == typeof(int?))
                {
                    var sum = _pageItems.Sum(item => (int?)(prop.GetValue(item)) ?? 0);
                    _pageSums[col.Key] = sum.ToString();
                }
                else if (type == typeof(decimal) || type == typeof(decimal?))
                {
                    // 页脚 = 当前页每行显示值（逐行向零截断为整数）相加
                    _pageSums[col.Key] = PageSumHelper.SumTruncatedInt(_pageItems, prop);
                }
            }
            catch
            {
                // ignore individual column sum errors
            }
        }
    }

    private string RenderFooterCell(ColumnDef col)
    {
        if (_pageSums.TryGetValue(col.Key, out var sum))
            return sum;
        return "-";
    }

    // ========== 服务端数据加载 ==========

    private async Task<TableData<OutsourceRecoveryDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            // 首次加载覆盖页码（MudTable 初始化时始终传 page=0）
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

            var sortCol = _allColumns.FirstOrDefault(c => c.Key == sortColumn);
            var sortBy = sortCol?.SortKey ?? sortColumn ?? "recoverydate";
            var filtersJson = SerializeFilters();

            var result = await SectionOutsourceService.GetRecoveriesPagedAsync(
                pageIndex: state.Page + 1,
                pageSize: state.PageSize,
                keyword: string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                sortBy: sortBy,
                isDescending: sortDescending,
                recoveryDateFrom: DateTime.TryParse(_dateFrom, out var df) ? df : null,
                recoveryDateTo: DateTime.TryParse(_dateTo, out var dt) ? dt : null,
                filters: filtersJson
            );

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<OutsourceRecoveryDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                _totalCount = result.Data.TotalCount;
                _currentPageIndex = result.Data.PageIndex;
                ComputePageSums();
            }
            else
            {
                _pageItems = new();
                _totalCount = 0;
            }

            await SavePageStateAsync();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            _pageItems = new();
            _totalCount = 0;
        }

        return new TableData<OutsourceRecoveryDto>
        {
            Items = _pageItems,
            TotalItems = _totalCount
        };
    }

    private string? SerializeFilters()
    {
        if (_columnFilters.Count == 0) return null;
        var descriptors = new List<FilterDescriptor>();
        foreach (var kvp in _columnFilters)
        {
            if (kvp.Value.Count == 0) continue;
            // 空值哨兵 → IncludeNull=true 生成 OR IS NULL；仅勾选空值时用 isnull 操作符
            var hasNull = kvp.Value.Contains(FilterNull);
            var actualValues = kvp.Value.Where(v => v != FilterNull).ToList();
            if (hasNull)
            {
                descriptors.Add(actualValues.Count > 0
                    ? new FilterDescriptor { Field = kvp.Key, Operator = "in", Values = actualValues, IncludeNull = true }
                    : new FilterDescriptor { Field = kvp.Key, Operator = "isnull", IncludeNull = true });
            }
            else
            {
                descriptors.Add(new FilterDescriptor { Field = kvp.Key, Operator = "in", Values = actualValues });
            }
        }
        return descriptors.Count > 0 ? JsonSerializer.Serialize(descriptors) : null;
    }

    // ========== 筛选上下文加载（ExcelFilter 下拉选项） ==========

    private async Task LoadFilterContextsAsync()
    {
        try
        {
            var result = await SectionOutsourceService.GetRecoveryFilterContextsAsync();
            if (result.Success && result.Data != null)
            {
                BuildFilterContextOptions(result.Data);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载筛选上下文失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Warning);
        }
    }

    private void BuildFilterContextOptions(Dictionary<string, List<string>> filterContexts)
    {
        _filterContextOptions.Clear();
        foreach (var kvp in filterContexts)
        {
            _filterContextOptions[kvp.Key] = kvp.Value.Select(v => new ExcelFilterOption
            {
                Value = v,
                Display = kvp.Key switch
                {
                    "SectionName" or "CurrentSectionName" or "NextSectionName" or "PendingSectionName" => SectionDisplayHelper.GetSectionNameText(v),
                    "ProcessName" or "ProcessGroupName" or "CurrentGroupName" or "NextProcess" => ProcessDisplayHelper.GetProcessNameText(v),
                    _ => v
                },
                Count = 0
            }).ToList();
        }

        // 人员列补「空值」选项（历史数据多未填写，后端 DISTINCT 会过滤掉 NULL）
        if (!_filterContextOptions.TryGetValue("OperatorName", out var operatorOptions))
        {
            operatorOptions = new List<ExcelFilterOption>();
            _filterContextOptions["OperatorName"] = operatorOptions;
        }
        if (operatorOptions.All(o => o.Value != FilterNull))
            operatorOptions.Add(new ExcelFilterOption { Value = FilterNull, Display = "空值", Count = 0 });

        // 补充枚举列筛选选项（后端不返回枚举列 DISTINCT 值）
        foreach (var col in _allColumns)
        {
            if (col.FilterType == "enum" && col.EnumOptions != null && !_filterContextOptions.ContainsKey(col.Key))
            {
                _filterContextOptions[col.Key] = col.EnumOptions.Select(e => new ExcelFilterOption
                {
                    Value = e.Value,
                    Display = e.Display,
                    Count = 0
                }).ToList();
            }
        }

        // 补充布尔列筛选选项
        foreach (var col in _allColumns)
        {
            if (col.FilterType == "boolean" && !_filterContextOptions.ContainsKey(col.Key))
            {
                _filterContextOptions[col.Key] = DisplayHelper.GetBoolFilterOptions(col);
            }
        }
    }

    // ========== ExcelFilter 事件 ==========

    private async Task OnColumnFilterChanged(string fieldKey, HashSet<string> selectedValues)
    {
        if (selectedValues.Count > 0)
            _columnFilters[fieldKey] = selectedValues;
        else
            _columnFilters.Remove(fieldKey);
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }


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
        selectedIds.Clear();
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnDateFromChanged(string value)
    {
        _dateFrom = value ?? string.Empty;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnDateToChanged(string value)
    {
        _dateTo = value ?? string.Empty;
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
        await ColumnPrefs.SaveAsync(StorageKey, ColumnPrefsVersion, _allColumns);
    }

    private async Task ResetColumnDisplay()
    {
        _allColumns = GetAllColumnDefs();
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

        var saved = await ColumnPrefs.LoadAsync(StorageKey, ColumnPrefsVersion);
        if (saved.Count > 0)
        {
            // 按保存的顺序重新排列 _allColumns，同时恢复 Visible
            var reordered = new List<ColumnDef>();
            foreach (var savedCol in saved)
            {
                var match = _allColumns.FirstOrDefault(c => c.Key == savedCol.Key);
                if (match != null)
                {
                    match.Visible = savedCol.Visible;
                    reordered.Add(match);
                }
            }
            // 补充全新列（保存数据中没有的，如新增字段）追加到末尾
            foreach (var col in _allColumns)
            {
                if (!reordered.Any(c => c.Key == col.Key))
                    reordered.Add(col);
            }
            _allColumns = reordered;
        }

        // 恢复排序/筛选状态
        var savedState = await PageState.LoadAsync("outsourcerecoveries");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "recoverydate";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
            _restoredPageIndex = savedState.PageIndex;
            if (savedState.Extras?.ContainsKey("columnFilters") == true)
            {
                try
                {
                    var raw = savedState.Extras["columnFilters"];
                    var dict = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(raw);
                    if (dict != null)
                        _columnFilters = dict.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value));
                }
                catch { }
            }
            if (savedState.Extras?.TryGetValue("dateFrom", out var dateFrom) == true)
                _dateFrom = dateFrom ?? string.Empty;
            if (savedState.Extras?.TryGetValue("dateTo", out var dateTo) == true)
                _dateTo = dateTo ?? string.Empty;
        }

        // 状态恢复后重新加载表格数据（首次渲染时 ServerData 可能已用默认值加载）
        if (savedState != null && table != null)
            await table.ReloadServerData();

        // 加载筛选上下文
        await LoadFilterContextsAsync();
        await LoadOperatorCandidatesAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            await JS.InvokeVoidAsync("initGroupHeaders", "#outsource-recoveries-list-table");
        }
        catch { }

        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#outsource-recoveries-list-table"))
                _isArrowNavSetup = false;
        }
    }

    // ========== 单元格渲染 ==========

    /// <summary>
    /// 是否多工段区间：起始与截止不同才显示「起始 → 截止」；
    /// 单工段时服务端已把截止归一到起始，故仍显示单值。
    /// </summary>
    private static bool IsMultiSectionRange(OutsourceRecoveryDto item)
        => (!string.IsNullOrWhiteSpace(item.StartSectionName)
                && !string.Equals(item.StartSectionName, item.SectionName, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(item.StartProcessName)
                && !string.Equals(item.StartProcessName, item.ProcessName, StringComparison.OrdinalIgnoreCase));

    private RenderFragment RenderCell(OutsourceRecoveryDto item, ColumnDef col) => builder =>
    {
        var isEditing = _editingIds.Contains(item.Id);
        var cache = isEditing ? _editCache.GetValueOrDefault(item.Id) : null;

        if (isEditing && cache != null)
        {
            switch (col.Key)
            {
                case "RecoveryDate":
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "Class", "compact-input");
                    builder.AddAttribute(5, "Placeholder", "yyyy-MM-dd");
                    builder.AddAttribute(6, "Value", cache.RecoveryDateText);
                    builder.AddAttribute(7, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.RecoveryDateText = v));
                    builder.CloseComponent();
                    return;
                case "RecoveryQuantity":
                    RenderEditIntField(builder, cache.RecoveryQuantity, v => cache.RecoveryQuantity = v);
                    return;
                case "RecoveryWeight":
                    RenderEditDecimalField(builder, cache.RecoveryWeight, v => cache.RecoveryWeight = v);
                    return;
                case "UnprocessedQuantity":
                    RenderEditIntField(builder, cache.UnprocessedQuantity, v => cache.UnprocessedQuantity = v);
                    return;
                case "UnprocessedWeight":
                    RenderEditDecimalField(builder, cache.UnprocessedWeight, v => cache.UnprocessedWeight = v);
                    return;
                case "OperatorName":
                    builder.OpenComponent<MudAutocomplete<string>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "CoerceValue", true);
                    builder.AddAttribute(5, "ResetValueOnEmptyText", false);
                    builder.AddAttribute(6, "Class", "compact-input");
                    builder.AddAttribute(7, "SearchFunc", (Func<string?, Task<IEnumerable<string>>>)SearchOperatorAsync);
                    builder.AddAttribute(8, "Value", cache.OperatorName);
                    builder.AddAttribute(9, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.OperatorName = v));
                    builder.CloseComponent();
                    return;
                case "Remark":
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "Class", "compact-input");
                    builder.AddAttribute(5, "Value", cache.Remark);
                    builder.AddAttribute(6, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.Remark = v));
                    builder.CloseComponent();
                    return;
            }
        }

        switch (col.Key)
        {
            case "RecoveryDate":
                builder.AddContent(0, item.RecoveryDate.ToString("yyyy-MM-dd"));
                break;
            case "RecoveryQuantity":
                builder.AddContent(0, item.RecoveryQuantity ?? 0);
                break;
            case "RecoveryWeight":
                builder.AddContent(0, $"{(int)(item.RecoveryWeight ?? 0)}");
                break;
            case "UnprocessedQuantity":
                builder.AddContent(0, item.UnprocessedQuantity ?? 0);
                break;
            case "UnprocessedWeight":
                builder.AddContent(0, $"{(int)(item.UnprocessedWeight ?? 0)}");
                break;
            case "OperatorName":
                builder.AddContent(0, MES.Core.Helpers.OperatorNameHelper.ToNamesOnly(item.OperatorName));
                break;
            case "Remark":
                builder.AddContent(0, item.Remark ?? "");
                break;
            case "DataSource":
                builder.AddContent(0, DisplayHelper.GetDataSourceText(item.DataSource));
                break;
            case "UpdatedTime":
                builder.AddContent(0, item.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));
                break;
            case "ProductionBatchNo":
                // 生产批号 → 弹「批次执行进度」（不跳批次详情页）
                ProgressLinkHelper.RenderBatch(builder, item.ProductionBatchId, item.ProductionBatchNo);
                break;
            case "OutsourceVendor":
                builder.AddContent(0, item.OutsourceVendor ?? "");
                break;
            case "ProcessName":
                builder.AddContent(0, IsMultiSectionRange(item)
                    ? $"{ProcessDisplayHelper.GetProcessNameText(item.StartProcessName ?? "")} → {ProcessDisplayHelper.GetProcessNameText(item.ProcessName ?? "")}"
                    : ProcessDisplayHelper.GetProcessNameText(item.ProcessName));
                break;
            case "SectionName":
                builder.AddContent(0, IsMultiSectionRange(item)
                    ? $"{SectionDisplayHelper.GetSectionNameText(item.StartSectionName ?? "")} → {SectionDisplayHelper.GetSectionNameText(item.SectionName ?? "")}"
                    : SectionDisplayHelper.GetSectionNameText(item.SectionName ?? ""));
                break;
            case "ManufacturingSpec":
                builder.AddContent(0, DisplayHelper.FormatSpecification(item.ManufacturingSpec ?? ""));
                break;
            case "OutsourceSpec":
                builder.AddContent(0, item.OutsourceSpec ?? "");
                break;
            case "SendQuantity":
                builder.AddContent(0, DisplayHelper.FormatNullableInt(item.SendQuantity));
                break;
            case "SendWeight":
                builder.AddContent(0, $"{(int)(item.SendWeight ?? 0)}");
                break;
            case "TagNo":
                builder.AddContent(0, item.TagNo ?? "");
                break;
            case "PlantGrade":
                builder.AddContent(0, item.PlantGrade ?? "");
                break;
            default:
                builder.AddContent(0, "");
                break;
        }
    };

    private void RenderEditIntField(RenderTreeBuilder builder, int? value, Action<int?> onChanged)
    {
        builder.OpenComponent<MudNumericField<int?>>(0);
        builder.AddAttribute(1, "Dense", true);
        builder.AddAttribute(2, "Variant", Variant.Outlined);
        builder.AddAttribute(3, "Size", Size.Small);
        builder.AddAttribute(4, "HideSpinButtons", true);
        builder.AddAttribute(5, "Class", "compact-input");
        builder.AddAttribute(6, "Value", value);
        builder.AddAttribute(7, "ValueChanged", EventCallback.Factory.Create<int?>(this, onChanged));
        builder.CloseComponent();
    }

    private void RenderEditDecimalField(RenderTreeBuilder builder, decimal? value, Action<decimal?> onChanged)
    {
        builder.OpenComponent<MudNumericField<decimal?>>(0);
        builder.AddAttribute(1, "Dense", true);
        builder.AddAttribute(2, "Variant", Variant.Outlined);
        builder.AddAttribute(3, "Size", Size.Small);
        builder.AddAttribute(4, "HideSpinButtons", true);
        builder.AddAttribute(5, "Format", "G29");
        builder.AddAttribute(6, "Class", "compact-input");
        builder.AddAttribute(7, "Value", value);
        builder.AddAttribute(8, "ValueChanged", EventCallback.Factory.Create<decimal?>(this, onChanged));
        builder.CloseComponent();
    }

    private void StartEdit(OutsourceRecoveryDto item)
    {
        _editingIds.Add(item.Id);
        _editCache[item.Id] = new EditCache
        {
            RecoveryDateText = item.RecoveryDate.ToString("yyyy-MM-dd"),
            RecoveryQuantity = item.RecoveryQuantity,
            RecoveryWeight = item.RecoveryWeight,
            UnprocessedQuantity = item.UnprocessedQuantity,
            UnprocessedWeight = item.UnprocessedWeight,
            OperatorName = item.OperatorName,
            Remark = item.Remark
        };
        StateHasChanged();
    }

    private void CancelEdit(OutsourceRecoveryDto item)
    {
        _editingIds.Remove(item.Id);
        _editCache.Remove(item.Id);
        StateHasChanged();
    }

    private async Task SaveEdit(OutsourceRecoveryDto item)
    {
        var cache = _editCache.GetValueOrDefault(item.Id);
        if (cache == null) return;

        if (!DateTime.TryParse(cache.RecoveryDateText, out var recoveryDate))
        {
            Snackbar.Add("回收日期格式无效（请用 yyyy-MM-dd）", Severity.Error);
            return;
        }

        _isSaving = true;
        try
        {
            var result = await SectionOutsourceService.UpdateRecoveryAsync(item.Id, new UpdateOutsourceRecoveryRequest
            {
                RecoveryDate = recoveryDate,
                RecoveryQuantity = cache.RecoveryQuantity,
                RecoveryWeight = cache.RecoveryWeight,
                UnprocessedQuantity = cache.UnprocessedQuantity,
                UnprocessedWeight = cache.UnprocessedWeight,
                OperatorName = cache.OperatorName,
                Remark = cache.Remark
            });

            if (result.Success)
            {
                Snackbar.Add("保存成功", Severity.Success);
                _editingIds.Remove(item.Id);
                _editCache.Remove(item.Id);
                if (table != null) await table.ReloadServerData();
            }
            else
            {
                Snackbar.Add(result.Message, Severity.Error);
            }
        }
        finally
        {
            _isSaving = false;
            StateHasChanged();
        }
    }

    // ========== 删除 ==========

    private async Task DeleteItem(OutsourceRecoveryDto item)
    {
        var dialog = await DialogService.ShowAsync<ConfirmDialog>("确认删除", new DialogParameters
        {
            ["ContentText"] = $"确定要删除 {item.RecoveryDate:yyyy-MM-dd} 的回收记录吗？",
            ["ConfirmText"] = "删除"
        });

        var result = await dialog.Result;
        if (result.Canceled) return;

        var response = await SectionOutsourceService.DeleteRecoveryAsync(item.Id);
        if (response.Success)
        {
            Snackbar.Add("删除成功", Severity.Success);
            if (table != null) await table.ReloadServerData();
            await LoadFilterContextsAsync();
        }
        else
        {
            Snackbar.Add(response.Message, Severity.Error);
        }
    }

    // ========== 打印 ==========

    private async Task PrintSelected()
    {
        if (!selectedIds.Any()) return;

        var columns = _visibleColumns
            .Select(c => new PrintColumnDef
            {
                Key = c.Key,
                Label = c.Label
            })
            .ToList();

        var request = new RecoveryPrintBatchRequest { Ids = selectedIds.ToArray(), Columns = columns };
        var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.SectionOutsource}/recoveries/print-selected-file";
        var json = JsonSerializer.Serialize(request);
        Snackbar.Add("正在生成PDF...", Severity.Info);
        await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
    }

    // ========== 分组渲染 ==========

    private class GroupHeaderInfo
    {
        public int GroupKey { get; init; }
        public string GroupName { get; init; } = "";
        public int TotalWidth { get; init; }
        public int ColumnCount { get; init; }
        public string CssClass { get; init; } = "";
    }

    private List<GroupHeaderInfo> GetGroupHeaders()
    {
        var result = new List<GroupHeaderInfo>();

        // 选择列占位（40px），对齐表格最左侧的 checkbox 列
        result.Add(new GroupHeaderInfo
        {
            GroupKey = 0,
            GroupName = "",
            TotalWidth = 40,
            ColumnCount = 0,
            CssClass = ""
        });

        int? lastKey = null;
        int totalWidth = 0;
        var groupKey = 0;
        var groupName = "";
        var count = 0;

        foreach (var col in _visibleColumns)
        {
            var gk = col.GroupKey ?? 0;
            if (lastKey.HasValue && gk != lastKey.Value)
            {
                if (count > 0)
                {
                    result.Add(new GroupHeaderInfo
                    {
                        GroupKey = groupKey,
                        GroupName = groupName,
                        TotalWidth = totalWidth,
                        ColumnCount = count,
                        CssClass = GetHeaderGroupCss(groupKey, true)
                    });
                }
                totalWidth = 0;
                count = 0;
            }
            groupKey = gk;
            groupName = col.GroupName ?? "";
            totalWidth += int.TryParse(col.Width, out var w) ? w : 100;
            count++;
            lastKey = gk;
        }
        if (count > 0)
        {
            result.Add(new GroupHeaderInfo
            {
                GroupKey = groupKey,
                GroupName = groupName,
                TotalWidth = totalWidth,
                ColumnCount = count,
                CssClass = GetHeaderGroupCss(groupKey, true)
            });
        }

        // 操作列占位，对齐表格最右侧的操作按钮列
        result.Add(new GroupHeaderInfo
        {
            GroupKey = 0,
            GroupName = "",
            TotalWidth = 90,
            ColumnCount = 0,
            CssClass = ""
        });

        return result;
    }

    private static string GetHeaderGroupCss(int? groupKey, bool isGroupStart)
    {
        var cls = groupKey switch
        {
            1 => "col-g1",
            2 => "col-g2",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start";
        return cls;
    }

    private static string GetCellGroupCss(int? groupKey, bool isGroupStart)
    {
        var cls = groupKey switch
        {
            1 => "col-g1-cell",
            2 => "col-g2-cell",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    /// <summary>单元格对齐：数值类字段数据格居中，文本类字段靠左（表头保持原样）。</summary>
    private static string GetAlignClass(ColumnDef col) => col.Key switch
    {
        "SendQuantity" or "SendWeight" or
        "RecoveryQuantity" or "RecoveryWeight" or
        "UnprocessedQuantity" or "UnprocessedWeight" => "text-center",
        _ => ""
    };

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        if (!string.IsNullOrEmpty(_dateFrom)) extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrEmpty(_dateTo)) extras["dateTo"] = _dateTo;
        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPageIndex,
            Extras = extras
        };
        await PageState.SaveAsync("outsourcerecoveries", state);
    }
}
