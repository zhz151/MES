using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Order;
using MES.Core.Models;
using MES.Shared.Constants;
using System.Text.Json;

namespace MES.Blazor.Pages.Batches;

/// <summary>
/// 轧拉坯称重（表检后、下个生产模式变形前的人工点支数 + 整包称重）
/// </summary>
public partial class BatchWeighings
{
    private MudTable<BatchWeighingDto>? table;
    private List<BatchWeighingDto> _pageItems = new();

    // 选中状态（批量打印）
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
    private HashSet<int> selectedIds = new();
    private int _totalCount;
    private bool _isArrowNavSetup;

    private int _currentPageIndex;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private bool _isSaving;

    private string _searchKeyword = string.Empty;
    private string _weighDateFrom = string.Empty;
    private string _weighDateTo = string.Empty;

    private string sortColumn = "weighdate";
    private bool sortDescending = true;

    // ========== 分页汇总 ==========
    private Dictionary<string, string> _pageSums = new();

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // 空值筛选哨兵（与 ExcelFilter 组件/后端 QueryableExtensions 约定一致）
    private const string FilterNull = "__EXCEL_FILTER_NULL__";

    // ========== 内联编辑 ==========
    private readonly HashSet<int> _editingIds = new();
    private readonly Dictionary<int, EditCache> _editCache = new();

    // ========== 称重人候选（报工职责=称重；无人配置该职责时回退全员；搜索并入全部启用员工） ==========
    private List<string> _weighManNames = new();
    private List<string> _allActiveNames = new();

    private async Task LoadWeighManCandidatesAsync()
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

        var r = await EmployeeService.GetByDutyAsync(ReportDutyKeys.Weighing);
        var list = r.Success && r.Data is { Count: > 0 } ? r.Data : allEmp;
        _weighManNames = list
            .Select(e => e.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private Task<IEnumerable<string>> SearchWeighManAsync(string? value, CancellationToken ct)
    {
        var term = value?.Trim();
        if (string.IsNullOrWhiteSpace(term))
            return Task.FromResult<IEnumerable<string>>(_weighManNames);
        var filtered = _weighManNames
            .Where(n => n.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToList();
        // 下拉打开时 value 就是当前已保存姓名：精确命中本人一项时仍返回全部候选，便于改选职责内其他人
        if (filtered.Count == 1 && string.Equals(filtered[0], term, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult<IEnumerable<string>>(_weighManNames);
        // 关键字再并入全部启用员工命中项（允许临时支援的非本职责人员被搜到）
        var seen = filtered.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var n in _allActiveNames)
        {
            if (n.Contains(term, StringComparison.OrdinalIgnoreCase) && seen.Add(n))
                filtered.Add(n);
        }
        // 原值为档案外姓名时过滤为空，仍展示全部候选，保证可重新选人
        return Task.FromResult<IEnumerable<string>>(filtered.Count > 0 ? filtered : _weighManNames);
    }

    private sealed class EditCache
    {
        public int Quantity { get; set; }
        public decimal Weight { get; set; }
        public string WeighDate { get; set; } = "";
        public string? WeighMan { get; set; }
        public string? Remark { get; set; }
    }

    // ========== 列定义 ==========

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    private const string StorageKey = "batch-weighings";
    // 2026-12-13：订单号默认隐藏 → v4 抬到 v5
    private const string ColumnPrefsVersion = "v5";

    /// <summary>
    /// 列定义（顺序 = 用户指定：称重日期 → 称重人 → 生产批号 → 挂牌号 → 工单号 → 订单号 →
    /// 生产模式 → 工厂牌号 → 规格 → 支数 → 重量 → 理论单重 → 备注 → 附加照片 → 下生产模式 → 下模式规格）
    /// </summary>
    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        new() { Key = "WeighDate",           Label = "称重日期",   SortKey = "weighdate",            FilterType = "date",   Width = "120" },
        new() { Key = "WeighMan",            Label = "称重人",     SortKey = "weighman",             FilterType = "string", Width = "60" },
        new() { Key = "ProductionBatchNo",   Label = "生产批号",   SortKey = "productionbatchno",    FilterType = "string", Width = "70" },
        new() { Key = "TagNo",               Label = "挂牌号",     SortKey = "tagno",                FilterType = "string", Width = "60" },
        new() { Key = "WorkOrderNo",         Label = "工单号",     SortKey = "workorderno",          FilterType = "string", Width = "120" },
        // 订单号默认隐藏（可在列选择器中手动打开）
        new() { Key = "SalesOrderNo",        Label = "订单号",     SortKey = "salesorderno",         FilterType = "string", Width = "90", Visible = false },
        new() { Key = "WeighProcessName",    Label = "生产模式",   SortKey = "weighprocessname",     FilterType = "string", Width = "60" },
        new() { Key = "PlantGrade",          Label = "工厂牌号",   SortKey = "plantgrade",           FilterType = "string", Width = "60" },
        new() { Key = "WeighProcessSpec",    Label = "规格",       SortKey = "weighprocessspec",     FilterType = "string", Width = "60" },
        new() { Key = "Quantity",            Label = "支数",       SortKey = "quantity",                                   Width = "60" },
        new() { Key = "Weight",              Label = "重量(kg)",   SortKey = "weight",                                     Width = "80" },
        // 派生列（= Weight ÷ Quantity，实体无属性）→ 仅可排序，不提供列筛选
        new() { Key = "UnitWeight",           Label = "理论单重",   SortKey = "unitweight",                                 Width = "60" },
        new() { Key = "Remark",              Label = "备注",       SortKey = "remark",               FilterType = "string", Width = "160" },
        new() { Key = "AttachmentCount",     Label = "附加照片",                                                    Width = "60" },
        new() { Key = "ProcessName",         Label = "下生产模式", SortKey = "processname",          FilterType = "string", Width = "80" },
        new() { Key = "ManufacturingSpec",   Label = "下模式规格", SortKey = "manufacturingspec",    FilterType = "string", Width = "80" },
        // ===== 可选（默认隐藏） =====
        new() { Key = "DeformationSections", Label = "下模式变形工段",                                             Width = "60", Visible = false },
        new() { Key = "SequenceNumber",      Label = "下模式序号", SortKey = "sequencenumber",                     Width = "60", Visible = false },
        new() { Key = "DataSource",          Label = "数据来源",   SortKey = "datasource",          FilterType = "enum", Width = "60", Visible = false,
            EnumOptions = DisplayHelper.GetDataSourceOptions() },
        new() { Key = "UpdatedTime",         Label = "更新时间",   SortKey = "updatedtime",                        Width = "120", Visible = false },
    };

    // ========== 分页汇总计算 ==========

    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_pageItems.Count == 0) return;

        _pageSums["Quantity"] = _pageItems.Sum(i => i.Quantity).ToString();
        _pageSums["Weight"] = DisplayHelper.FormatWeight1(_pageItems.Sum(i => i.Weight));
    }

    private string RenderFooterCell(ColumnDef col)
        => _pageSums.TryGetValue(col.Key, out var sum) ? sum : "-";

    // ========== 服务端数据加载 ==========

    private async Task<TableData<BatchWeighingDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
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
            var sortBy = sortCol?.SortKey ?? sortColumn ?? "weighdate";

            var result = await BatchWeighingSvc.GetPagedAsync(
                pageIndex: state.Page + 1,
                pageSize: state.PageSize,
                keyword: string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                sortBy: sortBy,
                isDescending: sortDescending,
                weighDateFrom: DateTime.TryParse(_weighDateFrom, out var wf) ? wf : null,
                weighDateTo: DateTime.TryParse(_weighDateTo, out var wt) ? wt : null,
                filters: SerializeFilters());

            // 竞态保护：丢弃过期请求结果
            if (version != _loadVersion)
                return new TableData<BatchWeighingDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                _totalCount = result.Data.TotalCount;
                _currentPageIndex = result.Data.PageIndex;
                ComputePageSums();
                BuildFilterContextOptions();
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

        return new TableData<BatchWeighingDto> { Items = _pageItems, TotalItems = _totalCount };
    }

    private string? SerializeFilters()
    {
        if (_columnFilters.Count == 0) return null;
        var descriptors = new List<FilterDescriptor>();
        foreach (var kv in _columnFilters)
        {
            if (kv.Value.Count == 0) continue;
            // 空值哨兵 → IncludeNull=true 生成 OR IS NULL；仅勾选空值时用 isnull 操作符
            var hasNull = kv.Value.Contains(FilterNull);
            var actualValues = kv.Value.Where(v => v != FilterNull).ToList();
            if (hasNull)
            {
                descriptors.Add(actualValues.Count > 0
                    ? new FilterDescriptor { Field = kv.Key, Operator = "in", Values = actualValues, IncludeNull = true }
                    : new FilterDescriptor { Field = kv.Key, Operator = "isnull", IncludeNull = true });
            }
            else
            {
                descriptors.Add(new FilterDescriptor { Field = kv.Key, Operator = "in", Values = actualValues });
            }
        }
        return descriptors.Count > 0 ? JsonSerializer.Serialize(descriptors) : null;
    }

    // ========== 筛选上下文 ==========

    private void BuildFilterContextOptions()
    {
        _filterContextOptions.Clear();

        // 后端未提供 filter-contexts 端点：生产批号/工单号/订单号取当前页值兜底，其余列由 ExcelFilter 手工输入
        // 称重日期列：daterange 文本筛选另有入口，此处补列筛选日期选项（yyyy-MM-dd，后端 ApplyFilters 按日匹配）
        foreach (var col in _allColumns.Where(c => c.FilterType == "date"))
        {
            if (col.Key == "WeighDate")
            {
                _filterContextOptions[col.Key] = _pageItems
                    .Select(i => i.WeighDate.ToString("yyyy-MM-dd"))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(v => v)
                    .Select(v => new ExcelFilterOption { Value = v, Display = v, Count = 0 })
                    .ToList();
            }
        }

        foreach (var col in _allColumns.Where(c => c.FilterType == "string"))
        {
            var values = _pageItems
                .Select(i => col.Key switch
                {
                    "ProductionBatchNo" => i.ProductionBatchNo,
                    "WorkOrderNo" => i.WorkOrderNo,
                    "SalesOrderNo" => i.SalesOrderNo,
                    "WeighProcessName" => i.WeighProcessName,
                    "WeighProcessSpec" => i.WeighProcessSpec,
                    "ProcessName" => i.ProcessName,
                    "ManufacturingSpec" => i.ManufacturingSpec,
                    "PlantGrade" => i.PlantGrade,
                    "TagNo" => i.TagNo,
                    "WeighMan" => i.WeighMan,
                    "Remark" => i.Remark,
                    _ => null
                })
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // 称重人：职责候选名单 ∪ 当前页值（避免选项随翻页/筛选收缩），并补「空值」项（历史数据多为空）
            if (col.Key == "WeighMan")
            {
                values = values
                    .Concat(_weighManNames)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                _filterContextOptions[col.Key] = values
                    .Select(v => new ExcelFilterOption { Value = v!, Display = v!, Count = 0 })
                    .Append(new ExcelFilterOption { Value = FilterNull, Display = "空值", Count = 0 })
                    .ToList();
                continue;
            }

            _filterContextOptions[col.Key] = values
                .Select(v => new ExcelFilterOption
                {
                    Value = v!,
                    Display = col.Key is "WeighProcessName" or "ProcessName" ? ProcessDisplayHelper.GetProcessNameText(v!) : v!,
                    Count = 0
                })
                .ToList();
        }
    }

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
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnWeighDateFromChanged(string value)
    {
        _weighDateFrom = value ?? string.Empty;
        _resetToFirstPage = true;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnWeighDateToChanged(string value)
    {
        _weighDateTo = value ?? string.Empty;
        _resetToFirstPage = true;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 列选择 ==========

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    private async Task SaveColumnPrefs()
        => await ColumnPrefs.SaveAsync(StorageKey, ColumnPrefsVersion, _allColumns);

    private async Task ResetColumnDisplay()
    {
        var defaults = GetAllColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns);
        _allColumns = defaults;
        await SaveColumnPrefs();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 内联编辑 ==========

    private void StartEdit(BatchWeighingDto item)
    {
        _editingIds.Add(item.Id);
        _editCache[item.Id] = new EditCache
        {
            Quantity = item.Quantity,
            Weight = item.Weight,
            WeighDate = item.WeighDate.ToString("yyyy-MM-dd"),
            WeighMan = item.WeighMan,
            Remark = item.Remark
        };
    }

    private void CancelEdit(BatchWeighingDto item)
    {
        _editingIds.Remove(item.Id);
        _editCache.Remove(item.Id);
    }

    private async Task SaveEdit(BatchWeighingDto item)
    {
        if (!_editCache.TryGetValue(item.Id, out var cache)) return;

        if (cache.Quantity <= 0)
        {
            Snackbar.Add("坯料支数必须大于 0", Severity.Error);
            return;
        }
        if (cache.Weight <= 0)
        {
            Snackbar.Add("坯料重量必须大于 0", Severity.Error);
            return;
        }
        if (!DateTime.TryParse(cache.WeighDate, out var weighDate))
        {
            Snackbar.Add("称重日期格式无效（请用 yyyy-MM-dd）", Severity.Error);
            return;
        }

        _isSaving = true;
        StateHasChanged();
        try
        {
            var result = await BatchWeighingSvc.UpdateAsync(item.Id, new UpdateBatchWeighingRequest
            {
                Quantity = cache.Quantity,
                Weight = cache.Weight,
                WeighDate = weighDate,
                WeighMan = cache.WeighMan,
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

    private async Task DeleteItem(BatchWeighingDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
        {
            ["ContentText"] = $"确定要删除生产批号 \"{item.ProductionBatchNo}\" 在「{ProcessDisplayHelper.GetProcessNameText(item.WeighProcessName)}」完成后的称重记录吗？\n\n删除后数据将不可恢复！",
            ["ConfirmText"] = "确认删除",
            ["Color"] = Color.Error
        });
        var dialogResult = await dialog.Result;
        if (dialogResult.Canceled) return;

        try
        {
            var result = await BatchWeighingSvc.DeleteAsync(item.Id);
            if (result.Success)
            {
                Snackbar.Add("删除成功", Severity.Success);
                if (table != null) await table.ReloadServerData();
            }
            else
            {
                Snackbar.Add(result.Message ?? "删除失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"删除失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        await LoadWeighManCandidatesAsync();
        _allColumns = GetAllColumnDefs();

        var saved = await ColumnPrefs.LoadAsync(StorageKey, ColumnPrefsVersion);
        if (saved.Count > 0)
        {
            var reordered = new List<ColumnDef>();
            foreach (var savedCol in saved)
            {
                var match = _allColumns.FirstOrDefault(c => c.Key == savedCol.Key);
                if (match != null)
                {
                    match.Visible = savedCol.Visible;
                    match.UserWidth = savedCol.UserWidth;
                    reordered.Add(match);
                }
            }
            foreach (var col in _allColumns)
            {
                if (!reordered.Any(c => c.Key == col.Key))
                    reordered.Add(col);
            }
            _allColumns = reordered;
        }

        var savedState = await PageState.LoadAsync("batchweighings");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "weighdate";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
            _restoredPageIndex = savedState.PageIndex;
            if (savedState.Extras?.ContainsKey("columnFilters") == true)
            {
                try
                {
                    var dict = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(savedState.Extras["columnFilters"]);
                    if (dict != null)
                        _columnFilters = dict.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value));
                }
                catch { }
            }
            if (savedState.Extras?.TryGetValue("weighDateFrom", out var wf) == true)
                _weighDateFrom = wf ?? string.Empty;
            if (savedState.Extras?.TryGetValue("weighDateTo", out var wt) == true)
                _weighDateTo = wt ?? string.Empty;
        }

        if (savedState != null && table != null)
            await table.ReloadServerData();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            await JS.InvokeVoidAsync("initGroupHeaders", "#batch-weighings-list-table");
        }
        catch { }

        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#batch-weighings-list-table"))
                _isArrowNavSetup = false;
        }
    }

    // ========== 单元格渲染 ==========

    private RenderFragment RenderCell(BatchWeighingDto item, ColumnDef col) => builder =>
    {
        if (_editingIds.Contains(item.Id) && _editCache.TryGetValue(item.Id, out var cache))
        {
            switch (col.Key)
            {
                case "Quantity":
                    builder.OpenComponent<MudNumericField<int>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.AddAttribute(5, "Value", cache.Quantity);
                    builder.AddAttribute(6, "ValueChanged", EventCallback.Factory.Create<int>(this, v => cache.Quantity = v));
                    builder.CloseComponent();
                    return;
                case "Weight":
                    builder.OpenComponent<MudNumericField<decimal>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "HideSpinButtons", true);
                    builder.AddAttribute(5, "Format", "G29");
                    builder.AddAttribute(6, "Value", cache.Weight);
                    builder.AddAttribute(7, "ValueChanged", EventCallback.Factory.Create<decimal>(this, v => cache.Weight = v));
                    builder.CloseComponent();
                    return;
                case "WeighDate":
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "Placeholder", "yyyy-MM-dd");
                    builder.AddAttribute(5, "Value", cache.WeighDate);
                    builder.AddAttribute(6, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.WeighDate = v));
                    builder.CloseComponent();
                    return;
                case "WeighMan":
                    builder.OpenComponent<MudAutocomplete<string>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "CoerceValue", true);
                    builder.AddAttribute(5, "ResetValueOnEmptyText", false);
                    builder.AddAttribute(6, "SearchFuncWithCancel", (Func<string?, CancellationToken, Task<IEnumerable<string>>>)SearchWeighManAsync);
                    builder.AddAttribute(7, "Value", cache.WeighMan);
                    builder.AddAttribute(8, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.WeighMan = v));
                    builder.CloseComponent();
                    return;
                case "Remark":
                    builder.OpenComponent<MudTextField<string>>(0);
                    builder.AddAttribute(1, "Dense", true);
                    builder.AddAttribute(2, "Variant", Variant.Outlined);
                    builder.AddAttribute(3, "Size", Size.Small);
                    builder.AddAttribute(4, "Value", cache.Remark);
                    builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.Remark = v));
                    builder.CloseComponent();
                    return;
            }
        }

        switch (col.Key)
        {
            case "ProductionBatchNo":
                // 生产批号 → 弹「批次执行进度」（不跳批次详情页）
                ProgressLinkHelper.RenderBatch(builder, item.ProductionBatchId, item.ProductionBatchNo);
                break;
            case "WorkOrderNo":
                // 工单号 → 弹「工单进度树」（缺订单号时自动降级为纯文本）
                ProgressLinkHelper.RenderWorkOrder(builder, item.WorkOrderNo, item.SalesOrderNo);
                break;
            case "SalesOrderNo":
                // 订单号 → 弹「订单进度树」
                ProgressLinkHelper.RenderSalesOrder(builder, item.SalesOrderNo);
                break;
            case "WeighProcessName":
                builder.AddContent(0, ProcessDisplayHelper.GetProcessNameText(item.WeighProcessName));
                break;
            case "WeighProcessSpec":
                builder.AddContent(0, DisplayHelper.FormatSpecification(item.WeighProcessSpec ?? ""));
                break;
            case "ProcessName":
                builder.AddContent(0, ProcessDisplayHelper.GetProcessNameText(item.ProcessName));
                break;
            case "ManufacturingSpec":
                builder.AddContent(0, DisplayHelper.FormatSpecification(item.ManufacturingSpec ?? ""));
                break;
            case "DeformationSections":
                builder.AddContent(0, string.Join("、", item.DeformationSections));
                break;
            case "PlantGrade":
                builder.AddContent(0, item.PlantGrade ?? "");
                break;
            case "TagNo":
                builder.AddContent(0, item.TagNo ?? "");
                break;
            case "SequenceNumber":
                builder.AddContent(0, item.SequenceNumber);
                break;
            case "Quantity":
                builder.AddContent(0, item.Quantity.ToString());
                break;
            case "Weight":
                builder.AddContent(0, DisplayHelper.FormatWeight1(item.Weight));
                break;
            case "UnitWeight":
                builder.AddContent(0, DisplayHelper.FormatWeight1(item.UnitWeight));
                break;
            case "AttachmentCount":
                builder.OpenComponent<MudIconButton>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Icon", Icons.Material.Filled.PhotoCamera);
                builder.AddAttribute(3, "Title", item.AttachmentCount > 0 ? $"照片（{item.AttachmentCount} 张）" : "照片");
                builder.AddAttribute(4, "OnClick", EventCallback.Factory.Create<MouseEventArgs>(this, () => ShowPhotosAsync(item)));
                builder.CloseComponent();
                if (item.AttachmentCount > 0)
                    builder.AddContent(5, item.AttachmentCount.ToString());
                break;
            case "WeighDate":
                builder.AddContent(0, item.WeighDate.ToString("yyyy-MM-dd"));
                break;
            case "WeighMan":
                builder.AddContent(0, MES.Core.Helpers.OperatorNameHelper.ToNamesOnly(item.WeighMan));
                break;
            case "Remark":
                CellClampHelper.AddClampedText(builder, item.Remark);
                break;
            case "DataSource":
                builder.AddContent(0, DisplayHelper.GetDataSourceText(item.DataSource));
                break;
            case "UpdatedTime":
                builder.AddContent(0, item.UpdatedTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
                break;
            default:
                builder.AddContent(0, "");
                break;
        }
    };

    // ========== 分组渲染 ==========

    private class GroupHeaderInfo
    {
        public int GroupKey { get; init; }
        public string GroupName { get; init; } = "";
        public int TotalWidth { get; init; }
        public string CssClass { get; init; } = "";
    }

    private List<GroupHeaderInfo> GetGroupHeaders() => BuildGroupHeaders(_visibleColumns);

    private static List<GroupHeaderInfo> BuildGroupHeaders(List<ColumnDef> columns)
    {
        var result = new List<GroupHeaderInfo>();
        int? lastKey = null;
        int totalWidth = 0;
        var groupKey = 0;
        var groupName = "";
        var count = 0;

        foreach (var col in columns)
        {
            var gk = col.GroupKey ?? 0;
            if (lastKey.HasValue && gk != lastKey.Value && count > 0)
            {
                result.Add(new GroupHeaderInfo
                {
                    GroupKey = groupKey,
                    GroupName = groupName,
                    TotalWidth = totalWidth,
                    CssClass = GetHeaderGroupCss(groupKey, true)
                });
                totalWidth = 0;
                count = 0;
            }
            groupKey = gk;
            groupName = col.GroupName ?? "";
            totalWidth += col.GetEffectiveWidthPx(100);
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
                CssClass = GetHeaderGroupCss(groupKey, true)
            });
        }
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


    // ========== 打印 ==========

    private async Task PrintSelected()
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的称重记录", Severity.Warning);
            return;
        }
        try
        {
            Snackbar.Add("正在生成PDF...", Severity.Info);
            var request = new OrderPrintBatchRequest
            {
                Ids = selectedIds.ToArray(),
                Columns = _visibleColumns.Select(c => c.ToPrintColumnDef()).ToList()
            };
            var apiUrl = $"{Navigation.BaseUri}{ApiEndpoints.BatchWeighing}/print-batch-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex) { Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
    }

    // ========== 照片弹窗 ==========

    /// <summary>打开「照片」弹窗（查看 / 补拍 / 删除）；关闭后刷新当前页附件张数</summary>
    private async Task ShowPhotosAsync(BatchWeighingDto item)
    {
        var parameters = new DialogParameters<BatchWeighingPhotoDialog>
        {
            { x => x.RecordId, item.Id },
            { x => x.ProductionBatchNo, item.ProductionBatchNo },
            { x => x.MaxCount, ProductionRecordPhotoLimits.PerRecord },
            // 仅行处于编辑态时可补拍/删除，非编辑态点「照片」只读查看
            { x => x.ReadOnly, !_editingIds.Contains(item.Id) }
        };
        var dialog = await DialogService.ShowAsync<BatchWeighingPhotoDialog>("轧拉坯称重照片", parameters,
            new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true });
        await dialog.Result;

        // 照片增删后刷新当前页，让列表「附加照片」列张数即时同步
        if (table != null) await table.ReloadServerData();
    }

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        if (!string.IsNullOrEmpty(_weighDateFrom)) extras["weighDateFrom"] = _weighDateFrom;
        if (!string.IsNullOrEmpty(_weighDateTo)) extras["weighDateTo"] = _weighDateTo;

        await PageState.SaveAsync("batchweighings", new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPageIndex,
            Extras = extras
        });
    }
}
