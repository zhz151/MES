using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.Models;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using System.Text.Json;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Equipment;

public partial class RepairOrders
{
    private MudTable<RepairOrderListDto>? table;
    private List<RepairOrderListDto> _pageItems = new();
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
    private int _currentPage = 1;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _searchKeyword = string.Empty;

    private string sortColumn = "reporttime";
    private bool sortDescending = true;

    // ========== ExcelFilter 状态 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // ========== 内联编辑 ==========
    private HashSet<int> _editingIds = new();
    private Dictionary<int, RepairEditCache> _editCache = new();

    private class RepairEditCache
    {
        public string FaultDescription { get; set; } = "";
        public RepairPriority Priority { get; set; } = RepairPriority.Normal;
        public string ReportPerson { get; set; } = "";
        public string ReportTimeText { get; set; } = "";
        public string? RepairPerson { get; set; }
        public string? RepairCategory { get; set; }
        public string? RepairStartTimeText { get; set; }
        public string? RepairEndTimeText { get; set; }
        public string? RepairContent { get; set; }
        public string? SparePartUsed { get; set; }
    }

    // ========== 列定义 ==========

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    private const string ColumnPrefsVersion = "v2";

    // 列分组：1 报修内容 / 2 维修信息
    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // 组1 报修内容
        new() { Key = "RepairOrderNo",    Label = "维修单号",   SortKey = "repairorderno", FilterType = "string", Width = "140", GroupKey = 1, GroupName = "报修内容" },
        new() { Key = "EquipmentLocation", Label = "区域车间",   SortKey = "location", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "报修内容" },
        new() { Key = "EquipmentName",    Label = "设备名称",    SortKey = "equipmentname", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "报修内容" },
        new() { Key = "EquipmentCode",    Label = "设备编号",    SortKey = "equipmentcode", FilterType = "string", Width = "110", GroupKey = 1, GroupName = "报修内容" },
        new() { Key = "FaultDescription", Label = "故障描述",   SortKey = "faultdescription", FilterType = "string", Width = "180", IsRequired = true, GroupKey = 1, GroupName = "报修内容" },
        new() { Key = "Priority",       Label = "优先级",     SortKey = "priority", FilterType = "enum", Width = "90", GroupKey = 1, GroupName = "报修内容",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<RepairPriority>() },
        new() { Key = "ReportPerson",   Label = "报修人",     SortKey = "reportperson", FilterType = "string", Width = "100", IsRequired = true, GroupKey = 1, GroupName = "报修内容" },
        new() { Key = "ReportTime",     Label = "报修时间",   SortKey = "reporttime", FilterType = "date", Width = "140", IsRequired = true, GroupKey = 1, GroupName = "报修内容" },
        // 组2 维修信息
        new() { Key = "RepairStatus",   Label = "维修状态", SortKey = "repairstatus", FilterType = "enum", Width = "100", GroupKey = 2, GroupName = "维修信息",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<RepairOrderStatus>() },
        new() { Key = "RepairPerson",   Label = "维修人",     SortKey = "repairperson", FilterType = "string", Width = "200", GroupKey = 2, GroupName = "维修信息" },
        new() { Key = "RepairCategory", Label = "维修类别",   SortKey = "repaircategory", FilterType = "enum", Width = "100", GroupKey = 2, GroupName = "维修信息",
            EnumOptions = new() { new("厂内维修", "厂内维修"), new("外协维修", "外协维修"), new("换模", "换模") } },
        new() { Key = "RepairStartTime",Label = "开始时间",   SortKey = "repairstarttime", FilterType = "date", Width = "140", GroupKey = 2, GroupName = "维修信息" },
        new() { Key = "RepairContent",  Label = "维修内容", SortKey = "repaircontent", FilterType = "string", Width = "180", GroupKey = 2, GroupName = "维修信息" },
        new() { Key = "SparePartUsed",  Label = "更换备件", SortKey = "sparepartused", FilterType = "string", Width = "160", GroupKey = 2, GroupName = "维修信息" },
        new() { Key = "RepairEndTime",  Label = "完成时间",   SortKey = "repairendtime", FilterType = "date", Width = "140", GroupKey = 2, GroupName = "维修信息" },
    };

    // ========== 分组表头 ==========

    private const int CheckboxColumnWidth = 40;
    private const int ActionColumnWidth = 110;

    private class GroupHeaderInfo
    {
        public int GroupKey { get; init; }
        public string GroupName { get; init; } = "";
        public int TotalWidth { get; init; }
        public string CssClass { get; init; } = "";
    }

    /// <summary>按列定义的 GroupKey 连续段聚合出分组表头（首项 40px 占位对齐勾选列）</summary>
    private List<GroupHeaderInfo> GetGroupHeaders()
    {
        var result = new List<GroupHeaderInfo>
        {
            new() { GroupKey = 0, GroupName = "", TotalWidth = CheckboxColumnWidth, CssClass = "" }
        };
        int? lastKey = null;
        int totalWidth = 0;
        var groupKey = 0;
        var groupName = "";
        var count = 0;

        foreach (var col in _visibleColumns)
        {
            var gk = col.GroupKey ?? 0;
            if (gk != lastKey && lastKey.HasValue)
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
            totalWidth += int.TryParse(col.Width, out var w) ? w : 90;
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

    // ========== 多值串辅助（维修人 = 「姓名(工号)」以「、」拼接） ==========

    private static List<string> SplitPersons(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? new List<string>()
            : text.Split(new[] { ',', '，', '、', ';', '；' },
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

    private static string? JoinPersons(IEnumerable<string>? values)
    {
        var list = values?
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return list == null || list.Count == 0 ? null : string.Join("、", list);
    }

    /// <summary>维修人候选：全员员工名单 + 当前已选</summary>
    private List<string> GetPersonOptions(string? current)
    {
        var opts = new List<string>(_personOptions);
        foreach (var p in SplitPersons(current))
        {
            if (!opts.Contains(p, StringComparer.OrdinalIgnoreCase))
                opts.Add(p);
        }
        return opts;
    }

    private List<string> _personOptions = new();

    private async Task LoadPersonOptionsAsync()
    {
        try
        {
            var r = await EmployeeService.GetAllActiveAsync();
            if (r.Success && r.Data != null)
                _personOptions = r.Data
                    .Where(e => !string.IsNullOrWhiteSpace(e.Name))
                    .OrderBy(e => e.Code, StringComparer.OrdinalIgnoreCase)
                    .Select(e => $"{e.Name}({e.Code})")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载员工名单失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Warning);
        }
    }

    // ========== 服务端数据加载 ==========

    private async Task<TableData<RepairOrderListDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            if (_resetToFirstPage)
            {
                state.Page = 0;
                _resetToFirstPage = false;
            }
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "reporttime";
            var filtersJson = SerializeFilters();

            var query = new RepairOrderQueryParams
            {
                PageIndex = state.Page + 1,
                PageSize = state.PageSize,
                Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                SortBy = string.IsNullOrEmpty(sortBy) ? "reporttime" : sortBy,
                IsDescending = sortDescending
            };
            if (filtersJson != null)
                query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filtersJson);

            var result = await RepairOrderService.GetPagedAsync(query);

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<RepairOrderListDto> { Items = _pageItems, TotalItems = _totalCount };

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

        return new TableData<RepairOrderListDto>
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
            var result = await RepairOrderService.GetFilterContextsAsync();
            if (result.Success && result.Data != null)
            {
                BuildFilterContextOptions(result.Data);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载筛选选项失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Warning);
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
                Display = v,
                Count = 0
            }).ToList();
        }

        // RepairStatus 列显示中文
        if (_filterContextOptions.TryGetValue("RepairStatus", out var statusOptions))
        {
            foreach (var opt in statusOptions)
            {
                opt.Display = DisplayHelper.GetRepairOrderStatusText(opt.Value);
            }
        }

        // Priority 列显示中文
        if (_filterContextOptions.TryGetValue("Priority", out var priorityOptions))
        {
            foreach (var opt in priorityOptions)
            {
                opt.Display = DisplayHelper.GetPriorityText(opt.Value);
            }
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

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync("repair-orders", ColumnPrefsVersion, _allColumns);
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

    // ========== 单元格渲染 ==========

    private RenderFragment RenderCell(RepairOrderListDto item, ColumnDef col) => builder =>
    {
        if (_editingIds.Contains(item.Id) && _editCache.TryGetValue(item.Id, out var cache))
        {
            // 系统/只读字段在编辑模式下仍然只读显示
            if (col.Key is "RepairOrderNo" or "EquipmentName" or "EquipmentLocation" or "EquipmentCode" or "RepairStatus")
            {
                RenderReadonlyCell(item, col)(builder);
                return;
            }
            RenderEditCell(cache, col)(builder);
            return;
        }

        switch (col.Key)
        {
            case "RepairOrderNo":
                builder.AddContent(0, item.RepairOrderNo);
                break;
            case "EquipmentName":
                builder.AddContent(0, item.EquipmentName);
                break;
            case "EquipmentLocation":
                builder.AddContent(0, item.EquipmentLocation);
                break;
            case "EquipmentCode":
                builder.AddContent(0, item.EquipmentCode);
                break;
            case "FaultDescription":
                builder.AddContent(0, item.FaultDescription);
                break;
            case "Priority":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetPriorityColor(item.Priority));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetPriorityText(item.Priority))));
                builder.CloseComponent();
                break;
            case "RepairStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetRepairOrderStatusColor(item.RepairStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetRepairOrderStatusText(item.RepairStatus))));
                builder.CloseComponent();
                break;
            case "ReportPerson":
                builder.AddContent(0, item.ReportPerson);
                break;
            case "ReportTime":
                builder.AddContent(0, item.ReportTime.ToString("yyyy-MM-dd HH:mm"));
                break;
            case "RepairPerson":
                builder.AddContent(0, item.RepairPerson);
                break;
            case "RepairCategory":
                if (!string.IsNullOrEmpty(item.RepairCategory))
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", DisplayHelper.GetRepairCategoryColor(item.RepairCategory));
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.RepairCategory)));
                    builder.CloseComponent();
                }
                break;
            case "RepairStartTime":
                builder.AddContent(0, item.RepairStartTime?.ToString("yyyy-MM-dd HH:mm"));
                break;
            case "RepairEndTime":
                builder.AddContent(0, item.RepairEndTime?.ToString("yyyy-MM-dd HH:mm"));
                break;
            case "RepairContent":
                builder.AddContent(0, item.RepairContent);
                break;
            case "SparePartUsed":
                builder.AddContent(0, item.SparePartUsed);
                break;
            default:
                builder.AddContent(0, "");
                break;
        }
    };

    private RenderFragment RenderReadonlyCell(RepairOrderListDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "RepairOrderNo":
                builder.AddContent(0, item.RepairOrderNo);
                break;
            case "EquipmentName":
                builder.AddContent(0, item.EquipmentName);
                break;
            case "EquipmentLocation":
                builder.AddContent(0, item.EquipmentLocation);
                break;
            case "EquipmentCode":
                builder.AddContent(0, item.EquipmentCode);
                break;
            case "RepairStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetRepairOrderStatusColor(item.RepairStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetRepairOrderStatusText(item.RepairStatus))));
                builder.CloseComponent();
                break;
            default:
                builder.AddContent(0, "");
                break;
        }
    };

    private RenderFragment RenderEditCell(RepairEditCache cache, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "FaultDescription":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.FaultDescription);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.FaultDescription = v));
                builder.CloseComponent();
                break;
            case "Priority":
                builder.OpenComponent<MudSelect<RepairPriority>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.Priority);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<RepairPriority>(this, v => cache.Priority = v));
                builder.AddAttribute(6, "ChildContent", (RenderFragment)(cb =>
                {
                    foreach (var opt in DisplayHelper.GetEnumOptions<RepairPriority>())
                    {
                        cb.OpenComponent<MudSelectItem<RepairPriority>>(0);
                        cb.AddAttribute(1, "Value", Enum.Parse<RepairPriority>(opt.Value));
                        cb.AddAttribute(2, "Text", opt.Display);
                        cb.AddAttribute(3, "ChildContent", (RenderFragment)(b => b.AddContent(0, opt.Display)));
                        cb.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;
            case "ReportPerson":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.ReportPerson);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.ReportPerson = v));
                builder.CloseComponent();
                break;
            case "ReportTime":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.ReportTimeText);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.ReportTimeText = v));
                builder.AddAttribute(6, "Placeholder", "yyyy-MM-dd HH:mm");
                builder.CloseComponent();
                break;
            case "RepairPerson":
                // 维修人：多选（勾选多人，存「姓名(工号)」以「、」拼接）
                builder.OpenComponent<MudSelect<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "MultiSelection", true);
                builder.AddAttribute(5, "SelectedValues", SplitPersons(cache.RepairPerson));
                builder.AddAttribute(6, "SelectedValuesChanged", EventCallback.Factory.Create<IEnumerable<string>>(this, v => cache.RepairPerson = JoinPersons(v)));
                builder.AddAttribute(7, "ToStringFunc", (Func<string, string>)(s => s));
                builder.AddAttribute(8, "MultiSelectionDelimiter", "、");
                builder.AddAttribute(9, "PopoverClass", "operator-select-popover");
                builder.AddAttribute(10, "ChildContent", (RenderFragment)(cb =>
                {
                    foreach (var opt in GetPersonOptions(cache.RepairPerson))
                    {
                        cb.OpenComponent<MudSelectItem<string>>(0);
                        cb.AddAttribute(1, "Value", opt);
                        cb.AddAttribute(2, "ChildContent", (RenderFragment)(b => b.AddContent(0, opt)));
                        cb.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;
            case "RepairCategory":
                builder.OpenComponent<MudSelect<string?>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.RepairCategory);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.RepairCategory = v));
                builder.AddAttribute(6, "ChildContent", (RenderFragment)(cb =>
                {
                    cb.OpenComponent<MudSelectItem<string?>>(0);
                    cb.AddAttribute(1, "Value", (string?)null);
                    cb.AddAttribute(2, "ChildContent", (RenderFragment)(b => b.AddContent(0, "")));
                    cb.CloseComponent();
                    cb.OpenComponent<MudSelectItem<string?>>(0);
                    cb.AddAttribute(1, "Value", "厂内维修");
                    cb.AddAttribute(2, "ChildContent", (RenderFragment)(b => b.AddContent(0, "厂内维修")));
                    cb.CloseComponent();
                    cb.OpenComponent<MudSelectItem<string?>>(0);
                    cb.AddAttribute(1, "Value", "外协维修");
                    cb.AddAttribute(2, "ChildContent", (RenderFragment)(b => b.AddContent(0, "外协维修")));
                    cb.CloseComponent();
                    cb.OpenComponent<MudSelectItem<string?>>(0);
                    cb.AddAttribute(1, "Value", "换模");
                    cb.AddAttribute(2, "ChildContent", (RenderFragment)(b => b.AddContent(0, "换模")));
                    cb.CloseComponent();
                }));
                builder.CloseComponent();
                break;
            case "RepairStartTime":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.RepairStartTimeText);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.RepairStartTimeText = v));
                builder.AddAttribute(6, "Placeholder", "yyyy-MM-dd HH:mm");
                builder.CloseComponent();
                break;
            case "RepairEndTime":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.RepairEndTimeText);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.RepairEndTimeText = v));
                builder.AddAttribute(6, "Placeholder", "yyyy-MM-dd HH:mm");
                builder.CloseComponent();
                break;
            case "RepairContent":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.RepairContent);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.RepairContent = v));
                builder.CloseComponent();
                break;
            case "SparePartUsed":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.SparePartUsed);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.SparePartUsed = v));
                builder.CloseComponent();
                break;
        }
    };

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("repair-orders", ColumnPrefsVersion);
        if (saved.Count > 0)
        {
            foreach (var s in saved)
            {
                var match = _allColumns.FirstOrDefault(c => c.Key == s.Key);
                if (match != null)
                    match.Visible = s.Visible;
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

        // 恢复排序/筛选状态
        var savedState = await PageState.LoadAsync("repair-orders");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "reporttime";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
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
        }

        // 状态恢复后重新加载表格数据（首次渲染时 ServerData 可能已用默认值加载）
        if (savedState != null && table != null)
            await table.ReloadServerData();

        // 加载筛选上下文 + 维修人候选（全员）
        await LoadFilterContextsAsync();
        await LoadPersonOptionsAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#repair-orders-list-table"))
                _isArrowNavSetup = false;
        }

        // 分组标题栏：测量实际列宽 + 同步滚动
        await JS.InvokeVoidAsync("initGroupHeaders", "#repair-orders-list-table");
    }

    // ========== 导航 ==========

    private void NavigateToCreate() => Navigation.NavigateTo("/repair-orders/create");

    // ========== 内联编辑 ==========

    private void StartEdit(RepairOrderListDto item)
    {
        _editingIds.Add(item.Id);
        _editCache[item.Id] = new RepairEditCache
        {
            FaultDescription = item.FaultDescription,
            Priority = item.Priority,
            ReportPerson = item.ReportPerson,
            ReportTimeText = item.ReportTime.ToString("yyyy-MM-dd HH:mm"),
            RepairPerson = item.RepairPerson,
            RepairCategory = item.RepairCategory,
            RepairStartTimeText = item.RepairStartTime?.ToString("yyyy-MM-dd HH:mm"),
            RepairEndTimeText = item.RepairEndTime?.ToString("yyyy-MM-dd HH:mm"),
            RepairContent = item.RepairContent,
            SparePartUsed = item.SparePartUsed,
        };
    }

    private void CancelEdit(int id)
    {
        _editingIds.Remove(id);
        _editCache.Remove(id);
    }

    private async Task SaveEdit(int id)
    {
        if (!_editCache.TryGetValue(id, out var cache)) return;

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(cache.FaultDescription))
            errors.Add("故障描述不能为空");
        if (string.IsNullOrWhiteSpace(cache.ReportPerson))
            errors.Add("报修人不能为空");

        DateTime? reportTime = null;
        if (string.IsNullOrWhiteSpace(cache.ReportTimeText))
            errors.Add("报修时间不能为空");
        else if (!DateTime.TryParse(cache.ReportTimeText, out var parsedReport))
            errors.Add("报修时间格式无效");
        else
            reportTime = parsedReport;

        DateTime? repairStartTime = null;
        if (!string.IsNullOrWhiteSpace(cache.RepairStartTimeText))
        {
            if (DateTime.TryParse(cache.RepairStartTimeText, out var parsedStart))
                repairStartTime = parsedStart;
            else
                errors.Add("开始时间格式无效");
        }

        DateTime? repairEndTime = null;
        if (!string.IsNullOrWhiteSpace(cache.RepairEndTimeText))
        {
            if (DateTime.TryParse(cache.RepairEndTimeText, out var parsedEnd))
                repairEndTime = parsedEnd;
            else
                errors.Add("完成时间格式无效");
        }

        if (errors.Any())
        {
            Snackbar.Add(string.Join("；", errors), Severity.Error);
            return;
        }

        try
        {
            var request = new UpdateRepairOrderRequest
            {
                FaultDescription = cache.FaultDescription,
                Priority = cache.Priority,
                ReportPerson = cache.ReportPerson,
                ReportTime = reportTime,
                RepairPerson = cache.RepairPerson,
                RepairCategory = cache.RepairCategory,
                RepairStartTime = repairStartTime,
                RepairEndTime = repairEndTime,
                RepairContent = cache.RepairContent,
                SparePartUsed = cache.SparePartUsed,
            };

            var result = await RepairOrderService.UpdateAsync(id, request);
            if (result.Success)
            {
                Snackbar.Add("保存成功", Severity.Success);
                _editingIds.Remove(id);
                _editCache.Remove(id);
                if (table != null) await table.ReloadServerData();
                await LoadFilterContextsAsync();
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
    }

    // ========== 删除 ==========

    private async Task DeleteItem(RepairOrderListDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
        {
            ["ContentText"] = $"确定要删除维修记录 \"{item.RepairOrderNo}\" 吗？\n\n删除后数据将不可恢复！",
            ["ConfirmText"] = "确认删除",
            ["Color"] = Color.Error
        });
        var dialogResult = await dialog.Result;
        if (!dialogResult.Canceled)
        {
            try
            {
                var result = await RepairOrderService.DeleteAsync(item.Id);
                if (result.Success)
                {
                    Snackbar.Add("删除成功", Severity.Success);
                    if (table != null) await table.ReloadServerData();
                    await LoadFilterContextsAsync();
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
    }

    // ========== 打印方法 ==========

    private List<PrintColumnDef> GetPrintColumnDefs()
    {
        return _visibleColumns.Select(c => new PrintColumnDef
        {
            Key = c.Key,
            Label = c.Label
        }).ToList();
    }

    private async Task PrintSelected()
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的维修记录", Severity.Warning);
            return;
        }
        try
        {
            var ids = selectedIds.ToArray();
            var columns = GetPrintColumnDefs();
            var request = new RepairOrderPrintBatchRequest { Ids = ids, Columns = columns };
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.RepairOrder}/print-batch-file";
            var json = JsonSerializer.Serialize(request);
            Snackbar.Add("正在生成PDF...", Severity.Info);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPage,
            Extras = extras
        };
        await PageState.SaveAsync("repair-orders", state);
    }
}
