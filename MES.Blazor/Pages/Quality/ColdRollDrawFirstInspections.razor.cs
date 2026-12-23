using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.Quality;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Shared.Constants;
using System.Text.Json;

namespace MES.Blazor.Pages.Quality;

public partial class ColdRollDrawFirstInspections
{
    private MudTable<ColdRollDrawFirstInspectionDto>? table;
    private List<ColdRollDrawFirstInspectionDto> _pageItems = new();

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
    private int _currentPage = 1, _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _searchKeyword = string.Empty, _dateFrom = string.Empty, _dateTo = string.Empty;
    private string sortColumn = "inspectiontime";
    private bool sortDescending = true;

    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns => _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    /// <summary>数值列（首检支数、照片张数，数据格居中）</summary>
    private static readonly HashSet<string> _centerColumnKeys = new(StringComparer.Ordinal)
    { "InspectionQuantity", "AttachmentCount" };
    private static bool IsNumericColumn(ColumnDef col) => _centerColumnKeys.Contains(col.Key);

    private const string ColumnPrefsVersion = "v1";
    private const string PageKey = "quality_cold_roll_draw_first_inspection";

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        new() { Key = "InspectionTime",           Label = "首检时间",     SortKey = "inspectiontime", FilterType = "date", Width = "140" },
        new() { Key = "Operator",                 Label = "操作人",       SortKey = "operator", FilterType = "string", Width = "90" },
        new() { Key = "EquipmentNo",              Label = "设备号",       SortKey = "equipmentno", FilterType = "string", Width = "110" },
        new() { Key = "ProductionBatchNo",        Label = "生产批号",     SortKey = "productionbatchno", FilterType = "string", Width = "110" },
        new() { Key = "WorkOrderNo",              Label = "工单号",       SortKey = "workorderno", FilterType = "string", Width = "110" },
        new() { Key = "ProcessName",              Label = "生产模式",     SortKey = "processname", FilterType = "string", Width = "110" },
        new() { Key = "SectionName",              Label = "工段名称",     SortKey = "sectionname", FilterType = "string", Width = "90" },
        new() { Key = "PlantGrade",               Label = "工厂牌号",     SortKey = "plantgrade", FilterType = "string", Width = "110" },
        new() { Key = "ManufacturingSpec",        Label = "制造规格",     SortKey = "manufacturingspec", FilterType = "string", Width = "110" },
        new() { Key = "InspectionQuantity",       Label = "首检支数",     SortKey = "inspectionquantity", Width = "90" },
        new() { Key = "AppearanceResult",         Label = "检项-外表",    SortKey = "appearanceresult", FilterType = "enum",
                EnumOptions = DisplayHelper.GetEnumFilterOptions<FirstInspectionItemResult>(), Width = "100" },
        new() { Key = "InnerHoleResult",          Label = "检项-内孔",    SortKey = "innerholeresult", FilterType = "enum",
                EnumOptions = DisplayHelper.GetEnumFilterOptions<FirstInspectionItemResult>(), Width = "100" },
        new() { Key = "OuterDiameterRange",       Label = "检项-外径",    SortKey = "outerdiameterrange", FilterType = "string", Width = "120" },
        new() { Key = "WallThicknessRange",       Label = "检项-壁厚",    SortKey = "wallthicknessrange", FilterType = "string", Width = "120" },
        new() { Key = "LengthRange",              Label = "检项-长度",    SortKey = "lengthrange", FilterType = "string", Width = "120" },
        new() { Key = "AdditionalProblemDescription", Label = "附加问题描述", SortKey = "additionalproblemdescription", FilterType = "string", Width = "200" },
        new() { Key = "MeetsRequirement",         Label = "符合要求",     SortKey = "meetsrequirement", FilterType = "boolean", BoolTrueLabel = "是", BoolFalseLabel = "否", Width = "90" },
        new() { Key = "OnSiteAction",             Label = "现场处理",     SortKey = "onsiteaction", Width = "180" },
        new() { Key = "AttachmentCount",          Label = "照片",         SortKey = "attachmentcount", Width = "70" },
        new() { Key = "DataSource",               Label = "数据来源",     SortKey = "datasource", FilterType = "string", Width = "90", Visible = false },
        new() { Key = "UpdatedTime",              Label = "更新时间",     SortKey = "updatedtime", Width = "140", Visible = false },
    };

    private async Task<TableData<ColdRollDrawFirstInspectionDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            if (_isFirstLoad) { state.Page = _restoredPageIndex; _isFirstLoad = false; }
            if (_resetToFirstPage)
            {
                state.Page = 0;
                _resetToFirstPage = false;
            }
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "inspectiontime";
            DateTime? df = DateTime.TryParse(_dateFrom, out var d) ? d : null;
            DateTime? dt = DateTime.TryParse(_dateTo, out var dd) ? dd : null;
            var result = await FirstInspectionService.GetAllAsync(
                pageIndex: state.Page + 1, pageSize: state.PageSize,
                keyword: string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                sortBy: sortBy, isDescending: sortDescending,
                filters: SerializeFilters(),
                reportDateFrom: df, reportDateTo: dt);
            // 竞态保护：丢弃过期请求结果
            if (version != _loadVersion)
                return new TableData<ColdRollDrawFirstInspectionDto> { Items = _pageItems, TotalItems = _totalCount };
            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items; _totalCount = result.Data.TotalCount;
                _currentPage = state.Page + 1;
            }
            else { _pageItems = new(); _totalCount = 0; }
        }
        catch { _pageItems = new(); _totalCount = 0; }
        return new TableData<ColdRollDrawFirstInspectionDto> { Items = _pageItems, TotalItems = _totalCount };
    }

    private string? SerializeFilters()
    {
        if (_columnFilters.Count == 0) return null;
        var descriptors = _columnFilters.Where(kv => kv.Value.Count > 0)
            .Select(kv => new FilterDescriptor { Field = kv.Key, Operator = "in", Values = kv.Value.ToList() }).ToList();
        return descriptors.Count > 0 ? JsonSerializer.Serialize(descriptors) : null;
    }

    // ========== 打印 ==========

    private async Task PrintSelected()
    {
        if (!selectedIds.Any())
        {
            Snackbar.Add("请先选择要打印的轧拉首检记录", Severity.Warning);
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
            var apiUrl = $"{Navigation.BaseUri}{ApiEndpoints.ColdRollDrawFirstInspection}/print-batch-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex) { Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
    }

    private async Task LoadFilterContextsAsync()
    {
        try
        {
            var result = await FirstInspectionService.GetFilterContextsAsync();
            if (result.Success && result.Data != null)
            {
                _filterContextOptions.Clear();
                foreach (var kvp in result.Data)
                    _filterContextOptions[kvp.Key] = kvp.Value.Select(v => new ExcelFilterOption { Value = v, Display = DisplayFilterValue(kvp.Key, v), Count = 0 }).ToList();
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载筛选上下文失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Warning);
        }
    }

    /// <summary>筛选下拉显示值中文化（生产模式/工段/数据来源）</summary>
    private static string DisplayFilterValue(string fieldKey, string value) => fieldKey switch
    {
        "ProcessName" => ProcessDisplayHelper.GetProcessNameText(value),
        "SectionName" => SectionDisplayHelper.GetSectionNameText(value),
        "DataSource" => StringEnumDisplayHelper.GetDataSourceText(value),
        _ => value
    };

    private async Task OnColumnFilterChanged(string fieldKey, HashSet<string> selectedValues)
    {
        if (selectedValues.Count > 0) _columnFilters[fieldKey] = selectedValues;
        else _columnFilters.Remove(fieldKey);
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnSearchChanged(string value)
    { _searchKeyword = value ?? string.Empty; _resetToFirstPage = true; await SavePageStateAsync(); if (table != null) await table.ReloadServerData(); }

    private async Task OnDateFromChanged(string value)
    { _dateFrom = value ?? string.Empty; await SavePageStateAsync(); if (table != null) await table.ReloadServerData(); }

    private async Task OnDateToChanged(string value)
    { _dateTo = value ?? string.Empty; await SavePageStateAsync(); if (table != null) await table.ReloadServerData(); }

    private async Task ToggleSort(string sortKey)
    {
        if (sortColumn == sortKey) sortDescending = !sortDescending;
        else { sortColumn = sortKey; sortDescending = false; }
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();
    private async Task SaveColumnPrefs() => await ColumnPrefs.SaveAsync(PageKey, ColumnPrefsVersion, _allColumns);
    private async Task ResetColumnDisplay()
    { _allColumns = GetAllColumnDefs(); await SaveColumnPrefs(); }
    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

    protected override async Task OnInitializedAsync()
    {
        _allColumns = GetAllColumnDefs();
        var saved = await ColumnPrefs.LoadAsync(PageKey, ColumnPrefsVersion);
        if (saved.Count > 0)
        {
            foreach (var s in saved)
            { var m = _allColumns.FirstOrDefault(c => c.Key == s.Key); if (m != null) m.Visible = s.Visible; }
            var re = new List<ColumnDef>();
            foreach (var s in saved)
            { var m = _allColumns.FirstOrDefault(c => c.Key == s.Key); if (m != null && !re.Contains(m)) re.Add(m); }
            foreach (var c in _allColumns) { if (!re.Contains(c)) re.Add(c); }
            _allColumns = re;
        }
        var ss = await PageState.LoadAsync(PageKey);
        if (ss != null)
        {
            sortColumn = ss.SortBy ?? "inspectiontime"; sortDescending = ss.IsDescending;
            _searchKeyword = ss.Keyword ?? string.Empty; _restoredPageIndex = Math.Max(0, ss.PageIndex - 1);
            if (ss.Extras?.ContainsKey("dateFrom") == true) _dateFrom = ss.Extras["dateFrom"];
            if (ss.Extras?.ContainsKey("dateTo") == true) _dateTo = ss.Extras["dateTo"];
            if (ss.Extras?.ContainsKey("columnFilters") == true)
                try { _columnFilters = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(ss.Extras["columnFilters"])?.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value)) ?? new(); } catch { }
        }
        if (ss != null && table != null) await table.ReloadServerData();
        await LoadFilterContextsAsync();
    }

    // ========== 单元格渲染 ==========
    private RenderFragment RenderCell(ColdRollDrawFirstInspectionDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "InspectionTime": builder.AddContent(0, item.InspectionTime.ToString("yyyy-MM-dd HH:mm")); break;
            case "Operator": builder.AddContent(0, OperatorNameHelper.ToNamesOnly(item.Operator)); break;
            case "EquipmentNo": builder.AddContent(0, item.EquipmentNo ?? ""); break;
            // 生产批号 → 弹「批次执行进度」；工单号 → 弹「工单进度树」（数据缺失时自动降级为纯文本）
            case "ProductionBatchNo": ProgressLinkHelper.RenderBatch(builder, item.ProductionBatchId, item.ProductionBatchNo); break;
            case "WorkOrderNo": ProgressLinkHelper.RenderWorkOrder(builder, item.WorkOrderNo, item.SalesOrderNo); break;
            case "ProcessName": builder.AddContent(0, ProcessDisplayHelper.GetProcessNameText(item.ProcessName)); break;
            case "SectionName": builder.AddContent(0, SectionDisplayHelper.GetSectionNameText(item.SectionName ?? "")); break;
            case "PlantGrade": builder.AddContent(0, item.PlantGrade ?? ""); break;
            case "ManufacturingSpec": builder.AddContent(0, item.ManufacturingSpec ?? ""); break;
            case "InspectionQuantity": builder.AddContent(0, item.InspectionQuantity.ToString()); break;
            case "AppearanceResult":
                builder.AddContent(0, item.AppearanceResult.HasValue ? EnumHelper.GetDisplayName(item.AppearanceResult.Value) : "-");
                break;
            case "InnerHoleResult":
                builder.AddContent(0, item.InnerHoleResult.HasValue ? EnumHelper.GetDisplayName(item.InnerHoleResult.Value) : "-");
                break;
            case "OuterDiameterRange": builder.AddContent(0, item.OuterDiameterRange ?? ""); break;
            case "WallThicknessRange": builder.AddContent(0, item.WallThicknessRange ?? ""); break;
            case "LengthRange": builder.AddContent(0, item.LengthRange ?? ""); break;
            case "AdditionalProblemDescription": builder.AddContent(0, item.AdditionalProblemDescription ?? ""); break;
            case "MeetsRequirement": builder.AddContent(0, item.MeetsRequirement ? "是" : "否"); break;
            case "OnSiteAction": builder.AddContent(0, item.OnSiteAction ?? ""); break;
            case "AttachmentCount":
                if (item.AttachmentCount > 0)
                {
                    // 点击直接打开查看弹窗（含照片大图），QualityView 用户即可用
                    builder.OpenElement(0, "span");
                    builder.AddAttribute(1, "class", "cell-link");
                    builder.AddAttribute(2, "onclick",
                        EventCallback.Factory.Create<Microsoft.AspNetCore.Components.Web.MouseEventArgs>(this, () => OpenViewDialog(item.Id)));
                    builder.AddContent(3, $"{item.AttachmentCount} 张");
                    builder.CloseElement();
                }
                else builder.AddContent(0, "-");
                break;
            case "DataSource": builder.AddContent(0, DisplayHelper.GetDataSourceText(item.DataSource)); break;
            case "UpdatedTime": builder.AddContent(0, item.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm")); break;
            default: builder.AddContent(0, ""); break;
        }
    };

    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (_columnFilters.Count > 0)
            extras["columnFilters"] = JsonSerializer.Serialize(_columnFilters.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
        if (!string.IsNullOrEmpty(_dateFrom)) extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrEmpty(_dateTo)) extras["dateTo"] = _dateTo;
        await PageState.SaveAsync(PageKey, new PageState
        {
            SortBy = sortColumn,
            IsDescending = sortDescending,
            Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
            PageIndex = _currentPage,
            Extras = extras
        });
    }

    private void NavigateToCreate() => Navigation.NavigateTo("/quality/cold-roll-draw-first-inspection/create");
    private void NavigateToEdit(int id) => Navigation.NavigateTo($"/quality/cold-roll-draw-first-inspection/{id}/edit");

    /// <summary>查看弹窗（只读全字段 + 照片大图 + 打印），与 QualityEdit 门控解耦</summary>
    private async Task OpenViewDialog(int id)
    {
        var options = new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = true, CloseButton = true };
        var parameters = new DialogParameters { ["FirstInspectionId"] = id };
        await DialogService.ShowAsync<ColdRollDrawFirstInspectionViewDialog>("查看轧拉首检", parameters, options);
    }

    private async Task DeleteItem(ColdRollDrawFirstInspectionDto item)
    {
        var dialog = DialogService.Show<ConfirmDialog>("确认", new DialogParameters
        {
            ["ContentText"] = $"确定要删除生产批号 \"{item.ProductionBatchNo}\" 的轧拉首检记录（SJ{item.Id:D4}）吗？\n\n关联的首检照片将一并删除，且数据不可恢复！",
            ["ConfirmText"] = "确认删除",
            ["Color"] = Color.Error
        });
        var dr = await dialog.Result;
        if (dr.Canceled) return;

        try
        {
            var result = await FirstInspectionService.DeleteAsync(item.Id);
            if (result.Success) { Snackbar.Add("删除成功", Severity.Success); if (table != null) await table.ReloadServerData(); await LoadFilterContextsAsync(); }
            else Snackbar.Add(result.Message ?? "删除失败", Severity.Error);
        }
        catch (Exception ex) { Snackbar.Add($"删除失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
    }
}
