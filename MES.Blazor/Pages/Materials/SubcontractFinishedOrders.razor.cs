using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Shared.Constants;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using System.Text.Json;

namespace MES.Blazor.Pages.Materials;

public partial class SubcontractFinishedOrders
{
    private MudTable<SubcontractFinishedOrderDto>? table;
    private List<SubcontractFinishedOrderDto> _pageItems = new();
    private int _totalCount;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _currentPage = 1;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;

    // ========== 汇总折叠卡片（懒加载） ==========
    private bool _showInProgress;
    private bool _isLoadingInProgress;
    private SubcontractFinishedInProgressResultDto? _inProgressData;

    private bool _showMonthly;
    private bool _isLoadingMonthly;
    private SubcontractFinishedMonthlyResultDto? _monthlyData;

    // ========== 「委外制成品未完成」卡片点击联动筛选 ==========
    private SubcontractFinishedLinkFilterDto? _finishedLinkFilter;
    private string? _finishedLinkLabel;

    private string sortColumn = "OrderDate";
    private bool sortDescending = true;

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

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // ========== 分页汇总 ==========
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "OutQuantity", "OutWeight", "TotalAmount", "ActualOut", "TargetRecovered", "NonTargetRecovered",
        "TargetQuantity", "TargetWeight",
    };

    // ========== 列定义 ==========

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    // 分组键：1 基本信息 / 2 发出物料 / 3 回收目标 / 4 回收汇总 / 5 其他
    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // ===== ① 基本信息 =====
        new() { Key = "OrderNo",              Label = "委外单号",       SortKey = "OrderNo",              FilterType = "string", Width = "160", GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "WorkOrderNo",          Label = "工单号",         SortKey = "WorkOrderNo",          FilterType = "string", Width = "150", GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "UrgencyLevel",         Label = "紧急性",                                                               Width = "90",  GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "OrderDate",            Label = "下单日期",       SortKey = "OrderDate",            IsRequired = true,     Width = "110", GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "SupplierName",         Label = "委外单位",       SortKey = "SupplierName",         FilterType = "string", IsRequired = true, Width = "150", GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "ProcessContent",       Label = "加工内容",       SortKey = "ProcessContent",       FilterType = "string", Width = "140", GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "RequiredRecoveryRate", Label = "回收率(%)",      SortKey = "RequiredRecoveryRate", IsRequired = true,     Width = "120", GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "RequireRecoveryDate",  Label = "回收日期",       SortKey = "RequireRecoveryDate",  IsRequired = true,      Width = "120", GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "Remark",               Label = "备注",           SortKey = "Remark",               FilterType = "string", Width = "140", GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "TargetForm",           Label = "目标形态",                                                              Width = "100", GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "MadeCategory",         Label = "委外制成类",                                                             Width = "110", GroupKey = 1, GroupName = "① 基本信息" },

        // ===== ② 发出物料 =====
        new() { Key = "OutMaterialForm",      Label = "物料形态",       SortKey = "OutMaterialForm",      FilterType = "enum",   IsRequired = true, Width = "100", GroupKey = 2, GroupName = "② 发出物料",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<MaterialForm>() },
        new() { Key = "OutPlantGrade",        Label = "工厂牌号",       SortKey = "OutPlantGrade",        FilterType = "string", IsRequired = true, Width = "100", GroupKey = 2, GroupName = "② 发出物料" },
        new() { Key = "OutSpecification",     Label = "规格",           SortKey = "OutSpecification",     FilterType = "string", IsRequired = true, Width = "120", GroupKey = 2, GroupName = "② 发出物料" },
        new() { Key = "OutManufacturingStatus", Label = "制造状态",     SortKey = "OutManufacturingStatus", FilterType = "enum", Width = "110", GroupKey = 2, GroupName = "② 发出物料",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>() },
        new() { Key = "OutManufacturingStatusAppendix", Label = "制态附录", SortKey = "OutManufacturingStatusAppendix", FilterType = "string", Width = "120", GroupKey = 2, GroupName = "② 发出物料" },
        new() { Key = "OutQuantity",          Label = "计划支数",       SortKey = "OutQuantity",                                Width = "100", GroupKey = 2, GroupName = "② 发出物料",
            HeaderLines = new[] { "计划", "支数" } },
        new() { Key = "OutWeight",            Label = "计划重量(kg)",   SortKey = "OutWeight",            IsRequired = true,     Width = "110", GroupKey = 2, GroupName = "② 发出物料",
            HeaderLines = new[] { "计划", "重量(kg)" } },
        new() { Key = "PricingUnit",          Label = "计价单位",       SortKey = "PricingUnit",          FilterType = "enum",   Width = "100", GroupKey = 2, GroupName = "② 发出物料",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<PricingUnit>() },
        new() { Key = "UnitPrice",            Label = "单价",           SortKey = "UnitPrice",                                  Width = "100", GroupKey = 2, GroupName = "② 发出物料" },
        new() { Key = "TotalAmount",          Label = "估算总价",                                                               Width = "110", GroupKey = 2, GroupName = "② 发出物料",
            HeaderLines = new[] { "估算", "总价" } },
        new() { Key = "ActualOut",            Label = "实发(支/kg)",                                                          Width = "120", GroupKey = 2, GroupName = "② 发出物料",
            HeaderLines = new[] { "实发", "支/kg" } },

        // ===== ③ 回收目标 =====
        new() { Key = "TargetSpecification",  Label = "目标规格",       SortKey = "TargetSpecification",  FilterType = "string", IsRequired = true, Width = "120", GroupKey = 3, GroupName = "③ 回收目标" },
        new() { Key = "TargetManufacturingStatus", Label = "制造状态",  SortKey = "TargetManufacturingStatus", FilterType = "enum", Width = "110", GroupKey = 3, GroupName = "③ 回收目标",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>() },
        new() { Key = "TargetManufacturingStatusAppendix", Label = "制态附录", SortKey = "TargetManufacturingStatusAppendix", FilterType = "string", Width = "120", GroupKey = 3, GroupName = "③ 回收目标" },
        new() { Key = "TargetQuantity",       Label = "目标成品支数",   SortKey = "TargetQuantity",            IsRequired = true,     Width = "120", GroupKey = 3, GroupName = "③ 回收目标",
            HeaderLines = new[] { "目标成品", "支数" } },
        new() { Key = "TargetWeight",         Label = "目标成品重量(kg)", SortKey = "TargetWeight",            IsRequired = true,     Width = "150", GroupKey = 3, GroupName = "③ 回收目标",
            HeaderLines = new[] { "目标成品", "重量(kg)" } },

        // ===== ④ 回收汇总 =====
        new() { Key = "Status",               Label = "状态",           SortKey = "Status",               FilterType = "enum",   Width = "100", GroupKey = 4, GroupName = "④ 回收汇总",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<SubcontractOrderStatus>() },
        new() { Key = "IsForceCompleted",     Label = "强制完成",       SortKey = "IsForceCompleted",     FilterType = "boolean", Width = "90", GroupKey = 4, GroupName = "④ 回收汇总",
            BoolTrueLabel = "是", BoolFalseLabel = "否" },
        new() { Key = "TargetRecovered",      Label = "已回收目标品(支/kg)",                                                      Width = "150", GroupKey = 4, GroupName = "④ 回收汇总",
            HeaderLines = new[] { "已回收目标品", "支/kg" } },
        new() { Key = "NonTargetRecovered",   Label = "已回收非目标品(支/kg)",                                                    Width = "160", GroupKey = 4, GroupName = "④ 回收汇总",
            HeaderLines = new[] { "已回收非目标品", "支/kg" } },

        // ===== 其他（默认隐藏） =====
        new() { Key = "CreatedBy",            Label = "创建人",         SortKey = "createdby",            FilterType = "string", Width = "100", Visible = false, GroupKey = 5, GroupName = "其他" },
        new() { Key = "CreatedTime",          Label = "创建时间",       SortKey = "createdtime",          FilterType = "date",   Width = "130", Visible = false, GroupKey = 5, GroupName = "其他" },
        new() { Key = "UpdatedBy",            Label = "更新人",         SortKey = "updatedby",            FilterType = "string", Width = "100", Visible = false, GroupKey = 5, GroupName = "其他" },
        new() { Key = "UpdatedTime",          Label = "更新时间",       SortKey = "updatedtime",          FilterType = "date",   Width = "130", Visible = false, GroupKey = 5, GroupName = "其他" },
    };

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();

    private async Task SaveColumnPrefs() => await ColumnPrefs.SaveAsync("subcontract_finished_orders_v4", null, _allColumns);

    private async Task ResetColumnDisplay()
    {
        _allColumns = GetAllColumnDefs();
        await SaveColumnPrefs();
        if (table != null) await table.ReloadServerData();
    }

    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();

    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    // ========== 分页汇总 ==========

    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_pageItems.Count == 0) return;

        foreach (var col in _visibleColumns.Where(c => _summableColumnKeys.Contains(c.Key)))
        {
            switch (col.Key)
            {
                case "OutQuantity":
                    _pageSums[col.Key] = _pageItems.Sum(i => i.OutQuantity).ToString();
                    break;
                case "OutWeight":
                    _pageSums[col.Key] = _pageItems.Sum(i => (int)i.OutWeight).ToString();
                    break;
                case "TotalAmount":
                    _pageSums[col.Key] = decimal.Round(_pageItems.Sum(i => i.TotalAmount ?? 0m), 2, MidpointRounding.AwayFromZero).ToString("G29");
                    break;
                case "ActualOut":
                    _pageSums[col.Key] = $"{_pageItems.Sum(i => i.ActualOutQuantity ?? 0)}支/{_pageItems.Sum(i => (int)(i.ActualOutWeight ?? 0m))}kg";
                    break;
                case "TargetRecovered":
                    _pageSums[col.Key] = $"{_pageItems.Sum(i => i.TargetInQuantity ?? 0)}支/{_pageItems.Sum(i => (int)(i.TargetInWeight ?? 0m))}kg";
                    break;
                case "NonTargetRecovered":
                    _pageSums[col.Key] = $"{_pageItems.Sum(i => i.NonTargetInQuantity ?? 0)}支/{_pageItems.Sum(i => (int)(i.NonTargetInWeight ?? 0m))}kg";
                    break;
                case "TargetQuantity":
                    _pageSums[col.Key] = _pageItems.Sum(i => i.TargetQuantity).ToString();
                    break;
                case "TargetWeight":
                    _pageSums[col.Key] = _pageItems.Sum(i => (int)i.TargetWeight).ToString();
                    break;
            }
        }
    }

    private string RenderFooterCell(ColumnDef col)
        => _pageSums.TryGetValue(col.Key, out var sum) ? sum : "-";

    // ========== 服务端数据加载 ==========

    private async Task<TableData<SubcontractFinishedOrderDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "OrderDate";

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
            var filtersJson = SerializeFilters();
            if (filtersJson != null)
                query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filtersJson);

            DateTime? dateFrom = DateTime.TryParse(_dateFrom, out var dFrom) ? dFrom : null;
            DateTime? dateTo = DateTime.TryParse(_dateTo, out var dTo) ? dTo : null;

            var result = await FinishedService.GetPagedAsync(query, status: null, dateFrom: dateFrom, dateTo: dateTo, linkFilter: _finishedLinkFilter);

            // 竞态保护：丢弃过期请求结果
            if (version != _loadVersion)
                return new TableData<SubcontractFinishedOrderDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                _totalCount = result.Data.TotalCount;
                _currentPage = state.Page + 1;
                ComputePageSums();
                BuildTextFilterOptionsFromPage();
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

        return new TableData<SubcontractFinishedOrderDto> { Items = _pageItems, TotalItems = _totalCount };
    }

    private string? SerializeFilters()
    {
        if (_columnFilters.Count == 0) return null;
        var descriptors = new List<FilterDescriptor>();
        foreach (var kvp in _columnFilters)
        {
            if (kvp.Value.Count == 0) continue;
            descriptors.Add(new FilterDescriptor { Field = kvp.Key, Operator = "in", Values = kvp.Value.ToList() });
        }
        return descriptors.Count > 0 ? JsonSerializer.Serialize(descriptors) : null;
    }

    // ========== 筛选上下文（ExcelFilter 下拉选项） ==========

    private void BuildFilterContextOptions()
    {
        _filterContextOptions.Clear();

        // 补充枚举列筛选选项（后端不返回枚举列 DISTINCT 值）
        foreach (var col in _allColumns)
        {
            if (col.FilterType == "enum" && col.EnumOptions != null)
            {
                _filterContextOptions[col.Key] = col.EnumOptions.Select(e => new ExcelFilterOption
                {
                    Value = e.Value,
                    Display = e.Display,
                    Count = 0
                }).ToList();
            }
        }

        // 补充布尔列筛选选项（值固定 True/False）
        foreach (var col in _allColumns)
        {
            if (col.FilterType == "boolean" && !_filterContextOptions.ContainsKey(col.Key))
                _filterContextOptions[col.Key] = DisplayHelper.GetBoolFilterOptions(col);
        }
    }

    /// <summary>文本列的下拉选项由当前页数据构建（后端未提供 filter-contexts 端点）</summary>
    private void BuildTextFilterOptionsFromPage()
    {
        foreach (var col in _allColumns.Where(c => c.FilterType == "string"))
        {
            var existing = _filterContextOptions.TryGetValue(col.Key, out var opts) ? opts : new List<ExcelFilterOption>();
            var values = _pageItems
                .Select(i => GetCellDisplayText(i, col.Key))
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Distinct()
                .OrderBy(v => v)
                .ToList();

            var merged = values.Select(v => new ExcelFilterOption { Value = v!, Display = v!, Count = 0 }).ToList();
            // 保留用户已选但当前页未出现的值，避免筛选选项丢失导致无法取消
            if (_columnFilters.TryGetValue(col.Key, out var selected))
            {
                foreach (var s in selected)
                {
                    if (!merged.Any(m => m.Value == s))
                        merged.Add(new ExcelFilterOption { Value = s, Display = s, Count = 0 });
                }
            }
            _ = existing;
            _filterContextOptions[col.Key] = merged;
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
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnDateToChanged(string value)
    {
        _dateTo = value ?? string.Empty;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 数值列居中 ==========
    private static readonly HashSet<string> _centerColumnKeys = new(StringComparer.Ordinal)
    {
        "OutQuantity", "OutWeight", "UnitPrice", "TotalAmount", "ActualOut", "RequiredRecoveryRate", "TargetRecovered", "NonTargetRecovered",
        "TargetQuantity", "TargetWeight",
    };
    private static bool IsNumericColumn(ColumnDef col) => _centerColumnKeys.Contains(col.Key);

    // ========== 单元格渲染 ==========

    private RenderFragment RenderCell(SubcontractFinishedOrderDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "OrderNo":
                builder.OpenComponent<MudLink>(0);
                builder.AddAttribute(1, "Typo", Typo.body2);
                builder.AddAttribute(2, "OnClick", EventCallback.Factory.Create<Microsoft.AspNetCore.Components.Web.MouseEventArgs?>(this, () => NavigateToEdit(item.Id)));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 =>
                {
                    b2.OpenElement(4, "strong");
                    b2.AddContent(5, item.OrderNo);
                    b2.CloseElement();
                }));
                builder.CloseComponent();
                break;
            case "OrderDate":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", Color.Info);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.OrderDate.ToString("yyyy-MM-dd"))));
                builder.CloseComponent();
                break;
            case "WorkOrderNo":
                // 工单号 → 就地弹「工单进度树」（只出该工单二级卡；缺订单号/非工单则退化为纯文本）
                if (!string.IsNullOrWhiteSpace(item.WorkOrderNo) && !string.IsNullOrWhiteSpace(item.SalesOrderNo))
                {
                    builder.OpenElement(0, "a");
                    builder.AddAttribute(1, "class", "cell-link");
                    builder.AddAttribute(2, "style", "cursor:pointer;color:var(--mud-palette-primary);text-decoration:underline");
                    builder.AddAttribute(3, "onclick",
                        EventCallback.Factory.Create<Microsoft.AspNetCore.Components.Web.MouseEventArgs?>(this, () => OrderProgressDialogHelper.ShowAsync(DialogService, OrderProgressService, Snackbar, item.SalesOrderNo, item.WorkOrderNo)));
                    builder.AddContent(4, item.WorkOrderNo);
                    builder.CloseElement();
                }
                else
                {
                    builder.AddContent(0, string.IsNullOrWhiteSpace(item.WorkOrderNo) ? "-" : item.WorkOrderNo);
                }
                break;
            case "UrgencyLevel":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.UrgencyLevel)
                    ? "-"
                    : (DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, item.UrgencyLevel)
                       ?? UrgencyLevelKeys.ToChinese(item.UrgencyLevel) ?? "-"));
                break;
            case "SupplierName":
                builder.AddContent(0, item.SupplierName);
                break;
            case "OutMaterialForm":
                builder.AddContent(0, DisplayHelper.GetMaterialFormText(item.OutMaterialForm));
                break;
            case "OutPlantGrade":
                builder.AddContent(0, item.OutPlantGrade);
                break;
            case "OutSpecification":
                builder.AddContent(0, item.OutSpecification);
                break;
            case "OutManufacturingStatus":
                builder.AddContent(0, DisplayHelper.GetDeliveryStateText(item.OutManufacturingStatus));
                break;
            case "OutManufacturingStatusAppendix":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.OutManufacturingStatusAppendix) ? "-" : item.OutManufacturingStatusAppendix);
                break;
            case "OutQuantity":
                builder.AddContent(0, item.OutQuantity.ToString());
                break;
            case "OutWeight":
                builder.AddContent(0, ((int)item.OutWeight).ToString());
                break;
            case "PricingUnit":
                builder.AddContent(0, DisplayHelper.GetPriceUnitText(item.PricingUnit));
                break;
            case "UnitPrice":
                builder.AddContent(0, item.UnitPrice.HasValue ? item.UnitPrice.Value.ToString("G29") : "-");
                break;
            case "TotalAmount":
                builder.AddContent(0, item.TotalAmount.HasValue ? item.TotalAmount.Value.ToString("G29") : "-");
                break;
            case "ActualOut":
                builder.AddContent(0, item.ActualOutQuantity.HasValue
                    ? $"{item.ActualOutQuantity.Value}支/{((int)(item.ActualOutWeight ?? 0m)).ToString()}kg"
                    : "-");
                break;
            case "ProcessContent":
                builder.AddContent(0, item.ProcessContent);
                break;
            case "TargetSpecification":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.TargetSpecification) ? "-" : item.TargetSpecification);
                break;
            case "TargetManufacturingStatus":
                builder.AddContent(0, DisplayHelper.GetDeliveryStateText(item.TargetManufacturingStatus));
                break;
            case "TargetManufacturingStatusAppendix":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.TargetManufacturingStatusAppendix) ? "-" : item.TargetManufacturingStatusAppendix);
                break;
            case "TargetQuantity":
                builder.AddContent(0, item.TargetQuantity.ToString());
                break;
            case "TargetWeight":
                builder.AddContent(0, ((int)item.TargetWeight).ToString());
                break;
            case "RequiredRecoveryRate":
                builder.AddContent(0, item.RequiredRecoveryRate.ToString("0.0") + "%");
                break;
            case "RequireRecoveryDate":
                builder.AddContent(0, item.RequireRecoveryDate?.ToString("yyyy-MM-dd"));
                break;
            case "TargetRecovered":
                builder.AddContent(0, $"{item.TargetInQuantity ?? 0}支/{((int)(item.TargetInWeight ?? 0m))}kg");
                break;
            case "NonTargetRecovered":
                builder.AddContent(0, $"{item.NonTargetInQuantity ?? 0}支/{((int)(item.NonTargetInWeight ?? 0m))}kg");
                break;
            case "Status":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetSubcontractOrderStatusColor(item.Status));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetSubcontractOrderStatusText(item.Status))));
                builder.CloseComponent();
                break;
            case "IsForceCompleted":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", item.IsForceCompleted ? Color.Success : Color.Default);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.IsForceCompleted ? "是" : "否")));
                builder.CloseComponent();
                break;
            case "Remark":
                builder.AddContent(0, item.Remark);
                break;
            case "TargetForm":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.TargetForm) ? "-" : item.TargetForm);
                break;
            case "MadeCategory":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.MadeCategory) ? "-" : item.MadeCategory);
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

    /// <summary>按列取表格显示文本（供筛选选项构建）</summary>
    private string? GetCellDisplayText(SubcontractFinishedOrderDto item, string key) => key switch
    {
        "OrderNo" => item.OrderNo,
        "OrderDate" => item.OrderDate.ToString("yyyy-MM-dd"),
        "WorkOrderNo" => string.IsNullOrWhiteSpace(item.WorkOrderNo) ? "-" : item.WorkOrderNo,
        "SupplierName" => item.SupplierName,
        "OutMaterialForm" => DisplayHelper.GetMaterialFormText(item.OutMaterialForm),
        "OutPlantGrade" => item.OutPlantGrade,
        "OutSpecification" => item.OutSpecification,
        "OutManufacturingStatusAppendix" => item.OutManufacturingStatusAppendix,
        "ProcessContent" => item.ProcessContent,
        "TargetSpecification" => item.TargetSpecification,
        "TargetManufacturingStatusAppendix" => item.TargetManufacturingStatusAppendix,
        "Remark" => item.Remark,
        "TargetForm" => item.TargetForm,
        "MadeCategory" => item.MadeCategory,
        "CreatedBy" => string.IsNullOrEmpty(item.CreatedBy) ? "-" : item.CreatedBy,
        "CreatedTime" => item.CreatedTime == default ? "-" : item.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
        "UpdatedBy" => string.IsNullOrEmpty(item.UpdatedBy) ? "-" : item.UpdatedBy,
        "UpdatedTime" => item.UpdatedTime == default ? "-" : item.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
        _ => null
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

    /// <summary>分组标题栏：按可见列的 GroupKey 连续段归组（首尾按列宽求和）</summary>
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
        var totalWidth = 0;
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

        // 「操作」列占位（表格最末，90px）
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
            1 => "col-g3",
            2 => "col-g4",
            3 => "col-g5",
            4 => "col-g6",
            5 => "col-g7",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start";
        return cls;
    }

    private static string GetCellGroupCss(int? groupKey, bool isGroupStart)
    {
        var cls = groupKey switch
        {
            1 => "col-g3-cell",
            2 => "col-g4-cell",
            3 => "col-g5-cell",
            4 => "col-g6-cell",
            5 => "col-g7-cell",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    private int TotalTableWidth => _visibleColumns.Sum(c => int.TryParse(c.Width, out var w) ? w : 100) + 40 + 90;

    // ========== 打印 ==========

    private async Task PrintSelected()
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的委外制成品单", Severity.Warning);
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
            var apiUrl = $"{Navigation.BaseUri}{ApiEndpoints.SubcontractFinished}/print-batch-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex) { Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // 分组标题栏宽度与横向滚动同步（内部防重复注册监听）
        try { await JS.InvokeVoidAsync("initGroupHeaders", "#subcontract-finished-orders-list-table"); } catch { }
    }

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("subcontract_finished_orders_v4", null);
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

        BuildFilterContextOptions();

        var savedState = await PageState.LoadAsync("subcontractfinishedorders");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "OrderDate";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
            _restoredPageIndex = Math.Max(0, savedState.PageIndex - 1);
            if (savedState.Extras?.ContainsKey("dateFrom") == true)
                _dateFrom = savedState.Extras["dateFrom"];
            if (savedState.Extras?.ContainsKey("dateTo") == true)
                _dateTo = savedState.Extras["dateTo"];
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
            if (savedState.Extras?.TryGetValue("finishedLinkFilter", out var lf) == true && !string.IsNullOrEmpty(lf))
            {
                try { _finishedLinkFilter = JsonSerializer.Deserialize<SubcontractFinishedLinkFilterDto>(lf); }
                catch { _finishedLinkFilter = null; }
            }
            if (savedState.Extras?.TryGetValue("finishedLinkLabel", out var llb) == true)
                _finishedLinkLabel = llb;
        }

        if (savedState != null && table != null)
            await table.ReloadServerData();
    }

    // ========== 操作 ==========

    private async Task DeleteOrder(SubcontractFinishedOrderDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认",
            new DialogParameters
            {
                ["ContentText"] = $"确定要删除委外制成品单 \"{item.OrderNo}\" 吗？",
                ["ConfirmText"] = "确认删除",
                ["Color"] = Color.Error
            });
        var dialogResult = await dialog.Result;
        if (!dialogResult.Canceled)
        {
            try
            {
                var result = await FinishedService.DeleteAsync(item.Id);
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
            catch (Exception ex) { Snackbar.Add($"删除失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
        }
    }

    private void NavigateToCreate() => Navigation.NavigateTo("/materials/finished-orders/create");
    private void NavigateToEdit(int id) => Navigation.NavigateTo($"/materials/finished-orders/{id}");

    // ========== 持久化 ==========

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        if (!string.IsNullOrEmpty(_dateFrom)) extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrEmpty(_dateTo)) extras["dateTo"] = _dateTo;
        if (_finishedLinkFilter != null)
        {
            extras["finishedLinkFilter"] = JsonSerializer.Serialize(_finishedLinkFilter);
            if (!string.IsNullOrEmpty(_finishedLinkLabel)) extras["finishedLinkLabel"] = _finishedLinkLabel!;
        }
        var state = new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPage,
            Extras = extras
        };
        await PageState.SaveAsync("subcontractfinishedorders", state);
    }

    // ========== 委外制成品汇总折叠卡片（懒加载） ==========

    private async Task ToggleInProgress()
    {
        _showInProgress = !_showInProgress;
        if (_showInProgress && _inProgressData == null) await LoadInProgressAsync();
    }

    private async Task ToggleMonthly()
    {
        _showMonthly = !_showMonthly;
        if (_showMonthly && _monthlyData == null) await LoadMonthlyAsync();
    }

    private async Task LoadInProgressAsync()
    {
        _isLoadingInProgress = true;
        StateHasChanged();
        try
        {
            var result = await FinishedService.GetInProgressAsync();
            _inProgressData = result.Success && result.Data != null ? result.Data : null;
        }
        catch (Exception ex) { Snackbar.Add($"委外制成品未完成数据加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
        finally { _isLoadingInProgress = false; StateHasChanged(); }
    }

    private async Task LoadMonthlyAsync()
    {
        _isLoadingMonthly = true;
        StateHasChanged();
        try
        {
            var result = await FinishedService.GetMonthlyAsync();
            _monthlyData = result.Success && result.Data != null ? result.Data : null;
        }
        catch (Exception ex) { Snackbar.Add($"月度委外制成品数据加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
        finally { _isLoadingMonthly = false; StateHasChanged(); }
    }

    // ========== 委外制成品汇总格式化 ==========

    /// <summary>吨(t) 格式化：kg/1000 保留 1 位，0 值留空</summary>
    private static string FormatTon(decimal kg) => kg > 0 ? (kg / 1000m).ToString("F1") : string.Empty;

    /// <summary>月度单元格格式化：「发X/回Y」（t），0 值留空</summary>
    private static string FormatSendRecoverText(decimal send, decimal rec)
    {
        if (send <= 0 && rec <= 0) return string.Empty;
        var parts = new List<string>();
        if (send > 0) parts.Add("发" + (send / 1000m).ToString("F1"));
        if (rec > 0) parts.Add("回" + (rec / 1000m).ToString("F1"));
        return string.Join("/", parts);
    }

    /// <summary>紧急性列标题：空键 = 未分级，其余走字典中文（缺省回落固定映射）</summary>
    private static string GetFinishedUrgencyLabel(string key)
    {
        if (string.IsNullOrEmpty(key)) return "未分级";
        return DictValueDisplayHelper.GetText(DictValueDefaults.UrgencyLevelKey, key)
               ?? (UrgencyLevelKeys.KeyToChinese.TryGetValue(key, out var cn) ? cn : key);
    }

    /// <summary>可点击（未完成量&gt;0）单元格的指针/配色提示；0 值留空不可点。</summary>
    private static string InProgressClickStyle(decimal value)
        => value > 0 ? "cursor:pointer; color:#1565c0;" : "";

    // ========== 「委外制成品未完成」卡片点击联动筛选（2026-12-09，仿圆钢在穿孔） ==========

    /// <summary>点击未完成数据格（委外单位×紧急性）：0 值不响应；合计行按「不限单位」、否则按单位+紧急性联动。</summary>
    private async Task OnFinishedCellClick(string supplier, string urgencyKey, decimal value)
    {
        if (value <= 0) return;
        var supplierFilter = supplier == "合计" ? null : supplier;
        await ApplyFinishedLinkAsync(supplierFilter, urgencyKey);
    }

    /// <summary>点击未完成「合计」列数据格（单位合计/全部合计）：0 值不响应；只按单位联动（合计行=全部未完成）。</summary>
    private async Task OnFinishedTotalCellClick(string supplier, decimal value)
    {
        if (value <= 0) return;
        var supplierFilter = supplier == "合计" ? null : supplier;
        await ApplyFinishedLinkAsync(supplierFilter, null);
    }

    /// <summary>核心：设置未完成联动条件、覆盖现有搜索/列筛选、重载主表。</summary>
    private async Task ApplyFinishedLinkAsync(string? supplierName, string? urgencyKey)
    {
        var parts = new List<string> { "委外制成品未完成" };
        if (!string.IsNullOrEmpty(supplierName)) parts.Add(supplierName!);
        if (urgencyKey != null)
            parts.Add(string.IsNullOrEmpty(urgencyKey)
                ? "未分级"
                : (UrgencyLevelKeys.ToChinese(urgencyKey) ?? urgencyKey));

        _finishedLinkFilter = new SubcontractFinishedLinkFilterDto
        {
            SupplierName = string.IsNullOrEmpty(supplierName) ? null : supplierName,
            UrgencyKey = urgencyKey,
        };
        _finishedLinkLabel = string.Join(" · ", parts);

        // 覆盖现有搜索/列筛选，重置到第一页
        _searchKeyword = string.Empty;
        _columnFilters.Clear();
        _resetToFirstPage = true;

        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
        StateHasChanged();
        Snackbar.Add($"已按「{_finishedLinkLabel}」联动筛选委外制成品", Severity.Info);
    }

    /// <summary>清除未完成联动筛选，恢复全量列表。</summary>
    private async Task ClearFinishedLinkAsync()
    {
        _finishedLinkFilter = null;
        _finishedLinkLabel = null;
        _resetToFirstPage = true;
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
        StateHasChanged();
    }

    // ========== 委外制成品汇总打印（前端 printRawHtml 直接打印 DOM 表格） ==========

    private async Task PrintTableAsync(string tableId, string title)
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getTableHtml", tableId);
            if (!string.IsNullOrEmpty(html))
                await JS.InvokeVoidAsync("printRawHtml", html, title);
            else
                Snackbar.Add("未找到可打印的汇总表格", Severity.Warning);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private Task PrintInProgressTable() => PrintTableAsync("#sc-finished-in-progress-table", "委外制成品未完成");
    private Task PrintMonthlyTable() => PrintTableAsync("#sc-finished-monthly-table", "月度委外制成品");
}
