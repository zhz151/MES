using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Shared.Constants;
using MES.Core.Enums;
using MES.Core.Models;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using System.Text.Json;

namespace MES.Blazor.Pages.Orders;

public partial class EntrustedProcessings
{
    private MudTable<EntrustedProcessingDto>? table;
    private List<EntrustedProcessingDto> _pageItems = new();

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
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _currentPage = 1;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;

    private string sortColumn = "RegisterDate";
    private bool sortDescending = true;

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // ========== 分页汇总 ==========
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "IncomingQuantity", "IncomingWeight", "UnitPrice", "TotalAmount",
        "ReceivedIncomingSummary", "TargetFinishedSummary", "NonTargetFinishedSummary",
        "PendingReturnSummary", "DeliveredFinishedSummary", "RemainderOutboundSummary", "UnprocessedReturnSummary",
    };

    // ========== 列定义 ==========

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    // 分组键：1 基本信息 / 2 来料 / 3 交付要求 / 4 实物入出库 / 5 计价 / 6 其他
    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        // ===== ① 基本信息 =====
        new() { Key = "FullOrderNo",          Label = "加工单号",       SortKey = "OrderNo",              Width = "140", GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "CustomerName",         Label = "委托客户",       SortKey = "CustomerName",         FilterType = "string", Width = "150", GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "RegisterDate",         Label = "登记日期",       SortKey = "RegisterDate",         Width = "110", GroupKey = 1, GroupName = "① 基本信息" },
        new() { Key = "Status",               Label = "状态",                                             FilterType = "enum",   Width = "100", GroupKey = 1, GroupName = "① 基本信息",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<EntrustedProcessingStatus>() },

        // ===== ② 来料 =====
        new() { Key = "IncomingMaterialForm", Label = "物料形态",       SortKey = "IncomingMaterialForm", FilterType = "enum",   Width = "100", GroupKey = 2, GroupName = "② 来料",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<MaterialForm>() },
        new() { Key = "IncomingStandardGrade", Label = "标准牌号",      SortKey = "IncomingStandardGrade", FilterType = "string", Width = "110", GroupKey = 2, GroupName = "② 来料" },
        new() { Key = "IncomingPlantGrade",   Label = "工厂牌号",       SortKey = "IncomingPlantGrade",   FilterType = "string", Width = "100", GroupKey = 2, GroupName = "② 来料" },
        new() { Key = "IncomingSpecification", Label = "规格",          SortKey = "IncomingSpecification", FilterType = "string", Width = "120", GroupKey = 2, GroupName = "② 来料" },
        new() { Key = "IncomingManufacturingStatus", Label = "制造状态", SortKey = "IncomingManufacturingStatus", FilterType = "enum", Width = "110", GroupKey = 2, GroupName = "② 来料",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>() },
        new() { Key = "IncomingManufacturingStatusAppendix", Label = "制态附录", SortKey = "IncomingManufacturingStatusAppendix", FilterType = "string", Width = "120", GroupKey = 2, GroupName = "② 来料" },
        new() { Key = "IncomingQuantity",     Label = "单据来料支数",   SortKey = "IncomingQuantity",                            Width = "110", GroupKey = 2, GroupName = "② 来料",
            HeaderLines = new[] { "单据来料", "支数" } },
        new() { Key = "IncomingWeight",       Label = "单据来料重量(kg)", SortKey = "IncomingWeight",                            Width = "120", GroupKey = 2, GroupName = "② 来料",
            HeaderLines = new[] { "单据来料", "重量(kg)" } },
        new() { Key = "ProcessContent",       Label = "加工内容",       SortKey = "ProcessContent",       FilterType = "string", Width = "140", GroupKey = 2, GroupName = "② 来料" },
        new() { Key = "Remark",               Label = "备注",           SortKey = "Remark",               FilterType = "string", Width = "140", GroupKey = 2, GroupName = "② 来料" },

        // ===== ③ 交付要求 =====
        new() { Key = "DeliveryMaterialForm", Label = "物料形态",       SortKey = "DeliveryMaterialForm", FilterType = "enum",   Width = "100", GroupKey = 3, GroupName = "③ 交付要求",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<MaterialForm>() },
        new() { Key = "DeliverySpecification", Label = "交付规格",      SortKey = "DeliverySpecification", FilterType = "string", Width = "120", GroupKey = 3, GroupName = "③ 交付要求" },
        new() { Key = "DeliveryManufacturingStatus", Label = "制造状态", SortKey = "DeliveryManufacturingStatus", FilterType = "enum", Width = "110", GroupKey = 3, GroupName = "③ 交付要求",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>() },
        new() { Key = "DeliveryManufacturingStatusAppendix", Label = "制态附录", SortKey = "DeliveryManufacturingStatusAppendix", FilterType = "string", Width = "120", GroupKey = 3, GroupName = "③ 交付要求" },
        new() { Key = "RequiredDeliveryRate", Label = "要求交付率(%)",  SortKey = "RequiredDeliveryRate",                        Width = "120", GroupKey = 3, GroupName = "③ 交付要求" },
        new() { Key = "RequireDeliveryDate",  Label = "要求交付日期",   SortKey = "RequireDeliveryDate",  Width = "120", GroupKey = 3, GroupName = "③ 交付要求" },

        // ===== ④ 实物入出库（纯计算，仅展示不排序） =====
        new() { Key = "LastRawInboundDate",        Label = "入原料库截止日",                                  Width = "120", GroupKey = 4, GroupName = "④ 实物入出库" },
        new() { Key = "ReceivedIncomingSummary",   Label = "实收来料(支/重量kg)",                             Width = "150", GroupKey = 4, GroupName = "④ 实物入出库",
            HeaderLines = new[] { "实收来料", "支数/重量(kg)" } },
        new() { Key = "LastFinishedInboundDate",   Label = "入成库截止日",                                    Width = "120", GroupKey = 4, GroupName = "④ 实物入出库" },
        new() { Key = "TargetFinishedSummary",     Label = "加工品(支/重量kg)",                               Width = "140", GroupKey = 4, GroupName = "④ 实物入出库",
            HeaderLines = new[] { "加工品", "支数/重量(kg)" } },
        new() { Key = "NonTargetFinishedSummary",  Label = "余次料(支/重量kg)",                               Width = "140", GroupKey = 4, GroupName = "④ 实物入出库",
            HeaderLines = new[] { "余次料", "支数/重量(kg)" } },
        new() { Key = "PendingReturnSummary",      Label = "待退货料(支/重量kg)",                             Width = "150", GroupKey = 4, GroupName = "④ 实物入出库",
            HeaderLines = new[] { "待退货料", "支数/重量(kg)" } },
        new() { Key = "RealtimeInboundRate",       Label = "实时入库率(%)",                                   Width = "110", GroupKey = 4, GroupName = "④ 实物入出库",
            HeaderLines = new[] { "实时入库率", "(%)" } },
        new() { Key = "LastFinishedOutboundDate",  Label = "出成库截止日",                                    Width = "120", GroupKey = 4, GroupName = "④ 实物入出库" },
        new() { Key = "DeliveredFinishedSummary",  Label = "交付加工品(支/重量kg)",                           Width = "150", GroupKey = 4, GroupName = "④ 实物入出库",
            HeaderLines = new[] { "交付加工品", "支数/重量(kg)" } },
        new() { Key = "RemainderOutboundSummary",  Label = "余次料出库(支/重量kg)",                           Width = "150", GroupKey = 4, GroupName = "④ 实物入出库",
            HeaderLines = new[] { "余次料出库", "支数/重量(kg)" } },
        new() { Key = "UnprocessedReturnSummary",  Label = "未加工退货(支/重量kg)",                           Width = "150", GroupKey = 4, GroupName = "④ 实物入出库",
            HeaderLines = new[] { "未加工退货", "支数/重量(kg)" } },

        // ===== ⑤ 计价 =====
        new() { Key = "PricingUnit",          Label = "计价单位",       SortKey = "PricingUnit",          FilterType = "enum",   Width = "100", GroupKey = 5, GroupName = "⑤ 计价",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<PricingUnit>() },
        new() { Key = "UnitPrice",            Label = "单价",           SortKey = "UnitPrice",                                  Width = "100", GroupKey = 5, GroupName = "⑤ 计价" },
        new() { Key = "TotalAmount",          Label = "估算总价",                                                              Width = "110", GroupKey = 5, GroupName = "⑤ 计价",
            HeaderLines = new[] { "估算", "总价" } },

        // ===== 其他（默认隐藏） =====
        new() { Key = "CreatedBy",            Label = "创建人",         SortKey = "createdby",            FilterType = "string", Width = "100", Visible = false, GroupKey = 6, GroupName = "其他" },
        new() { Key = "CreatedTime",          Label = "创建时间",       SortKey = "createdtime",          FilterType = "date",   Width = "130", Visible = false, GroupKey = 6, GroupName = "其他" },
        new() { Key = "UpdatedBy",            Label = "更新人",         SortKey = "updatedby",            FilterType = "string", Width = "100", Visible = false, GroupKey = 6, GroupName = "其他" },
        new() { Key = "UpdatedTime",          Label = "更新时间",       SortKey = "updatedtime",          FilterType = "date",   Width = "130", Visible = false, GroupKey = 6, GroupName = "其他" },
    };

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();

    private async Task SaveColumnPrefs() => await ColumnPrefs.SaveAsync("entrusted_processing_v7", null, _allColumns);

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
                case "IncomingQuantity":
                    _pageSums[col.Key] = _pageItems.Sum(i => i.IncomingQuantity).ToString();
                    break;
                case "IncomingWeight":
                    _pageSums[col.Key] = DisplayHelper.FormatWeight1(_pageItems.Sum(i => i.IncomingWeight));
                    break;
                case "ReceivedIncomingSummary":
                    _pageSums[col.Key] = $"{_pageItems.Sum(i => i.ReceivedIncomingQuantity)}支 / {DisplayHelper.FormatWeight1(_pageItems.Sum(i => i.ReceivedIncomingWeight))}kg";
                    break;
                case "TargetFinishedSummary":
                    _pageSums[col.Key] = $"{_pageItems.Sum(i => i.TargetFinishedQuantity)}支 / {DisplayHelper.FormatWeight1(_pageItems.Sum(i => i.TargetFinishedWeight))}kg";
                    break;
                case "NonTargetFinishedSummary":
                    _pageSums[col.Key] = $"{_pageItems.Sum(i => i.NonTargetFinishedQuantity)}支 / {DisplayHelper.FormatWeight1(_pageItems.Sum(i => i.NonTargetFinishedWeight))}kg";
                    break;
                case "PendingReturnSummary":
                    _pageSums[col.Key] = $"{_pageItems.Sum(i => i.PendingReturnQuantity)}支 / {DisplayHelper.FormatWeight1(_pageItems.Sum(i => i.PendingReturnWeight))}kg";
                    break;
                case "DeliveredFinishedSummary":
                    _pageSums[col.Key] = $"{_pageItems.Sum(i => i.DeliveredFinishedQuantity)}支 / {DisplayHelper.FormatWeight1(_pageItems.Sum(i => i.DeliveredFinishedWeight))}kg";
                    break;
                case "RemainderOutboundSummary":
                    _pageSums[col.Key] = $"{_pageItems.Sum(i => i.RemainderOutboundQuantity)}支 / {DisplayHelper.FormatWeight1(_pageItems.Sum(i => i.RemainderOutboundWeight))}kg";
                    break;
                case "UnprocessedReturnSummary":
                    _pageSums[col.Key] = $"{_pageItems.Sum(i => i.UnprocessedReturnQuantity)}支 / {DisplayHelper.FormatWeight1(_pageItems.Sum(i => i.UnprocessedReturnWeight))}kg";
                    break;
                case "UnitPrice":
                    _pageSums[col.Key] = decimal.Round(_pageItems.Sum(i => i.UnitPrice ?? 0m), 4, MidpointRounding.AwayFromZero).ToString("G29");
                    break;
                case "TotalAmount":
                    _pageSums[col.Key] = decimal.Round(_pageItems.Sum(i => i.TotalAmount ?? 0m), 2, MidpointRounding.AwayFromZero).ToString("G29");
                    break;
            }
        }
    }

    private string RenderFooterCell(ColumnDef col)
        => _pageSums.TryGetValue(col.Key, out var sum) ? sum : "-";

    // ========== 服务端数据加载 ==========

    private async Task<TableData<EntrustedProcessingDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "RegisterDate";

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

            var result = await EntrustedService.GetPagedAsync(query, status: null, dateFrom: dateFrom, dateTo: dateTo);

            // 竞态保护：丢弃过期请求结果
            if (version != _loadVersion)
                return new TableData<EntrustedProcessingDto> { Items = _pageItems, TotalItems = _totalCount };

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

        return new TableData<EntrustedProcessingDto> { Items = _pageItems, TotalItems = _totalCount };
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
        // 派生列（无 SortKey）仅展示，不参与排序
        var col = _allColumns.FirstOrDefault(c => c.Key == sortKey);
        if (col == null || string.IsNullOrWhiteSpace(col.SortKey)) return;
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
        "IncomingQuantity", "IncomingWeight", "RequiredDeliveryRate", "UnitPrice", "TotalAmount",
        "ReceivedIncomingSummary", "TargetFinishedSummary", "NonTargetFinishedSummary",
        "PendingReturnSummary", "DeliveredFinishedSummary", "RemainderOutboundSummary", "UnprocessedReturnSummary",
        "RealtimeInboundRate",
        "LastRawInboundDate", "LastFinishedInboundDate", "LastFinishedOutboundDate",
    };
    private static bool IsNumericColumn(ColumnDef col) => _centerColumnKeys.Contains(col.Key);

    // ========== 单元格渲染 ==========

    private RenderFragment RenderCell(EntrustedProcessingDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "FullOrderNo":
                builder.OpenElement(0, "strong");
                builder.AddContent(1, item.FullOrderNo);
                builder.CloseElement();
                break;
            case "CustomerName":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.CustomerName) ? "-" : item.CustomerName);
                break;
            case "RegisterDate":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", Color.Info);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.RegisterDate.ToString("yyyy-MM-dd"))));
                builder.CloseComponent();
                break;
            case "RequireDeliveryDate":
                builder.AddContent(0, item.RequireDeliveryDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "Status":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", DisplayHelper.GetEntrustedProcessingStatusColor(item.Status));
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetEntrustedProcessingStatusText(item.Status))));
                builder.CloseComponent();
                break;
            case "IncomingMaterialForm":
                builder.AddContent(0, DisplayHelper.GetMaterialFormText(item.IncomingMaterialForm));
                break;
            case "IncomingStandardGrade":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.IncomingStandardGrade) ? "-" : item.IncomingStandardGrade);
                break;
            case "IncomingPlantGrade":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.IncomingPlantGrade) ? "-" : item.IncomingPlantGrade);
                break;
            case "IncomingSpecification":
                builder.AddContent(0, item.IncomingSpecification);
                break;
            case "IncomingQuantity":
                builder.AddContent(0, item.IncomingQuantity.ToString());
                break;
            case "IncomingWeight":
                builder.AddContent(0, DisplayHelper.FormatWeight1(item.IncomingWeight));
                break;
            case "IncomingManufacturingStatus":
                builder.AddContent(0, DisplayHelper.GetDeliveryStateText(item.IncomingManufacturingStatus));
                break;
            case "IncomingManufacturingStatusAppendix":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.IncomingManufacturingStatusAppendix) ? "-" : item.IncomingManufacturingStatusAppendix);
                break;
            case "ProcessContent":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.ProcessContent) ? "-" : item.ProcessContent);
                break;
            case "DeliveryMaterialForm":
                builder.AddContent(0, DisplayHelper.GetMaterialFormText(item.DeliveryMaterialForm));
                break;
            case "DeliverySpecification":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.DeliverySpecification) ? "-" : item.DeliverySpecification);
                break;
            case "DeliveryManufacturingStatus":
                builder.AddContent(0, DisplayHelper.GetDeliveryStateText(item.DeliveryManufacturingStatus));
                break;
            case "DeliveryManufacturingStatusAppendix":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.DeliveryManufacturingStatusAppendix) ? "-" : item.DeliveryManufacturingStatusAppendix);
                break;
            case "RequiredDeliveryRate":
                builder.AddContent(0, item.RequiredDeliveryRate.ToString("0.0") + "%");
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
            case "Remark":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.Remark) ? "-" : item.Remark);
                break;
            case "ReceivedIncomingSummary":
                builder.AddContent(0, $"{item.ReceivedIncomingQuantity}支 / {DisplayHelper.FormatWeight1(item.ReceivedIncomingWeight)}kg");
                break;
            case "TargetFinishedSummary":
                builder.AddContent(0, $"{item.TargetFinishedQuantity}支 / {DisplayHelper.FormatWeight1(item.TargetFinishedWeight)}kg");
                break;
            case "NonTargetFinishedSummary":
                builder.AddContent(0, $"{item.NonTargetFinishedQuantity}支 / {DisplayHelper.FormatWeight1(item.NonTargetFinishedWeight)}kg");
                break;
            case "PendingReturnSummary":
                builder.AddContent(0, $"{item.PendingReturnQuantity}支 / {DisplayHelper.FormatWeight1(item.PendingReturnWeight)}kg");
                break;
            case "DeliveredFinishedSummary":
                builder.AddContent(0, $"{item.DeliveredFinishedQuantity}支 / {DisplayHelper.FormatWeight1(item.DeliveredFinishedWeight)}kg");
                break;
            case "RemainderOutboundSummary":
                builder.AddContent(0, $"{item.RemainderOutboundQuantity}支 / {DisplayHelper.FormatWeight1(item.RemainderOutboundWeight)}kg");
                break;
            case "UnprocessedReturnSummary":
                builder.AddContent(0, $"{item.UnprocessedReturnQuantity}支 / {DisplayHelper.FormatWeight1(item.UnprocessedReturnWeight)}kg");
                break;
            case "LastRawInboundDate":
                builder.AddContent(0, item.LastRawInboundDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "LastFinishedInboundDate":
                builder.AddContent(0, item.LastFinishedInboundDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "LastFinishedOutboundDate":
                builder.AddContent(0, item.LastFinishedOutboundDate?.ToString("yyyy-MM-dd") ?? "-");
                break;
            case "RealtimeInboundRate":
                builder.AddContent(0, item.RealtimeInboundRate.HasValue ? item.RealtimeInboundRate.Value.ToString("0.0") + "%" : "-");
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
    private string? GetCellDisplayText(EntrustedProcessingDto item, string key) => key switch
    {
        "CustomerName" => item.CustomerName,
        "IncomingStandardGrade" => item.IncomingStandardGrade,
        "IncomingPlantGrade" => item.IncomingPlantGrade,
        "IncomingSpecification" => item.IncomingSpecification,
        "IncomingManufacturingStatusAppendix" => item.IncomingManufacturingStatusAppendix,
        "ProcessContent" => item.ProcessContent,
        "DeliverySpecification" => item.DeliverySpecification,
        "DeliveryManufacturingStatusAppendix" => item.DeliveryManufacturingStatusAppendix,
        "Remark" => item.Remark,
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

        // 「操作」列占位（表格最末，100px）
        result.Add(new GroupHeaderInfo
        {
            GroupKey = 0,
            GroupName = "",
            TotalWidth = 100,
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
            6 => "col-g8",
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
            6 => "col-g8-cell",
            _ => ""
        };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    private int TotalTableWidth => _visibleColumns.Sum(c => int.TryParse(c.Width, out var w) ? w : 100) + 40 + 100;

    // ========== 打印 ==========

    private async Task PrintSelected()
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的受托加工项次", Severity.Warning);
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
            var apiUrl = $"{Navigation.BaseUri}{ApiEndpoints.EntrustedProcessing}/print-batch-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex) { Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // 分组标题栏宽度与横向滚动同步（内部防重复注册监听）
        try { await JS.InvokeVoidAsync("initGroupHeaders", "#entrusted-processing-list-table"); } catch { }
    }

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync("entrusted_processing_v7", null);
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

        var savedState = await PageState.LoadAsync("entrustedprocessing");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "RegisterDate";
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
        }

        if (savedState != null && table != null)
            await table.ReloadServerData();
    }

    // ========== 操作 ==========

    private async Task DeleteOrder(EntrustedProcessingDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认",
            new DialogParameters
            {
                ["ContentText"] = $"确定要删除受托加工单 \"{item.FullOrderNo}\" 吗？",
                ["ConfirmText"] = "确认删除",
                ["Color"] = Color.Error
            });
        var dialogResult = await dialog.Result;
        if (!dialogResult.Canceled)
        {
            try
            {
                var result = await EntrustedService.DeleteAsync(item.Id);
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

    private void NavigateToCreate() => Navigation.NavigateTo("/orders/entrusted-processing/create");

    private void NavigateToEdit(string orderNo) => Navigation.NavigateTo($"/orders/entrusted-processing/edit/{Uri.EscapeDataString(orderNo)}");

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
            PageIndex = _currentPage,
            Extras = extras
        };
        await PageState.SaveAsync("entrustedprocessing", state);
    }
}
