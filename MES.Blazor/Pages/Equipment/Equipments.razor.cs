using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using System.Text.Json;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Equipment;

public partial class Equipments
{
    private MudTable<EquipmentListDto>? table;
    private List<EquipmentListDto> _pageItems = new();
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

    private string sortColumn = "createdtime";
    private bool sortDescending = true;

    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // 提醒卡片：待维修 / 维修中（维修单）+ 待点检 / 待保养（逾期设备）
    private OpenRepairSummaryDto? _openRepairSummary;
    private bool _loadingRepairSummary;
    private EquipmentAttentionSummaryDto? _equipmentAttention;
    private bool _loadingAttention;
    private bool _reminderExpanded;   // 一级折叠：提醒明细默认折叠
    private readonly HashSet<string> _expandedReminderGroups = new();   // 二级折叠：分组默认折叠

    // 区域车间候选（「区域车间」列的行内下拉便利项；仍允许手填档案外值）
    private List<string> _workshopAreaOptions = new();

    // 生产模式候选（「关联生产模式」列的行内下拉）
    private List<ProcessInfoDto> _processOptions = new();

    // 工段候选（「关联工段」列的行内多选）
    private List<(string Key, string Text)> _sectionOptions = new();

    // 点检/保养负责人候选（员工名单，可多选）
    private List<string> _personOptions = new();

    private const string ColumnPrefsVersion = "v4";

    // ========== 内联编辑 ==========
    private HashSet<int> _editingIds = new();
    private Dictionary<int, EquipmentEditCache> _editCache = new();

    private class EquipmentEditCache
    {
        public string EquipmentCode { get; set; } = null!;
        public string? EquipmentShortName { get; set; }
        public string EquipmentName { get; set; } = null!;
        public string? ModelNumber { get; set; }
        public string? TechnicalParams { get; set; }
        public string? Manufacturer { get; set; }
        public string? InstallationDateText { get; set; }
        public string? Remark { get; set; }
        public string? Location { get; set; }
        public string? RelatedSection { get; set; }
        public string? RelatedProcessKey { get; set; }
        public bool NeedInspection { get; set; }
        public string? InspectionPerson { get; set; }
        public int InspectionCycleDays { get; set; }
        public bool NeedMaintenance { get; set; }
        public string? MaintPerson { get; set; }
        public int MaintCycleDays { get; set; }
        public string? LastRepairDateText { get; set; }
        public LifecycleStatus LifecycleStatus { get; set; }
        public UsageType UsageType { get; set; }
    }

    // ========== 列定义 ==========

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    // 列分组：1 基础信息 / 2 设备详情 / 3 点检保养要求（行内可编辑） / 4 运行情况（实时只读）
    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // 组1 基础信息
        new() { Key = "EquipmentCode",     Label = "设备编码",   SortKey = "equipmentcode", FilterType = "string", Width = "60", IsRequired = true, GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "Location",          Label = "区域车间",   SortKey = "location", FilterType = "string", Width = "70", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "EquipmentShortName",Label = "设备名称",   SortKey = "equipmentshortname", FilterType = "string", Width = "70", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "RelatedSection",    Label = "关联工段",   SortKey = "relatedsection", FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "RelatedProcessKey", Label = "关联生产模式", SortKey = "relatedprocesskey", FilterType = "string", Width = "160", GroupKey = 1, GroupName = "基础信息" },
        new() { Key = "UsageType",         Label = "作用类型",   SortKey = "usagetype", FilterType = "enum", Width = "80", GroupKey = 1, GroupName = "基础信息",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<UsageType>() },
        new() { Key = "Remark",            Label = "备注",       SortKey = "remark", FilterType = "string", Width = "160", GroupKey = 1, GroupName = "基础信息" },
        // 组2 设备详情
        new() { Key = "EquipmentName",     Label = "设备全称",   SortKey = "equipmentname", FilterType = "string", Width = "70", IsRequired = true, GroupKey = 2, GroupName = "设备详情" },
        new() { Key = "ModelNumber",       Label = "型号规格",   SortKey = "modelnumber", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "设备详情" },
        new() { Key = "TechnicalParams",   Label = "技术参数",   SortKey = "technicalparams", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "设备详情" },
        new() { Key = "Manufacturer",      Label = "制造商",     SortKey = "manufacturer", FilterType = "string", Width = "60", GroupKey = 2, GroupName = "设备详情" },
        new() { Key = "InstallationDate",  Label = "安装日期",   SortKey = "installationdate", FilterType = "date", Width = "80", GroupKey = 2, GroupName = "设备详情" },
        new() { Key = "LifecycleStatus",   Label = "生命周期",   SortKey = "lifecyclestatus", FilterType = "enum", Width = "60", GroupKey = 2, GroupName = "设备详情",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<LifecycleStatus>() },
        // 组3 点检保养要求
        new() { Key = "NeedInspection",    Label = "需点检",     SortKey = "needinspection", FilterType = "boolean", Width = "60", GroupKey = 3, GroupName = "点检保养要求" },
        new() { Key = "InspectionPerson",  Label = "点检负责人", SortKey = "inspectionperson", FilterType = "string", Width = "100", GroupKey = 3, GroupName = "点检保养要求" },
        new() { Key = "InspectionCycleDays",Label = "点检周期",  SortKey = "inspectioncycledays", Width = "60", GroupKey = 3, GroupName = "点检保养要求" },
        new() { Key = "NeedMaintenance",   Label = "需保养",     SortKey = "needmaintenance", FilterType = "boolean", Width = "60", GroupKey = 3, GroupName = "点检保养要求" },
        new() { Key = "MaintPerson",       Label = "保养负责人", SortKey = "maintperson", FilterType = "string", Width = "100", GroupKey = 3, GroupName = "点检保养要求" },
        new() { Key = "MaintCycleDays",    Label = "保养周期",   SortKey = "maintcycledays", Width = "60", GroupKey = 3, GroupName = "点检保养要求" },
        // 组4 运行情况（实时计算，只读）
        new() { Key = "InspectionStatus",  Label = "点检状况", SortKey = "inspectionstatus", FilterType = "enum", Width = "60", GroupKey = 4, GroupName = "运行情况",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<EquipmentTaskStatus>() },
        new() { Key = "LastInspectionDate",Label = "最近点检日", SortKey = "lastinspectiondate", Width = "80", GroupKey = 4, GroupName = "运行情况" },
        new() { Key = "MaintStatus",       Label = "保养状况", SortKey = "maintstatus", FilterType = "enum", Width = "60", GroupKey = 4, GroupName = "运行情况",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<EquipmentTaskStatus>() },
        new() { Key = "LastMaintDate",     Label = "最近保养日", SortKey = "lastmaintdate", Width = "80", GroupKey = 4, GroupName = "运行情况" },
        new() { Key = "RunningStatus",     Label = "运行状态", SortKey = "runningstatus", FilterType = "enum", Width = "60", GroupKey = 4, GroupName = "运行情况",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<RunningStatus>() },
        new() { Key = "LastRepairDate",    Label = "最近维修日期", SortKey = "lastrepairdate", FilterType = "date", Width = "80", GroupKey = 4, GroupName = "运行情况" },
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
            totalWidth += col.GetEffectiveWidthPx(90);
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
            3 => "col-g3",
            4 => "col-g4",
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
            4 => "col-g4-cell",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync("equipment", ColumnPrefsVersion, _allColumns);
    }

    private async Task ResetColumnDisplay()
    {
        var defaults = GetAllColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns);
        _allColumns = defaults;
        await SaveColumnPrefs();
    }

    // ========== 服务端数据加载 ==========

    private async Task<TableData<EquipmentListDto>> LoadDataFromServer(TableState state)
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
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "createdtime";
            var filters = SerializeFilters();

            var query = new EquipmentQueryParams
            {
                PageIndex = state.Page + 1,
                PageSize = state.PageSize,
                Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                SortBy = string.IsNullOrEmpty(sortBy) ? "createdtime" : sortBy,
                IsDescending = sortDescending
            };
            if (filters != null)
                query.Filters = filters;

            var result = await EquipmentService.GetPagedAsync(query);

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<EquipmentListDto> { Items = _pageItems, TotalItems = _totalCount };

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

        return new TableData<EquipmentListDto>
        {
            Items = _pageItems,
            TotalItems = _totalCount
        };
    }

    private List<FilterDescriptor>? SerializeFilters()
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
        return descriptors.Count > 0 ? descriptors : null;
    }

    // ========== 筛选上下文加载（ExcelFilter 下拉选项） ==========

    private async Task LoadFilterContextsAsync()
    {
        try
        {
            var result = await EquipmentService.GetFilterContextsAsync();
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

        // 枚举列显示中文标签
        foreach (var col in _allColumns)
        {
            if (col.FilterType == "enum" && col.EnumOptions != null && _filterContextOptions.TryGetValue(col.Key, out var options))
            {
                var displayMap = col.EnumOptions.ToDictionary(e => e.Value, e => e.Display);
                foreach (var opt in options)
                {
                    if (displayMap.TryGetValue(opt.Value, out var display))
                        opt.Display = display;
                }
            }
        }

        // 布尔列显示中文标签
        if (_filterContextOptions.TryGetValue("NeedInspection", out var niOptions))
        {
            foreach (var opt in niOptions)
                opt.Display = opt.Value == "True" ? "是" : "否";
        }
        if (_filterContextOptions.TryGetValue("NeedMaintenance", out var nmOptions))
        {
            foreach (var opt in nmOptions)
                opt.Display = opt.Value == "True" ? "是" : "否";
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

        // 补充布尔列筛选选项
        foreach (var col in _allColumns)
        {
            if (col.FilterType == "boolean" && !_filterContextOptions.ContainsKey(col.Key))
            {
                _filterContextOptions[col.Key] = DisplayHelper.GetBoolFilterOptions(col);
            }
        }

        // 「区域车间」并入区域车间候选（与存量值去重，便于按车间筛选）
        if (_workshopAreaOptions.Count > 0)
        {
            if (!_filterContextOptions.TryGetValue("Location", out var locationOptions) || locationOptions == null)
                locationOptions = new List<ExcelFilterOption>();
            foreach (var name in _workshopAreaOptions)
            {
                if (!locationOptions.Any(o => string.Equals(o.Value, name, StringComparison.Ordinal)))
                    locationOptions.Add(new ExcelFilterOption { Value = name, Display = name, Count = 0 });
            }
            _filterContextOptions["Location"] = locationOptions;
        }

        // 「关联生产模式」筛选选项：值仍是 ProcessKey，显示改用生产模式中文名
        if (_filterContextOptions.TryGetValue("RelatedProcessKey", out var processOptions) && processOptions != null)
        {
            foreach (var opt in processOptions)
                opt.Display = ProcessDisplayHelper.GetProcessNameTextOrDash(opt.Value);
        }

        // 「关联工段」筛选选项：值仍是工段 Key，显示改用工段中文名
        if (_filterContextOptions.TryGetValue("RelatedSection", out var sectionOptions) && sectionOptions != null)
        {
            foreach (var opt in sectionOptions)
                opt.Display = SectionDisplayHelper.GetSectionNameText(opt.Value);
        }
    }

    // ========== 生产模式候选（设备「关联生产模式」用） ==========

    private async Task LoadProcessOptionsAsync()
    {
        var result = await ProcessDefinitionService.GetEnabledProcessesAsync();
        _processOptions = result.Success && result.Data != null ? result.Data : new List<ProcessInfoDto>();
    }

    // ========== 区域车间候选（设备「所在区域」用） ==========

    private async Task LoadWorkshopAreaOptionsAsync()
    {
        // 候选 = 区域车间字典启用项 ∪ 设备台账现有值（允许手填档案外值）
        var result = await EquipmentService.GetLocationOptionsAsync();
        _workshopAreaOptions = result.Success && result.Data != null ? result.Data : new List<string>();
    }

    // ========== 工段候选（「关联工段」行内多选） ==========

    private async Task LoadSectionOptionsAsync()
    {
        try
        {
            var r = await StandardWorkDayService.GetEnabledSectionsAsync();
            if (r.Success && r.Data != null)
                _sectionOptions = r.Data
                    .OrderBy(x => x.DisplayOrder)
                    .Select(x => (x.SectionKey, SectionDisplayHelper.GetSectionNameText(x.SectionKey)))
                    .ToList();
            else
                _sectionOptions = SectionKeys.All.Select(k => (k, SectionDisplayHelper.GetSectionNameText(k))).ToList();
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载工段选项失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Warning);
            _sectionOptions = SectionKeys.All.Select(k => (k, SectionDisplayHelper.GetSectionNameText(k))).ToList();
        }
    }

    // ========== 点检/保养负责人候选（员工名单，可多选） ==========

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

    private Task<IEnumerable<string>> SearchWorkshopAreaAsync(string? keyword)
    {
        if (_workshopAreaOptions.Count == 0)
            return Task.FromResult<IEnumerable<string>>(Array.Empty<string>());
        if (string.IsNullOrWhiteSpace(keyword))
            return Task.FromResult<IEnumerable<string>>(_workshopAreaOptions);
        var kw = keyword.Trim();
        return Task.FromResult<IEnumerable<string>>(
            _workshopAreaOptions.Where(o => o.Contains(kw, StringComparison.OrdinalIgnoreCase)));
    }

    // ========== 多值串辅助（关联工段/生产模式 = 英文 Key 逗号串；负责人 = 「、」拼接） ==========

    private static List<string> SplitKeys(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? new List<string>()
            : text.Split(new[] { ',', '，', '、', ';', '；' },
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

    private static string? JoinKeys(IEnumerable<string>? values)
    {
        var list = values?
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return list == null || list.Count == 0 ? null : string.Join(",", list);
    }

    private static List<string> SplitPersons(string? text) => SplitKeys(text);

    private static string? JoinPersons(IEnumerable<string>? values)
    {
        var list = values?
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return list == null || list.Count == 0 ? null : string.Join("、", list);
    }

    /// <summary>工段候选：启用工段 + 当前已选（防止历史 Key 在候选里消失而无法取消）</summary>
    private List<(string Key, string Text)> GetSectionOptions(string? current)
    {
        var opts = new List<(string Key, string Text)>(_sectionOptions);
        foreach (var key in SplitKeys(current))
        {
            if (!opts.Any(o => string.Equals(o.Key, key, StringComparison.OrdinalIgnoreCase)))
                opts.Add((key, SectionDisplayHelper.GetSectionNameText(key)));
        }
        return opts;
    }

    /// <summary>生产模式候选：启用生产模式 + 当前已选</summary>
    private List<ProcessInfoDto> GetProcessOptions(string? current)
    {
        var opts = new List<ProcessInfoDto>(_processOptions);
        foreach (var key in SplitKeys(current))
        {
            if (!opts.Any(o => string.Equals(o.ProcessKey, key, StringComparison.OrdinalIgnoreCase)))
                opts.Add(new ProcessInfoDto { ProcessKey = key, ProcessName = ProcessDisplayHelper.GetProcessNameTextOrDash(key) });
        }
        return opts;
    }

    /// <summary>负责人候选：员工名单 + 当前已选</summary>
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

    /// <summary>关联工段多值串 → 中文名（「、」连接）</summary>
    private static string FormatSectionNames(string? raw)
    {
        var parts = SplitKeys(raw);
        return parts.Count == 0 ? "" : string.Join("、", parts.Select(p => SectionDisplayHelper.GetSectionNameText(p)));
    }

    /// <summary>关联生产模式多值串 → 中文名（「、」连接）</summary>
    private static string FormatProcessNames(string? raw)
    {
        var parts = SplitKeys(raw);
        return parts.Count == 0 ? "" : string.Join("、", parts.Select(p => ProcessDisplayHelper.GetProcessNameTextOrDash(p)));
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

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("equipment", ColumnPrefsVersion);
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

        var savedState = await PageState.LoadAsync("equipments");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "createdtime";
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

        // 先取车间/生产模式/工段/员工候选，再构建筛选上下文（区域车间要并入车间名、生产模式要显示中文）
        await LoadWorkshopAreaOptionsAsync();
        await LoadProcessOptionsAsync();
        await LoadSectionOptionsAsync();
        await LoadPersonOptionsAsync();
        await LoadFilterContextsAsync();
        await LoadOpenRepairSummaryAsync();
        await LoadEquipmentAttentionAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#equipment-list-table"))
                _isArrowNavSetup = false;
        }

        // 分组标题栏：测量实际列宽 + 同步滚动
        await JS.InvokeVoidAsync("initGroupHeaders", "#equipment-list-table");
    }

    private void NavigateToCreate() => Navigation.NavigateTo("/equipment/create");

    // ========== 维修提醒卡片 ==========

    private async Task LoadOpenRepairSummaryAsync()
    {
        if (_loadingRepairSummary) return;
        _loadingRepairSummary = true;
        try
        {
            var response = await RepairOrderService.GetOpenRepairSummaryAsync(5);
            if (response.Success && response.Data != null)
                _openRepairSummary = response.Data;
        }
        finally
        {
            _loadingRepairSummary = false;
            StateHasChanged();
        }
    }

    private async Task LoadEquipmentAttentionAsync()
    {
        if (_loadingAttention) return;
        _loadingAttention = true;
        try
        {
            var response = await EquipmentService.GetAttentionSummaryAsync(5);
            if (response.Success && response.Data != null)
                _equipmentAttention = response.Data;
        }
        finally
        {
            _loadingAttention = false;
            StateHasChanged();
        }
    }

    /// <summary>卡片是否显示（四类待办任一 > 0）</summary>
    private bool HasReminders =>
        (_openRepairSummary != null && (_openRepairSummary.PendingCount > 0 || _openRepairSummary.InProgressCount > 0))
        || (_equipmentAttention != null && (_equipmentAttention.OverdueInspectionCount > 0 || _equipmentAttention.OverdueMaintCount > 0));

    /// <summary>一级：展开 / 收起提醒明细（默认折叠）。</summary>
    private void ToggleReminders() => _reminderExpanded = !_reminderExpanded;

    /// <summary>二级：展开 / 收起单个分组（默认折叠）。</summary>
    private void ToggleReminderGroup(string group)
    {
        if (!_expandedReminderGroups.Add(group))
            _expandedReminderGroups.Remove(group);
    }

    /// <summary>二级：分组当前是否展开（默认折叠）。</summary>
    private bool IsReminderGroupExpanded(string group) => _expandedReminderGroups.Contains(group);

    /// <summary>相对时长：刚刚 / N 分钟 / N 小时 M 分 / N 天 M 小时 / —</summary>
    private static string FormatElapsed(DateTime? from)
    {
        if (from == null) return "—";
        var span = DateTime.Now - from.Value;
        if (span.TotalMinutes < 1) return "刚刚";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} 分钟";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} 小时 {(int)span.Minutes} 分";
        return $"{(int)span.TotalDays} 天 {(int)span.Hours} 小时";
    }

    // ========== 内联编辑 ==========

    private void StartEdit(EquipmentListDto item)
    {
        _editingIds.Add(item.Id);
        _editCache[item.Id] = new EquipmentEditCache
        {
            EquipmentCode = item.EquipmentCode,
            EquipmentShortName = item.EquipmentShortName,
            EquipmentName = item.EquipmentName,
            ModelNumber = item.ModelNumber,
            TechnicalParams = item.TechnicalParams,
            Manufacturer = item.Manufacturer,
            InstallationDateText = item.InstallationDate?.ToString("yyyy-MM-dd"),
            Remark = item.Remark,
            Location = item.Location,
            RelatedSection = item.RelatedSection,
            RelatedProcessKey = item.RelatedProcessKey,
            NeedInspection = item.NeedInspection,
            InspectionPerson = item.InspectionPerson,
            InspectionCycleDays = item.InspectionCycleDays,
            NeedMaintenance = item.NeedMaintenance,
            MaintPerson = item.MaintPerson,
            MaintCycleDays = item.MaintCycleDays,
            LastRepairDateText = item.LastRepairDate?.ToString("yyyy-MM-dd"),
            LifecycleStatus = item.LifecycleStatus,
            UsageType = item.UsageType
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
        if (string.IsNullOrWhiteSpace(cache.EquipmentCode)) errors.Add("设备编码不能为空");
        if (string.IsNullOrWhiteSpace(cache.EquipmentName)) errors.Add("设备全称不能为空");

        DateTime? installationDate = null;

        if (!string.IsNullOrWhiteSpace(cache.InstallationDateText))
        {
            if (DateTime.TryParse(cache.InstallationDateText, out var parsedInst))
                installationDate = parsedInst;
            else
                errors.Add("安装日期格式无效");
        }

        if (errors.Any())
        {
            Snackbar.Add(string.Join("；", errors), Severity.Error);
            return;
        }

        try
        {
            var request = new UpdateEquipmentRequest
            {
                EquipmentCode = cache.EquipmentCode,
                EquipmentShortName = cache.EquipmentShortName,
                EquipmentName = cache.EquipmentName,
                ModelNumber = cache.ModelNumber,
                TechnicalParams = cache.TechnicalParams,
                Manufacturer = cache.Manufacturer,
                InstallationDate = installationDate,
                Remark = cache.Remark,
                Location = cache.Location ?? "",
                RelatedSection = cache.RelatedSection,
                RelatedProcessKey = cache.RelatedProcessKey,
                NeedInspection = cache.NeedInspection,
                InspectionPerson = cache.InspectionPerson,
                InspectionCycleDays = cache.InspectionCycleDays,
                NeedMaintenance = cache.NeedMaintenance,
                MaintPerson = cache.MaintPerson,
                MaintCycleDays = cache.MaintCycleDays,
                LifecycleStatus = cache.LifecycleStatus,
                UsageType = cache.UsageType
            };

            var result = await EquipmentService.UpdateAsync(id, request);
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

    private async Task DeleteItem(EquipmentListDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
        {
            ["ContentText"] = $"确定要删除设备 \"{item.EquipmentName}\" 吗？\n\n删除后数据将不可恢复！",
            ["ConfirmText"] = "确认删除",
            ["Color"] = Color.Error
        });
        var dialogResult = await dialog.Result;
        if (!dialogResult.Canceled)
        {
            try
            {
                var result = await EquipmentService.DeleteAsync(item.Id);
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
            Snackbar.Add("请先选择要打印的设备记录", Severity.Warning);
            return;
        }
        try
        {
            var ids = selectedIds.ToArray();
            var columns = GetPrintColumnDefs();
            var request = new EquipmentPrintBatchRequest { Ids = ids, Columns = columns };
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.Equipment}/print-batch-file";
            var json = JsonSerializer.Serialize(request);
            Snackbar.Add("正在生成PDF...", Severity.Info);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    /// <summary>
    /// 打印选中设备的二维码标签
    /// </summary>
    private async Task PrintQrCodes()
    {
        var items = _pageItems.Where(i => selectedIds.Contains(i.Id)).ToList();
        if (items.Count == 0) return;

        var codes = items.Select(i => i.EquipmentCode).ToList();
        await JS.InvokeVoidAsync("MES.printQrCodes", codes);
    }

    /// <summary>
    /// 打印单个设备的二维码标签
    /// </summary>
    private async Task PrintSingleQrCode(EquipmentListDto item)
    {
        await JS.InvokeVoidAsync("MES.printQrCodes", new List<string> { item.EquipmentCode });
    }

    // ========== 单元格渲染 ==========

    private RenderFragment RenderCell(EquipmentListDto item, ColumnDef col) => builder =>
    {
        if (_editingIds.Contains(item.Id) && _editCache.TryGetValue(item.Id, out var cache))
        {
            RenderEditCell(item, cache, col)(builder);
            return;
        }

        switch (col.Key)
        {
            case "EquipmentCode":
                builder.AddContent(0, item.EquipmentCode);
                break;
            case "EquipmentShortName":
                builder.AddContent(0, item.EquipmentShortName);
                break;
            case "EquipmentName":
                builder.AddContent(0, item.EquipmentName);
                break;
            case "ModelNumber":
                builder.AddContent(0, item.ModelNumber);
                break;
            case "TechnicalParams":
                CellClampHelper.AddClampedText(builder, item.TechnicalParams);
                break;
            case "Manufacturer":
                builder.AddContent(0, item.Manufacturer);
                break;
            case "InstallationDate":
                builder.AddContent(0, item.InstallationDate?.ToString("yyyy-MM-dd"));
                break;
            case "Location":
                builder.AddContent(0, item.Location);
                break;
            case "RelatedSection":
                builder.AddContent(0, FormatSectionNames(item.RelatedSection));
                break;
            case "RelatedProcessKey":
                builder.AddContent(0, FormatProcessNames(item.RelatedProcessKey));
                break;
            case "LifecycleStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetLifecycleStatusColor(item.LifecycleStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetLifecycleStatusText(item.LifecycleStatus))));
                builder.CloseComponent();
                break;
            case "UsageType":
                builder.AddContent(0, DisplayHelper.GetUsageTypeText(item.UsageType));
                break;
            case "RunningStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetRunningStatusColor(item.RunningStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetRunningStatusText(item.RunningStatus))));
                builder.CloseComponent();
                break;
            case "InspectionStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetEquipmentTaskStatusColor(item.InspectionStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetEquipmentTaskStatusText(item.InspectionStatus))));
                builder.CloseComponent();
                break;
            case "NeedInspection":
                builder.AddContent(0, DisplayHelper.GetYesNoText(item.NeedInspection));
                break;
            case "InspectionPerson":
                builder.AddContent(0, MES.Core.Helpers.OperatorNameHelper.ToNamesOnly(item.InspectionPerson));
                break;
            case "InspectionCycleDays":
                builder.AddContent(0, item.InspectionCycleDays > 0 ? item.InspectionCycleDays.ToString() : "");
                break;
            case "LastInspectionDate":
                builder.AddContent(0, item.LastInspectionDate?.ToString("yyyy-MM-dd"));
                break;
            case "MaintStatus":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetEquipmentTaskStatusColor(item.MaintStatus));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetEquipmentTaskStatusText(item.MaintStatus))));
                builder.CloseComponent();
                break;
            case "NeedMaintenance":
                builder.AddContent(0, DisplayHelper.GetYesNoText(item.NeedMaintenance));
                break;
            case "MaintPerson":
                builder.AddContent(0, MES.Core.Helpers.OperatorNameHelper.ToNamesOnly(item.MaintPerson));
                break;
            case "MaintCycleDays":
                builder.AddContent(0, item.MaintCycleDays > 0 ? item.MaintCycleDays.ToString() : "");
                break;
            case "LastMaintDate":
                builder.AddContent(0, item.LastMaintDate?.ToString("yyyy-MM-dd"));
                break;
            case "LastRepairDate":
                builder.AddContent(0, item.LastRepairDate?.ToString("yyyy-MM-dd"));
                break;
            case "Remark":
                CellClampHelper.AddClampedText(builder, item.Remark);
                break;
            default:
                builder.AddContent(0, "");
                break;
        }
    };

    private RenderFragment RenderEditCell(EquipmentListDto item, EquipmentEditCache cache, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "EquipmentCode":
                // 设备编码创建后不可修改，编辑态只读展示
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "ReadOnly", true);
                builder.AddAttribute(5, "Value", cache.EquipmentCode);
                builder.CloseComponent();
                break;
            case "EquipmentShortName":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.EquipmentShortName);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.EquipmentShortName = v));
                builder.CloseComponent();
                break;
            case "EquipmentName":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.EquipmentName);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.EquipmentName = v));
                builder.CloseComponent();
                break;
            case "ModelNumber":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.ModelNumber);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.ModelNumber = v));
                builder.CloseComponent();
                break;
            case "TechnicalParams":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.TechnicalParams);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.TechnicalParams = v));
                builder.CloseComponent();
                break;
            case "Manufacturer":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.Manufacturer);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.Manufacturer = v));
                builder.CloseComponent();
                break;
            case "InstallationDate":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.InstallationDateText);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string>(this, v => cache.InstallationDateText = v));
                builder.AddAttribute(6, "Placeholder", "yyyy-MM-dd");
                builder.CloseComponent();
                break;
            case "Location":
                builder.OpenComponent<MudAutocomplete<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "CoerceValue", true);
                builder.AddAttribute(5, "ResetValueOnEmptyText", false);
                builder.AddAttribute(6, "SearchFunc", (Func<string?, Task<IEnumerable<string>>>)SearchWorkshopAreaAsync);
                builder.AddAttribute(7, "Value", cache.Location);
                builder.AddAttribute(8, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.Location = v));
                // MudAutocomplete.MaxItems 默认只显示 10 项，区域车间可超过该数 → 放开
                builder.AddAttribute(9, "MaxItems", int.MaxValue);
                builder.CloseComponent();
                break;
            case "RelatedSection":
                // 关联工段：多选（勾选多个工段，存英文 Key 逗号串）
                builder.OpenComponent<MudSelect<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "MultiSelection", true);
                builder.AddAttribute(5, "SelectedValues", SplitKeys(cache.RelatedSection));
                builder.AddAttribute(6, "SelectedValuesChanged", EventCallback.Factory.Create<IEnumerable<string>>(this, v => cache.RelatedSection = JoinKeys(v)));
                builder.AddAttribute(7, "ToStringFunc", (Func<string, string>)(v => SectionDisplayHelper.GetSectionNameText(v)));
                builder.AddAttribute(8, "MultiSelectionDelimiter", "、");
                builder.AddAttribute(9, "PopoverClass", "cell-multi-select-popover");
                builder.AddAttribute(10, "ChildContent", (RenderFragment)(cb =>
                {
                    foreach (var opt in GetSectionOptions(cache.RelatedSection))
                    {
                        cb.OpenComponent<MudSelectItem<string>>(0);
                        cb.AddAttribute(1, "Value", opt.Key);
                        cb.AddAttribute(2, "Text", opt.Text);
                        cb.AddAttribute(3, "ChildContent", (RenderFragment)(b => b.AddContent(0, opt.Text)));
                        cb.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;
            case "RelatedProcessKey":
                // 关联生产模式：多选（勾选多个生产模式，存英文 Key 逗号串）
                builder.OpenComponent<MudSelect<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "MultiSelection", true);
                builder.AddAttribute(5, "SelectedValues", SplitKeys(cache.RelatedProcessKey));
                builder.AddAttribute(6, "SelectedValuesChanged", EventCallback.Factory.Create<IEnumerable<string>>(this, v => cache.RelatedProcessKey = JoinKeys(v)));
                builder.AddAttribute(7, "ToStringFunc", (Func<string, string>)(v => ProcessDisplayHelper.GetProcessNameTextOrDash(v)));
                builder.AddAttribute(8, "MultiSelectionDelimiter", "、");
                builder.AddAttribute(9, "PopoverClass", "cell-multi-select-popover");
                builder.AddAttribute(10, "ChildContent", (RenderFragment)(cb =>
                {
                    foreach (var p in GetProcessOptions(cache.RelatedProcessKey))
                    {
                        cb.OpenComponent<MudSelectItem<string>>(0);
                        cb.AddAttribute(1, "Value", p.ProcessKey);
                        cb.AddAttribute(2, "Text", p.ProcessName);
                        cb.AddAttribute(3, "ChildContent", (RenderFragment)(b => b.AddContent(0, p.ProcessName)));
                        cb.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;
            case "LifecycleStatus":
                builder.OpenComponent<MudSelect<LifecycleStatus>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.LifecycleStatus);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<LifecycleStatus>(this, v => cache.LifecycleStatus = v));
                builder.AddAttribute(6, "PopoverClass", "cell-enum-select-popover");
                builder.AddAttribute(7, "ChildContent", (RenderFragment)(cb =>
                {
                    foreach (var opt in DisplayHelper.GetEnumOptions<LifecycleStatus>())
                    {
                        cb.OpenComponent<MudSelectItem<LifecycleStatus>>(0);
                        cb.AddAttribute(1, "Value", Enum.Parse<LifecycleStatus>(opt.Value));
                        cb.AddAttribute(2, "Text", opt.Display);
                        cb.AddAttribute(3, "ChildContent", (RenderFragment)(b => b.AddContent(0, opt.Display)));
                        cb.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;
            case "UsageType":
                builder.OpenComponent<MudSelect<UsageType>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.UsageType);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<UsageType>(this, v => cache.UsageType = v));
                builder.AddAttribute(6, "PopoverClass", "cell-enum-select-popover");
                builder.AddAttribute(7, "ChildContent", (RenderFragment)(cb =>
                {
                    foreach (var opt in DisplayHelper.GetEnumOptions<UsageType>())
                    {
                        cb.OpenComponent<MudSelectItem<UsageType>>(0);
                        cb.AddAttribute(1, "Value", Enum.Parse<UsageType>(opt.Value));
                        cb.AddAttribute(2, "Text", opt.Display);
                        cb.AddAttribute(3, "ChildContent", (RenderFragment)(b => b.AddContent(0, opt.Display)));
                        cb.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;
            case "RunningStatus":
            case "InspectionStatus":
            case "MaintStatus":
                // 组4 运行情况：实时只读显示
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                if (col.Key == "RunningStatus")
                {
                    builder.AddAttribute(2, "Color", DisplayHelper.GetRunningStatusColor(item.RunningStatus));
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetRunningStatusText(item.RunningStatus))));
                }
                else
                {
                    var st = col.Key == "InspectionStatus" ? item.InspectionStatus : item.MaintStatus;
                    builder.AddAttribute(2, "Color", DisplayHelper.GetEquipmentTaskStatusColor(st));
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetEquipmentTaskStatusText(st))));
                }
                builder.CloseComponent();
                break;
            case "LastInspectionDate":
                builder.AddContent(0, item.LastInspectionDate?.ToString("yyyy-MM-dd"));
                break;
            case "LastMaintDate":
                builder.AddContent(0, item.LastMaintDate?.ToString("yyyy-MM-dd"));
                break;
            case "NeedInspection":
                builder.OpenComponent<MudCheckBox<bool>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Value", cache.NeedInspection);
                builder.AddAttribute(3, "ValueChanged", EventCallback.Factory.Create<bool>(this, v => cache.NeedInspection = v));
                builder.CloseComponent();
                break;
            case "InspectionPerson":
                builder.OpenComponent<MudSelect<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "MultiSelection", true);
                builder.AddAttribute(5, "SelectedValues", SplitPersons(cache.InspectionPerson));
                builder.AddAttribute(6, "SelectedValuesChanged", EventCallback.Factory.Create<IEnumerable<string>>(this, v => cache.InspectionPerson = JoinPersons(v)));
                builder.AddAttribute(7, "ToStringFunc", (Func<string, string>)(s => s));
                builder.AddAttribute(8, "MultiSelectionDelimiter", "、");
                builder.AddAttribute(9, "PopoverClass", "operator-select-popover");
                builder.AddAttribute(10, "ChildContent", (RenderFragment)(cb =>
                {
                    foreach (var opt in GetPersonOptions(cache.InspectionPerson))
                    {
                        cb.OpenComponent<MudSelectItem<string>>(0);
                        cb.AddAttribute(1, "Value", opt);
                        cb.AddAttribute(2, "ChildContent", (RenderFragment)(b => b.AddContent(0, opt)));
                        cb.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;
            case "InspectionCycleDays":
                builder.OpenComponent<MudNumericField<int?>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "HideSpinButtons", true);
                builder.AddAttribute(5, "Value", cache.InspectionCycleDays);
                builder.AddAttribute(6, "ValueChanged", EventCallback.Factory.Create<int?>(this, v => cache.InspectionCycleDays = v ?? 0));
                builder.CloseComponent();
                break;
            case "NeedMaintenance":
                builder.OpenComponent<MudCheckBox<bool>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Value", cache.NeedMaintenance);
                builder.AddAttribute(3, "ValueChanged", EventCallback.Factory.Create<bool>(this, v => cache.NeedMaintenance = v));
                builder.CloseComponent();
                break;
            case "MaintPerson":
                builder.OpenComponent<MudSelect<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "MultiSelection", true);
                builder.AddAttribute(5, "SelectedValues", SplitPersons(cache.MaintPerson));
                builder.AddAttribute(6, "SelectedValuesChanged", EventCallback.Factory.Create<IEnumerable<string>>(this, v => cache.MaintPerson = JoinPersons(v)));
                builder.AddAttribute(7, "ToStringFunc", (Func<string, string>)(s => s));
                builder.AddAttribute(8, "MultiSelectionDelimiter", "、");
                builder.AddAttribute(9, "PopoverClass", "operator-select-popover");
                builder.AddAttribute(10, "ChildContent", (RenderFragment)(cb =>
                {
                    foreach (var opt in GetPersonOptions(cache.MaintPerson))
                    {
                        cb.OpenComponent<MudSelectItem<string>>(0);
                        cb.AddAttribute(1, "Value", opt);
                        cb.AddAttribute(2, "ChildContent", (RenderFragment)(b => b.AddContent(0, opt)));
                        cb.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;
            case "MaintCycleDays":
                builder.OpenComponent<MudNumericField<int?>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "HideSpinButtons", true);
                builder.AddAttribute(5, "Value", cache.MaintCycleDays);
                builder.AddAttribute(6, "ValueChanged", EventCallback.Factory.Create<int?>(this, v => cache.MaintCycleDays = v ?? 0));
                builder.CloseComponent();
                break;
            case "LastRepairDate":
                builder.AddContent(0, cache.LastRepairDateText);
                break;
            case "Remark":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Size", Size.Small);
                builder.AddAttribute(4, "Value", cache.Remark);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => cache.Remark = v));
                builder.CloseComponent();
                break;
        }
    };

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
        await PageState.SaveAsync("equipments", state);
    }
}
