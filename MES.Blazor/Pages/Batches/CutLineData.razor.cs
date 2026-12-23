using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Models;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Order;
using MES.Shared.Constants;
using System.Text.Json;

namespace MES.Blazor.Pages.Batches;

/// <summary>
/// 定尺数据（跨生产批号查看全部定尺子表，只读）
/// </summary>
public partial class CutLineData
{
    private MudTable<ProductionRecordCutLineListDto>? table;
    private List<ProductionRecordCutLineListDto> _pageItems = new();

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
    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;
    private string _lengthFrom = string.Empty;
    private string _lengthTo = string.Empty;

    private string sortColumn = "execdate";
    private bool sortDescending = true;

    // ========== 分页汇总 ==========
    private Dictionary<string, string> _pageSums = new();

    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "PostCutQuantity",
    };

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // ========== 列定义 ==========

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    private const string StorageKey = "cut-line-data";

    // 列偏好版本号：默认列显隐变化后 +1，强制旧持久化失效（key=col_prefs_cut-line-data_v1）
    private const string ColumnPrefsVersion = "v1";

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // ===== 生产信息（子表冗余快照）=====
        new() { Key = "ProductionBatchNo",   Label = "生产批号",   SortKey = "productionbatchno",   FilterType = "string", Width = "130", GroupKey = 1, GroupName = "生产信息" },
        new() { Key = "WorkOrderNo",         Label = "工单号",     SortKey = "workorderno",         FilterType = "string", Width = "130", GroupKey = 1, GroupName = "生产信息" },
        new() { Key = "SalesOrderNo",        Label = "订单号",     SortKey = "salesorderno",        FilterType = "string", Width = "130", GroupKey = 1, GroupName = "生产信息" },
        new() { Key = "ProcessName",         Label = "生产模式",   SortKey = "processname",         FilterType = "string", Width = "120", GroupKey = 1, GroupName = "生产信息" },
        new() { Key = "ManufacturingSpec",   Label = "制造规格",   SortKey = "manufacturingspec",   FilterType = "string", Width = "120", GroupKey = 1, GroupName = "生产信息" },
        new() { Key = "PlantGrade",          Label = "工厂牌号",   SortKey = "plantgrade",          FilterType = "string", Width = "100", GroupKey = 1, GroupName = "生产信息" },
        new() { Key = "TagNo",               Label = "挂牌号",     SortKey = "tagno",               FilterType = "string", Width = "110", GroupKey = 1, GroupName = "生产信息" },
        new() { Key = "ProductStatus",       Label = "产类",       SortKey = "productstatus",       FilterType = "string", Width = "90",  GroupKey = 1, GroupName = "生产信息" },
        // ===== 执行信息（父表）=====
        new() { Key = "ExecDate",            Label = "执行日期",   SortKey = "execdate",            FilterType = "date",   Width = "110", GroupKey = 2, GroupName = "执行信息" },
        new() { Key = "Shift",               Label = "班次",       SortKey = "shift",               FilterType = "string", Width = "80",  GroupKey = 2, GroupName = "执行信息" },
        new() { Key = "Operator",            Label = "操作人",     SortKey = "operator",            FilterType = "string", Width = "90",  GroupKey = 2, GroupName = "执行信息" },
        new() { Key = "EquipmentName",       Label = "设备",       SortKey = "equipmentname",       FilterType = "string", Width = "110", GroupKey = 2, GroupName = "执行信息" },
        new() { Key = "SectionName",         Label = "工段",       SortKey = "sectionname",         FilterType = "string", Width = "90",  GroupKey = 2, GroupName = "执行信息", Visible = false },
        new() { Key = "SequenceNumber",      Label = "执行序号",   SortKey = "sequencenumber",                             Width = "90",  GroupKey = 2, GroupName = "执行信息", Visible = false },
        new() { Key = "Quantity",            Label = "加工支数",   SortKey = "quantity",                                   Width = "90",  GroupKey = 2, GroupName = "执行信息", Visible = false },
        new() { Key = "Weight",              Label = "加工重量",   SortKey = "weight",                                     Width = "90",  GroupKey = 2, GroupName = "执行信息", Visible = false },
        // ===== 定尺明细（子表）=====
        new() { Key = "FinishedCutLength",   Label = "成品切割长度(mm)", SortKey = "finishedcutlength",                  Width = "140", GroupKey = 3, GroupName = "定尺明细" },
        new() { Key = "PostCutQuantity",     Label = "切后支数",   SortKey = "postcutquantity",                            Width = "100", GroupKey = 3, GroupName = "定尺明细" },
        new() { Key = "IsPreCut",            Label = "预成切",     SortKey = "isprecut",                                   Width = "90",  GroupKey = 3, GroupName = "定尺明细" },
        new() { Key = "Remark",              Label = "行备注",     SortKey = "remark",              FilterType = "string", Width = "140", GroupKey = 3, GroupName = "定尺明细" },
        new() { Key = "SortOrder",           Label = "行序",       SortKey = "sortorder",                                  Width = "70",  GroupKey = 3, GroupName = "定尺明细", Visible = false },
    };

    // ========== 分页汇总计算 ==========

    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_pageItems.Count == 0) return;

        var props = typeof(ProductionRecordCutLineListDto)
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

    private async Task<TableData<ProductionRecordCutLineListDto>> LoadDataFromServer(TableState state)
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
            var sortBy = sortCol?.SortKey ?? sortColumn ?? "execdate";
            var filtersJson = SerializeFilters();

            var result = await ProductionRecordService.GetAllCutLinesAsync(
                pageIndex: state.Page + 1,
                pageSize: state.PageSize,
                keyword: string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                sortBy: sortBy,
                isDescending: sortDescending,
                execDateFrom: DateTime.TryParse(_dateFrom, out var df) ? df : null,
                execDateTo: DateTime.TryParse(_dateTo, out var dt) ? dt : null,
                cutLengthFrom: decimal.TryParse(_lengthFrom, out var lf) ? lf : null,
                cutLengthTo: decimal.TryParse(_lengthTo, out var lt) ? lt : null,
                filters: filtersJson
            );

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<ProductionRecordCutLineListDto> { Items = _pageItems, TotalItems = _totalCount };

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

        return new TableData<ProductionRecordCutLineListDto>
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
            descriptors.Add(new FilterDescriptor
            {
                Field = kvp.Key,
                Operator = "in",
                Values = kvp.Value.ToList()
            });
        }
        return descriptors.Count > 0 ? JsonSerializer.Serialize(descriptors) : null;
    }

    // ========== 筛选上下文加载（ExcelFilter 下拉选项） ==========

    private async Task LoadFilterContextsAsync()
    {
        try
        {
            var result = await ProductionRecordService.GetCutLineFilterContextsAsync();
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
                    "ProductStatus" => DisplayHelper.GetProductStatusText(v),
                    "Shift" => DisplayHelper.GetShiftTypeText(v),
                    _ => v
                },
                Count = 0
            }).ToList();
        }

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
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnDateFromChanged(string value)
    {
        _dateFrom = value ?? string.Empty;
        _resetToFirstPage = true;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnDateToChanged(string value)
    {
        _dateTo = value ?? string.Empty;
        _resetToFirstPage = true;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnLengthFromChanged(string value)
    {
        _lengthFrom = value ?? string.Empty;
        _resetToFirstPage = true;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnLengthToChanged(string value)
    {
        _lengthTo = value ?? string.Empty;
        _resetToFirstPage = true;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();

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

    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();

    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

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
        var savedState = await PageState.LoadAsync("cutlinedata");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "execdate";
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
            if (savedState.Extras?.TryGetValue("lengthFrom", out var lengthFrom) == true)
                _lengthFrom = lengthFrom ?? string.Empty;
            if (savedState.Extras?.TryGetValue("lengthTo", out var lengthTo) == true)
                _lengthTo = lengthTo ?? string.Empty;
        }

        // 状态恢复后重新加载表格数据（首次渲染时 ServerData 可能已用默认值加载）
        if (savedState != null && table != null)
            await table.ReloadServerData();

        // 加载筛选上下文
        await LoadFilterContextsAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            await JS.InvokeVoidAsync("initGroupHeaders", "#cut-length-data-list-table");
        }
        catch { }

        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#cut-length-data-list-table"))
                _isArrowNavSetup = false;
        }
    }

    // ========== 单元格渲染 ==========

    private RenderFragment RenderCell(ProductionRecordCutLineListDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "ProductionBatchNo":
                builder.AddContent(0, item.ProductionBatchNo ?? "");
                break;
            case "WorkOrderNo":
                builder.AddContent(0, item.WorkOrderNo ?? "");
                break;
            case "SalesOrderNo":
                builder.AddContent(0, item.SalesOrderNo ?? "");
                break;
            case "ProcessName":
                builder.AddContent(0, ProcessDisplayHelper.GetProcessNameText(item.ProcessName));
                break;
            case "ManufacturingSpec":
                builder.AddContent(0, DisplayHelper.FormatSpecification(item.ManufacturingSpec ?? ""));
                break;
            case "PlantGrade":
                builder.AddContent(0, item.PlantGrade ?? "");
                break;
            case "TagNo":
                builder.AddContent(0, item.TagNo ?? "");
                break;
            case "ProductStatus":
                builder.AddContent(0, DisplayHelper.GetProductStatusText(item.ProductStatus));
                break;
            case "ExecDate":
                builder.AddContent(0, item.ExecDate.ToString("yyyy-MM-dd"));
                break;
            case "Shift":
                builder.AddContent(0, item.Shift.HasValue ? DisplayHelper.GetShiftTypeText(item.Shift) : "");
                break;
            case "Operator":
                builder.AddContent(0, MES.Core.Helpers.OperatorNameHelper.ToNamesOnly(item.Operator));
                break;
            case "EquipmentName":
                builder.AddContent(0, item.EquipmentName ?? "");
                break;
            case "SectionName":
                builder.AddContent(0, SectionDisplayHelper.GetSectionNameText(item.SectionName ?? ""));
                break;
            case "SequenceNumber":
                builder.AddContent(0, item.SequenceNumber);
                break;
            case "Quantity":
                builder.AddContent(0, DisplayHelper.FormatNullableInt(item.Quantity));
                break;
            case "Weight":
                builder.AddContent(0, DisplayHelper.FormatWeight1(item.Weight));
                break;
            case "FinishedCutLength":
                builder.AddContent(0, item.FinishedCutLength.ToString("G29"));
                break;
            case "PostCutQuantity":
                builder.AddContent(0, DisplayHelper.FormatNullableInt(item.PostCutQuantity));
                break;
            case "IsPreCut":
                builder.AddContent(0, item.IsPreCut.HasValue ? (item.IsPreCut.Value ? "是" : "否") : "");
                break;
            case "Remark":
                builder.AddContent(0, item.Remark ?? "");
                break;
            case "SortOrder":
                builder.AddContent(0, item.SortOrder);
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
        public int ColumnCount { get; init; }
        public string CssClass { get; init; } = "";
    }

    private List<GroupHeaderInfo> GetGroupHeaders()
    {
        var result = new List<GroupHeaderInfo>();

        // 选择列占位（40px），对齐表格最左侧的 checkbox 列（打印选中引入；参照 ProductionRecords）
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

        return result;
    }

    private static string GetHeaderGroupCss(int? groupKey, bool isGroupStart)
    {
        var cls = groupKey switch
        {
            1 => "col-g1",
            2 => "col-g2",
            3 => "col-g3",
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
            3 => "col-g3-cell",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    /// <summary>单元格对齐：数值类字段数据格居中，文本类字段靠左（表头保持原样）。</summary>
    private static string GetAlignClass(ColumnDef col) => col.Key switch
    {
        "SequenceNumber" or "Quantity" or "Weight" or
        "FinishedCutLength" or "PostCutQuantity" or "SortOrder" => "text-center",
        _ => ""
    };

    // ========== 打印 ==========

    private async Task PrintSelected()
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的定尺数据", Severity.Warning);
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
            var apiUrl = $"{Navigation.BaseUri}{ApiEndpoints.ProductionRecord}/print-cut-line-batch-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex) { Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
    }

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        if (!string.IsNullOrEmpty(_dateFrom)) extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrEmpty(_dateTo)) extras["dateTo"] = _dateTo;
        if (!string.IsNullOrEmpty(_lengthFrom)) extras["lengthFrom"] = _lengthFrom;
        if (!string.IsNullOrEmpty(_lengthTo)) extras["lengthTo"] = _lengthTo;
        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPageIndex,
            Extras = extras
        };
        await PageState.SaveAsync("cutlinedata", state);
    }
}
