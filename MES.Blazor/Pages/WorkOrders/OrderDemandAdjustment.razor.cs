using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Core.Enums;
using MES.Core.DTOs.WorkOrder;
using MES.Core.DTOs.Shared;
using System.Reflection;
using System.Text.Json;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.WorkOrders;

public partial class OrderDemandAdjustment
{
    private MudTable<OrderDemandAdjustmentDto>? table;
    private List<OrderDemandAdjustmentDto> _pageItems = new();
    private int _totalCount;
    private int _restoredPageIndex;
    private int _currentPageIndex = 1;
    private bool _isFirstLoad = true;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private int _pageSize = 10;

    // 是否具备工单编辑权限（无权限时催单/暂停/强制完成/备注仅只读展示）
    private bool _canEdit;

    // 选中行（WorkOrderId）
    private HashSet<int> _selectedIds = new();

    // 方向键导航
    private bool _isArrowNavSetup;

    // B33 分页汇总
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "TotalQuantity", "TotalWeight"
    };

    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;
    private string _deliveryDateFrom = string.Empty;
    private string _deliveryDateTo = string.Empty;

    // 排序状态
    private string sortColumn = "ScheduleStage";
    private bool sortDescending = true;

    // ========== 行选中 ==========

    private void SelectAllItems(bool selected)
    {
        if (selected)
        {
            foreach (var item in _pageItems)
                _selectedIds.Add(item.WorkOrderId);
        }
        else
        {
            _selectedIds.Clear();
        }
    }

    private void ToggleSelection(OrderDemandAdjustmentDto item, bool selected)
    {
        if (selected)
            _selectedIds.Add(item.WorkOrderId);
        else
            _selectedIds.Remove(item.WorkOrderId);
    }

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // ========== 列定义 ==========
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.Visible).ToList();

    // 列显隐默认布局版本：调整默认显隐后须递增，使已持久化 PageState 失效、新默认立即生效（2026-09-08）
    private const string ColumnLayoutVersion = "v5";
    private string PageStateStorageKey => $"workorders-demand-adjustment-{ColumnLayoutVersion}";

    private static List<ColumnDef> GetAllColumnDefs()
    {
        // G1: 工单基础数据（与工单执行状况读模型 G1 对齐：顺序/默认可见性一致）
        var g1 = new List<ColumnDef>
        {
            new() { Key = "WorkOrderNo",             Label = "工单号",          SortKey = "WorkOrderNo",             FilterType = "string", Width = "120", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "Salesman",                Label = "业务员",          SortKey = "Salesman",                FilterType = "string", Width = "60", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "CustomerShortName",       Label = "客户简称",        SortKey = "CustomerShortName",       FilterType = "string", Width = "60", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "SignDate",                Label = "订单日期",        SortKey = "SignDate",                FilterType = "date", Width = "120", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "DeliveryDate",            Label = "交货日期",        SortKey = "DeliveryDate",            FilterType = "date", Width = "120", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "DelayPenalty",            Label = "延期罚款",        SortKey = "DelayPenalty",            FilterType = "boolean", Width = "60", BoolTrueLabel = "是", BoolFalseLabel = "否", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "SettlementMethod",        Label = "结算方式",        SortKey = "SettlementMethod",        FilterType = "enum", Width = "60", EnumOptions = DisplayHelper.GetEnumFilterOptions<SettlementMethod>(), Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "SalesOrderNo",            Label = "订单号",          SortKey = "SalesOrderNo",            FilterType = "string", Width = "90", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "MaterialName",            Label = "物料名称",        SortKey = "MaterialName",            FilterType = "enum", Width = "60", EnumOptions = DisplayHelper.GetEnumFilterOptions<PipeManufacturingType>(), Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "DeliveryState",           Label = "交货状态",        SortKey = "DeliveryState",           FilterType = "enum", Width = "60", EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>(), GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "DeliveryStateAppendix",   Label = "交态附录",        SortKey = "DeliveryStateAppendix",   FilterType = "string", Width = "60", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "StandardGrade",           Label = "标准牌号",        SortKey = "StandardGrade",           FilterType = "string", Width = "80", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "PlantGrade",              Label = "工厂牌号",        SortKey = "PlantGrade",              FilterType = "string", Width = "60", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "Specification",           Label = "规格",            SortKey = "Specification",           FilterType = "string", Width = "80", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "LengthStatus",            Label = "长度状态",        SortKey = "LengthStatus",            FilterType = "enum", Width = "60", EnumOptions = DisplayHelper.GetEnumFilterOptions<LengthStatus>(), GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "WallThicknessType",       Label = "壁厚类型",        SortKey = "WallThicknessType",       FilterType = "enum", Width = "60", EnumOptions = DisplayHelper.GetEnumFilterOptions<WallThicknessType>(), Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "MinLength",               Label = "最小长度",        SortKey = "MinLength",               FilterType = "number", Width = "60", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "MaxLength",               Label = "最大长度",        SortKey = "MaxLength",               FilterType = "number", Width = "60", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "TotalItemCount",          Label = "含项次数",        SortKey = "TotalItemCount",          FilterType = "number", Width = "60", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "TotalQuantity",           Label = "总支数",          SortKey = "TotalQuantity",           FilterType = "number", Width = "60", GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "TotalMeters",             Label = "总米数",          SortKey = "TotalMeters",             FilterType = "number", Width = "70", Visible = false, GroupKey = 1, GroupName = "基础数据" },
            new() { Key = "TotalWeight",             Label = "总重量",          SortKey = "TotalWeight",             FilterType = "number", Width = "80", GroupKey = 1, GroupName = "基础数据" },
        };

        // G12: 实时关注（与工单执行状况读模型 G3 对齐：顺序一致；原「主号-」前缀已取消，改按工单独立）
        var g12 = new List<ColumnDef>
        {
            new() { Key = "OrderScheduleStage",      Label = "订单阶段",           SortKey = "OrderScheduleStage",      FilterType = "enum", Width = "60", EnumOptions = DisplayHelper.GetOrderScheduleStageOptions(), GroupKey = 12, GroupName = "实时关注" },
            new() { Key = "OrderWorkOrderDistribution", Label = "订单工单分布",    Width = "60", GroupKey = 12, GroupName = "实时关注" },
            new() { Key = "ScheduleStage",           Label = "工单执行阶段",       SortKey = "ScheduleStage",           FilterType = "enum", Width = "80", EnumOptions = DisplayHelper.GetScheduleStageOptions(), GroupKey = 12, GroupName = "实时关注" },
            new() { Key = "UrgencyLevel",            Label = "紧急性",         SortKey = "UrgencyLevel",            FilterType = "string", Width = "80",                              GroupKey = 12, GroupName = "实时关注" },
            new() { Key = "EstimatedProcessCompletionDate",Label = "预计完成日",SortKey = "EstimatedProcessCompletionDate", FilterType = "date", Width = "80", Visible = false, GroupKey = 12, GroupName = "实时关注" },
            new() { Key = "DaysDiffFromDelivery",    Label = "交期相差天数",    SortKey = "DaysDiffFromDelivery",  FilterType = "number", Width = "90", Visible = false, GroupKey = 12, GroupName = "实时关注" },
            new() { Key = "TotalRemainingWorkDays",  Label = "剩余总工量(天)",  SortKey = "TotalRemainingWorkDays", FilterType = "number", Width = "100", Visible = false, GroupKey = 12, GroupName = "实时关注" },
            new() { Key = "CapacityWorkDays",        Label = "产检工量(天)",    SortKey = "CapacityWorkDays",      FilterType = "number", Width = "90", Visible = false, GroupKey = 12, GroupName = "实时关注" },
            new() { Key = "RawMaterialLockRemark",   Label = "原锁类型",        SortKey = "RawMaterialLockRemark",   FilterType = "string", Width = "60", Visible = false,          GroupKey = 12, GroupName = "实时关注" },
        };

        // G13: 工单需求调整（手工编辑，与读模型 G2 Label/宽度对齐）
        var g13 = new List<ColumnDef>
        {
            new() { Key = "IsUrging",              Label = "催单",          SortKey = "IsUrging",              FilterType = "boolean", Width = "60", BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 13, GroupName = "工单需求调整" },
            new() { Key = "IsBatchDelivery",       Label = "分批交货",      SortKey = "IsBatchDelivery",       FilterType = "boolean", Width = "60", BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 13, GroupName = "工单需求调整" },
            new() { Key = "IsPaused",               Label = "暂停",          SortKey = "IsPaused",               FilterType = "boolean", Width = "60", BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 13, GroupName = "工单需求调整" },
            new() { Key = "IsForceCompleted",       Label = "强制完成",      SortKey = "IsForceCompleted",       FilterType = "boolean", Width = "60", BoolTrueLabel = "是", BoolFalseLabel = "否", GroupKey = 13, GroupName = "工单需求调整" },
            new() { Key = "AdjustmentRemark",       Label = "调整备注",      SortKey = "AdjustmentRemark",       FilterType = "string", Width = "60", GroupKey = 13, GroupName = "工单需求调整" },
            new() { Key = "CreatedBy",              Label = "创建人",        SortKey = "CreatedBy",              FilterType = "string", Width = "100", Visible = false, GroupKey = 13, GroupName = "工单需求调整" },
            new() { Key = "CreatedTime",            Label = "创建时间",      SortKey = "CreatedTime",            FilterType = "date", Width = "120", Visible = false, GroupKey = 13, GroupName = "工单需求调整" },
            new() { Key = "UpdatedBy",              Label = "更新人",        SortKey = "UpdatedBy",              FilterType = "string", Width = "100", Visible = false, GroupKey = 13, GroupName = "工单需求调整" },
            new() { Key = "UpdatedTime",            Label = "更新时间",      SortKey = "UpdatedTime",            FilterType = "date", Width = "120", Visible = false, GroupKey = 13, GroupName = "工单需求调整" },
        };

        var all = new List<ColumnDef>();
        all.AddRange(g1);
        all.AddRange(g12);
        all.AddRange(g13);
        return all;
    }


    // ========== 服务端数据加载 ==========

    private async Task<TableData<OrderDemandAdjustmentDto>> LoadDataFromServer(TableState state)
    {
        // 保持 RowsPerPage 与用户选择同步，避免排序/筛选后复位
        _pageSize = state.PageSize;
        var version = ++_loadVersion;

        // 恢复持久化的页码（MudTable 初始化时始终传 page=0）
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

        try
        {
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "ScheduleStage";
            var filtersJson = SerializeFilters();

            var query = new QueryParams
            {
                PageIndex = state.Page + 1,
                PageSize = state.PageSize,
                Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                SortBy = sortBy,
                IsDescending = sortDescending
            };
            if (filtersJson != null)
            {
                query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filtersJson);
            }

            var result = await DemandAdjustmentService.GetPagedAsync(
                query,
                dateFrom: DateTime.TryParse(_dateFrom, out var dFrom) ? dFrom : null,
                dateTo: DateTime.TryParse(_dateTo, out var dTo) ? dTo : null,
                deliveryDateFrom: DateTime.TryParse(_deliveryDateFrom, out var ddf) ? ddf : null,
                deliveryDateTo: DateTime.TryParse(_deliveryDateTo, out var ddt) ? ddt : null);

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<OrderDemandAdjustmentDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                ComputePageSums();
                _totalCount = result.Data.TotalCount;
                _currentPageIndex = state.Page + 1;
                await SavePageStateAsync();
            }
            else
            {
                _pageItems = new();
                _pageSums.Clear();
                _totalCount = 0;
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            _pageItems = new();
            _totalCount = 0;
        }

        return new TableData<OrderDemandAdjustmentDto>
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
            var result = await DemandAdjustmentService.GetFilterContextsAsync();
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
                    "UrgencyLevel" => DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, v) ?? v,
                    "RawMaterialLockRemark" => DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, v) ?? v,
                    _ => v
                },
                Count = 0
            }).ToList();
        }

        // DelayPenalty 列显示中文
        if (_filterContextOptions.TryGetValue("DelayPenalty", out var delayOptions))
        {
            foreach (var opt in delayOptions)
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

    // ========== 列显隐事件 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SavePageStateAsync();
    }

    private async Task ResetColumnDisplay()
    {
        var defaults = GetAllColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns);
        _allColumns = defaults;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task MoveColumnUp(ColumnDef col)
    {
        await SavePageStateAsync();
    }

    private async Task MoveColumnDown(ColumnDef col)
    {
        await SavePageStateAsync();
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
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnDateToChanged(string value)
    {
        _dateTo = value ?? string.Empty;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnDeliveryDateFromChanged(string value)
    {
        _deliveryDateFrom = value ?? string.Empty;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnDeliveryDateToChanged(string value)
    {
        _deliveryDateTo = value ?? string.Empty;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 内联编辑 ==========

    private async Task OnAdjustmentRemarkChanged(OrderDemandAdjustmentDto item, string? newValue)
    {
        item.AdjustmentRemark = newValue;
        await SaveUrgingAsync(item);
    }

    private async Task SaveUrgingAsync(OrderDemandAdjustmentDto item)
    {
        try
        {
            var result = await DemandAdjustmentService.SaveUrgingAsync(item.WorkOrderId, item.IsUrging, item.IsBatchDelivery, item.IsPaused, item.IsForceCompleted, item.AdjustmentRemark);
            if (result.Success)
            {
                Snackbar.Add("保存成功", Severity.Success);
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

    // ========== 分组标题栏同步 ==========

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // 分组标题栏：测量实际列宽 + 同步滚动
        try
        {
            await JS.InvokeVoidAsync("initGroupHeaders", "#workorders-demand-adjustment-list-table");
        }
        catch { }

        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#workorders-demand-adjustment-list-table"))
                _isArrowNavSetup = false;
        }
    }

    // ========== 分组标题栏 ==========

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
            if (gk != lastKey && lastKey.HasValue)
            {
                result.Add(new GroupHeaderInfo
                {
                    GroupKey = groupKey,
                    GroupName = groupName,
                    TotalWidth = totalWidth,
                    ColumnCount = count,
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
                ColumnCount = count,
                CssClass = GetHeaderGroupCss(groupKey, true)
            });
        }
        return result;
    }

    // ========== 分组 CSS ==========

    private static string GetHeaderGroupCss(int? groupKey, bool isGroupStart)
    {
        var cls = groupKey switch
        {
            1 => "col-g1",
            7 => "col-g7",
            12 => "col-g12",
            13 => "col-g13",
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
            7 => "col-g7-cell",
            12 => "col-g12-cell",
            13 => "col-g13-cell",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        var authState = await AuthProvider.GetAuthenticationStateAsync();
        _canEdit = Roles.Policies.WorkOrderEdit
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Any(r => authState.User.IsInRole(r.Trim()));

        _allColumns = GetAllColumnDefs();

        // 恢复排序/筛选/列显隐状态
        var savedState = await PageState.LoadAsync(PageStateStorageKey);
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "ScheduleStage";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
            _dateFrom = savedState.Extras?.ContainsKey("dateFrom") == true ? savedState.Extras["dateFrom"] ?? string.Empty : string.Empty;
            _dateTo = savedState.Extras?.ContainsKey("dateTo") == true ? savedState.Extras["dateTo"] ?? string.Empty : string.Empty;
            _deliveryDateFrom = savedState.Extras?.ContainsKey("deliveryDateFrom") == true ? savedState.Extras["deliveryDateFrom"] ?? string.Empty : string.Empty;
            _deliveryDateTo = savedState.Extras?.ContainsKey("deliveryDateTo") == true ? savedState.Extras["deliveryDateTo"] ?? string.Empty : string.Empty;
            _restoredPageIndex = Math.Max(0, savedState.PageIndex - 1);

            // 恢复列显隐
            if (savedState.Extras?.ContainsKey("columnVisibility") == true)
            {
                try
                {
                    var raw = savedState.Extras["columnVisibility"];
                    var visibleKeys = JsonSerializer.Deserialize<List<string>>(raw);
                    if (visibleKeys != null)
                    {
                        var visibleSet = new HashSet<string>(visibleKeys);
                        foreach (var col in _allColumns)
                            col.Visible = visibleSet.Contains(col.Key);
                    }
                }
                catch { }
            }

            // 恢复列宽覆写
            if (savedState.Extras?.ContainsKey("columnWidths") == true)
            {
                try
                {
                    var widths = JsonSerializer.Deserialize<Dictionary<string, string>>(savedState.Extras["columnWidths"]);
                    if (widths != null)
                    {
                        foreach (var col in _allColumns)
                        {
                            if (widths.TryGetValue(col.Key, out var w) && !string.IsNullOrWhiteSpace(w))
                                col.UserWidth = w;
                        }
                    }
                }
                catch { }
            }

            // 恢复列筛选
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

        // 状态恢复后重新加载表格数据
        if (savedState != null && table != null)
            await table.ReloadServerData();

        // 加载筛选上下文
        await LoadFilterContextsAsync();
    }

    // ========== 单元格渲染 ==========

    private RenderFragment RenderCell(OrderDemandAdjustmentDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "WorkOrderNo":
                builder.AddContent(0, item.WorkOrderNo);
                break;
            case "Salesman":
                builder.AddContent(0, item.Salesman);
                break;
            case "CustomerShortName":
                builder.AddContent(0, item.CustomerShortName ?? "-");
                break;
            case "SignDate":
                builder.AddContent(0, item.SignDate.ToString("yyyy-MM-dd"));
                break;
            case "DeliveryDate":
                builder.AddContent(0, item.DeliveryDate.ToString("yyyy-MM-dd"));
                break;
            case "DelayPenalty":
                builder.AddContent(0, item.DelayPenaltyText);
                break;
            case "SettlementMethod":
                builder.AddContent(0, DisplayHelper.GetSettlementMethodText(item.SettlementMethod));
                break;
            case "SalesOrderNo":
                builder.AddContent(0, item.SalesOrderNo);
                break;
            case "MaterialName":
                builder.AddContent(0, DisplayHelper.GetPipeManufacturingTypeText(item.MaterialName));
                break;
            case "DeliveryState":
                builder.AddContent(0, DisplayHelper.GetDeliveryStateText(item.DeliveryState));
                break;
            case "DeliveryStateAppendix":
                builder.AddContent(0, item.DeliveryStateAppendix ?? "-");
                break;
            case "StandardGrade":
                builder.AddContent(0, item.StandardGrade ?? "-");
                break;
            case "PlantGrade":
                builder.AddContent(0, item.PlantGrade);
                break;
            case "Specification":
                builder.AddContent(0, item.Specification);
                break;
            case "LengthStatus":
                builder.AddContent(0, DisplayHelper.GetWorkOrderLengthStatusText(item.LengthStatus));
                break;
            case "WallThicknessType":
                builder.AddContent(0, DisplayHelper.GetWallThicknessTypeText(item.WallThicknessType));
                break;
            case "MinLength":
                builder.AddContent(0, item.MinLength?.ToString("G29") ?? "-");
                break;
            case "MaxLength":
                builder.AddContent(0, item.MaxLength?.ToString("G29") ?? "-");
                break;
            case "TotalItemCount":
                builder.AddContent(0, item.TotalItemCount);
                break;
            case "TotalQuantity":
                builder.AddContent(0, item.TotalQuantity);
                break;
            case "TotalMeters":
                builder.AddContent(0, ((int)item.TotalMeters).ToString());
                break;
            case "TotalWeight":
                builder.AddContent(0, ((int)item.TotalWeight).ToString());
                break;
            case "OrderScheduleStage":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", item.OrderScheduleStage.HasValue ? DisplayHelper.GetScheduleStageColor(item.OrderScheduleStage.Value) : Color.Default);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.OrderScheduleStageText)));
                builder.CloseComponent();
                break;
            case "OrderWorkOrderDistribution":
                builder.AddContent(0, item.OrderWorkOrderDistribution ?? "-");
                break;
            case "ScheduleStage":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetScheduleStageColor(item.ScheduleStage));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.ScheduleStageText)));
                builder.CloseComponent();
                break;
            case "TotalRemainingWorkDays":
                builder.AddContent(0, item.TotalRemainingWorkDays.HasValue ? $"{item.TotalRemainingWorkDays}天" : "-");
                break;
            case "CapacityWorkDays":
                builder.AddContent(0, item.CapacityWorkDays.HasValue ? $"{item.CapacityWorkDays}天" : "-");
                break;
            case "UrgencyLevel":
                if (!string.IsNullOrEmpty(item.UrgencyLevel))
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", DisplayHelper.GetUrgencyColor(item.UrgencyLevel));
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, item.UrgencyLevel))));
                    builder.CloseComponent();
                }
                else
                {
                    builder.AddContent(0, "-");
                }
                break;
            case "EstimatedProcessCompletionDate":
                builder.AddContent(0, item.EstimatedProcessCompletionDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "DaysDiffFromDelivery":
                builder.AddContent(0, item.DaysDiffFromDelivery.HasValue ? $"{item.DaysDiffFromDelivery}天" : "-");
                break;
            case "RawMaterialLockRemark":
                builder.AddContent(0, DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, item.RawMaterialLockRemark) ?? "-");
                break;
            case "IsUrging":
                if (!_canEdit)
                {
                    builder.AddContent(0, item.IsUrging ? "是" : "否");
                    break;
                }
                // 内联编辑：Switch 切换催单状态
                builder.OpenElement(0, "div");
                builder.AddAttribute(1, "style", "display:flex; align-items:center; gap:4px;");
                builder.OpenComponent<MudSwitch<bool>>(2);
                builder.AddAttribute(3, "Value", item.IsUrging);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<bool>(this, async v =>
                {
                    item.IsUrging = v;
                    await SaveUrgingAsync(item);
                }));
                builder.AddAttribute(5, "Color", Color.Primary);
                builder.AddAttribute(6, "Dense", true);
                builder.CloseComponent();
                builder.AddContent(7, item.IsUrging ? "是" : "否");
                builder.CloseElement();
                break;
            case "IsBatchDelivery":
                if (!_canEdit)
                {
                    builder.AddContent(0, item.IsBatchDelivery ? "是" : "否");
                    break;
                }
                // 内联编辑：Switch 切换分批交货
                builder.OpenElement(0, "div");
                builder.AddAttribute(1, "style", "display:flex; align-items:center; gap:4px;");
                builder.OpenComponent<MudSwitch<bool>>(2);
                builder.AddAttribute(3, "Value", item.IsBatchDelivery);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<bool>(this, async v =>
                {
                    item.IsBatchDelivery = v;
                    await SaveUrgingAsync(item);
                }));
                builder.AddAttribute(5, "Color", Color.Primary);
                builder.AddAttribute(6, "Dense", true);
                builder.CloseComponent();
                builder.AddContent(7, item.IsBatchDelivery ? "是" : "否");
                builder.CloseElement();
                break;
            case "IsPaused":
                if (!_canEdit)
                {
                    builder.AddContent(0, item.IsPaused ? "是" : "否");
                    break;
                }
                // 内联编辑：Switch 切换暂停状态（与强制完成互斥）
                builder.OpenElement(0, "div");
                builder.AddAttribute(1, "style", "display:flex; align-items:center; gap:4px;");
                builder.OpenComponent<MudSwitch<bool>>(2);
                builder.AddAttribute(3, "Value", item.IsPaused);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<bool>(this, async v =>
                {
                    item.IsPaused = v;
                    if (v) item.IsForceCompleted = false;
                    await SaveUrgingAsync(item);
                }));
                builder.AddAttribute(5, "Color", Color.Error);
                builder.AddAttribute(6, "Dense", true);
                builder.CloseComponent();
                builder.AddContent(7, item.IsPaused ? "是" : "否");
                builder.CloseElement();
                break;
            case "IsForceCompleted":
                if (!_canEdit)
                {
                    builder.AddContent(0, item.IsForceCompleted ? "是" : "否");
                    break;
                }
                // 内联编辑：Switch 切换强制完成状态（与暂停互斥，置是后执行阶段=工单完成）
                builder.OpenElement(0, "div");
                builder.AddAttribute(1, "style", "display:flex; align-items:center; gap:4px;");
                builder.OpenComponent<MudSwitch<bool>>(2);
                builder.AddAttribute(3, "Value", item.IsForceCompleted);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<bool>(this, async v =>
                {
                    item.IsForceCompleted = v;
                    if (v) item.IsPaused = false;
                    await SaveUrgingAsync(item);
                }));
                builder.AddAttribute(5, "Color", Color.Primary);
                builder.AddAttribute(6, "Dense", true);
                builder.CloseComponent();
                builder.AddContent(7, item.IsForceCompleted ? "是" : "否");
                builder.CloseElement();
                break;
            case "AdjustmentRemark":
                if (!_canEdit)
                {
                    CellClampHelper.AddClampedText(builder, item.AdjustmentRemark ?? "-");
                    break;
                }
                // 内联编辑：文本框
                builder.OpenComponent<MudTextField<string?>>(0);
                builder.AddAttribute(1, "Value", item.AdjustmentRemark);
                builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string?>(this, async v =>
                {
                    await OnAdjustmentRemarkChanged(item, v);
                }));
                builder.AddAttribute(3, "Dense", true);
                builder.AddAttribute(4, "Immediate", true);
                builder.AddAttribute(5, "DebounceInterval", (double)800);
                builder.AddAttribute(6, "Class", "inline-edit-textfield");
                builder.AddAttribute(7, "Style", "min-width:120px;");
                builder.CloseComponent();
                break;
            case "CreatedBy":
                builder.AddContent(0, string.IsNullOrEmpty(item.CreatedBy) ? "-" : item.CreatedBy);
                break;
            case "CreatedTime":
                builder.AddContent(0, item.CreatedTime == default ? "-" : item.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));
                break;
            case "UpdatedBy":
                builder.AddContent(0, string.IsNullOrEmpty(item.UpdatedBy) ? "-" : item.UpdatedBy);
                break;
            case "UpdatedTime":
                builder.AddContent(0, item.UpdatedTime == default ? "-" : item.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));
                break;
        }
    };

    // ========== 颜色 ==========

    // ========== 打印 ==========

    private async Task PrintSelected()
    {
        if (_selectedIds.Count == 0)
        {
            Snackbar.Add("请先选择要打印的行", Severity.Warning);
            return;
        }

        try
        {
            var printColumns = _visibleColumns
                .Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label })
                .ToList();

            // 只打印当前页面选中的行
            var selectedItems = _pageItems.Where(i => _selectedIds.Contains(i.WorkOrderId)).ToList();

            var printItems = selectedItems.Select(item =>
            {
                var dict = new Dictionary<string, object>();
                foreach (var col in _visibleColumns)
                {
                    dict[col.Key] = ResolvePrintValue(item, col.Key);
                }
                return dict;
            }).ToList();

            var request = new OrderDemandAdjustmentPrintRequest
            {
                Title = "工单需求调整",
                Items = printItems,
                Columns = printColumns
            };

            Snackbar.Add("正在生成PDF...", Severity.Info);
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.OrderDemandAdjustment}/print-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private static object ResolvePrintValue(OrderDemandAdjustmentDto item, string key) => key switch
    {
        // 枚举→中文
        "MaterialName" => DisplayHelper.GetPipeManufacturingTypeText(item.MaterialName) ?? "",
        "DeliveryState" => DisplayHelper.GetDeliveryStateText(item.DeliveryState) ?? "",
        "DeliveryStateAppendix" => item.DeliveryStateAppendix ?? "",
        "StandardGrade" => item.StandardGrade ?? "",
        "WallThicknessType" => DisplayHelper.GetWallThicknessTypeText(item.WallThicknessType) ?? "",
        "LengthStatus" => DisplayHelper.GetWorkOrderLengthStatusText(item.LengthStatus) ?? "",
        "SettlementMethod" => DisplayHelper.GetSettlementMethodText(item.SettlementMethod) ?? "",
        "DelayPenalty" => item.DelayPenaltyText,
        "OrderScheduleStage" => item.OrderScheduleStageText,
        "OrderWorkOrderDistribution" => item.OrderWorkOrderDistribution ?? "",
        "ScheduleStage" => item.ScheduleStageText,
        "IsUrging" => item.IsUrging ? "是" : "否",
        "IsBatchDelivery" => item.IsBatchDelivery ? "是" : "否",
        "IsPaused" => item.IsPaused ? "是" : "否",
        "IsForceCompleted" => item.IsForceCompleted ? "是" : "否",
        "AdjustmentRemark" => item.AdjustmentRemark ?? "",
        "CreatedBy" => item.CreatedBy ?? "",
        "CreatedTime" => item.CreatedTime == default ? "" : item.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
        "UpdatedBy" => item.UpdatedBy ?? "",
        "UpdatedTime" => item.UpdatedTime == default ? "" : item.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
        _ => GetRawPropertyValue(item, key)
    };

    private static object GetRawPropertyValue(OrderDemandAdjustmentDto item, string key) => (key switch
    {
        "WorkOrderNo" => item.WorkOrderNo ?? "",
        "Salesman" => item.Salesman ?? "",
        "CustomerShortName" => item.CustomerShortName ?? "",
        "SignDate" => item.SignDate,
        "DeliveryDate" => item.DeliveryDate,
        "SalesOrderNo" => item.SalesOrderNo ?? "",
        "PlantGrade" => item.PlantGrade ?? "",
        "Specification" => item.Specification ?? "",
        "MinLength" => item.MinLength?.ToString("G29") ?? "",
        "MaxLength" => item.MaxLength?.ToString("G29") ?? "",
        "TotalItemCount" => item.TotalItemCount,
        "TotalMeters" => ((int)item.TotalMeters).ToString(),
        "TotalQuantity" => item.TotalQuantity,
        "TotalWeight" => item.TotalWeight,
        "TotalRemainingWorkDays" => item.TotalRemainingWorkDays,
        "CapacityWorkDays" => item.CapacityWorkDays,
        "UrgencyLevel" => DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, item.UrgencyLevel) ?? "",
        "EstimatedProcessCompletionDate" => item.EstimatedProcessCompletionDate,
        "DaysDiffFromDelivery" => item.DaysDiffFromDelivery,
        "RawMaterialLockRemark" => DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, item.RawMaterialLockRemark) ?? "",
        _ => ""
    })!;

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(_dateFrom)) extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrWhiteSpace(_dateTo)) extras["dateTo"] = _dateTo;
        if (!string.IsNullOrWhiteSpace(_deliveryDateFrom)) extras["deliveryDateFrom"] = _deliveryDateFrom;
        if (!string.IsNullOrWhiteSpace(_deliveryDateTo)) extras["deliveryDateTo"] = _deliveryDateTo;
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));

        // 列显隐持久化
        extras["columnVisibility"] = JsonSerializer.Serialize(_allColumns.Where(c => c.Visible).Select(c => c.Key).ToList());
        extras["columnWidths"] = JsonSerializer.Serialize(_allColumns.Where(c => !string.IsNullOrWhiteSpace(c.UserWidth)).ToDictionary(c => c.Key, c => c.UserWidth!));

        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPageIndex,
            Extras = extras
        };
        await PageState.SaveAsync(PageStateStorageKey, state);
    }

    private void ComputePageSums()
    {
        _pageSums.Clear();
        var props = typeof(OrderDemandAdjustmentDto).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        foreach (var key in _summableColumnKeys)
        {
            var prop = props.FirstOrDefault(p => p.Name == key);
            if (prop == null) continue;
            // 页脚 = 当前页每行显示值（逐行向零截断为整数）相加
            _pageSums[key] = PageSumHelper.SumTruncatedInt(_pageItems, prop);
        }
    }

    private string RenderFooterCell(ColumnDef col)
    {
        return _pageSums.GetValueOrDefault(col.Key, "");
    }
}
