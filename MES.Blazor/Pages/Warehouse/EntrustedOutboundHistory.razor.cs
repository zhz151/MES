using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using MES.Core.Enums;
using MES.Core.Models;
using MES.Shared.Constants;
using System.Text.Json;

namespace MES.Blazor.Pages.Warehouse;

/// <summary>
/// 受托加工库出库历史（来料区=原料生产出库 RawIssue；成品区=成品交付出库 FinishedDeliver，共用组件，Stage 区分）。
/// 支持列显隐、排序、每列筛选、分页汇总与勾选打印，以及内联更正/删除出库记录（按 delta 回补台账结余）。
/// </summary>
public partial class EntrustedOutboundHistory
{
    [Parameter] public EntrustedInventoryStage Stage { get; set; }

    [Inject] private EntrustedInventoryService InventoryService { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;
    [Inject] private ColumnPrefsService ColumnPrefs { get; set; } = default!;
    [Inject] private PageStateService PageState { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private HttpClient Http { get; set; } = default!;
    [Inject] private IDialogService DialogService { get; set; } = default!;

    // ===================== 出库记录更正 / 删除 =====================
    private int? _editingId;
    private OutboundEditModel? _editModel;
    private bool _editSaving;

    private MudTable<EntrustedOutboundRecordDto>? table;
    private List<EntrustedOutboundRecordDto> _pageItems = new();
    private int _totalCount;
    private int _currentPage = 1;
    private int _pageSize = 10;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;

    private string sortColumn = "OutboundDate";
    private bool sortDescending = true;

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // ========== 分页汇总 ==========
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "OutboundQuantity", "OutboundWeight",
    };
    private static readonly HashSet<string> _centerColumnKeys = new(StringComparer.Ordinal)
    {
        "OutboundQuantity", "OutboundWeight",
    };

    // ========== 勾选打印 ==========
    private readonly HashSet<int> _selectedIds = new();

    // ========== 列定义 ==========
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    private bool IsFinished => Stage == EntrustedInventoryStage.Finished;
    private string StageSeg => IsFinished ? "finished" : "raw";
    private string StagePath => $"/entrusted-warehouse/{StageSeg}";
    private string StageName => IsFinished ? "受托加工库-成品区" : "受托加工库-来料区";
    private string Title => $"{StageName} - 出库历史记录查询";
    private string _prefsKey => $"entrusted_outbound_{StageSeg}_v2";
    private string _stateKey => $"entrustedoutbound{StageSeg}";

    private List<ColumnDef> BuildColumnDefs()
    {
        var cols = new List<ColumnDef>
        {
            new() { Key = "EntrustedBatchNo",  Label = "台账编号",   SortKey = "entrustedbatchno",  FilterType = "string", Width = "130" },
            new() { Key = "FullOrderNo",       Label = "加工单号",   SortKey = "fullorderno",       Width = "140" },
            new() { Key = "CustomerName",      Label = "委托客户",   SortKey = "customername",      FilterType = "string", Width = "110" },
        };

        // 成品区：加工单号后追加「入库类型」，生产批号后再接来料形态等 4 列
        if (IsFinished)
        {
            cols.Add(new() { Key = "InboundType", Label = "入库类型", SortKey = "inboundtype", FilterType = "enum", Width = "110",
                EnumOptions = DisplayHelper.GetEnumFilterOptions<EntrustedInboundType>() });
        }

        // 生产批号仅成品区台账有值（来料区来料无生产批次），来料区隐藏该列
        cols.Add(new() { Key = "ProcessingBatchNo", Label = "生产批号", SortKey = "processingbatchno", FilterType = "string", Width = "140", IsApplicable = IsFinished });

        cols.AddRange(new ColumnDef[]
        {
            new() { Key = "MaterialForm",        Label = "来料形态", SortKey = "materialform",        FilterType = "enum",   Width = "100",
                EnumOptions = DisplayHelper.GetEnumFilterOptions<MaterialForm>() },
            new() { Key = "StandardGrade",       Label = "标准牌号", SortKey = "standardgrade",       FilterType = "string", Width = "100" },
            new() { Key = "Specification",       Label = "规格",     SortKey = "specification",       FilterType = "string", Width = "120" },
            new() { Key = "ManufacturingStatus", Label = "制造状态", SortKey = "manufacturingstatus", FilterType = "enum",   Width = "100",
                EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>() },
            new() { Key = "OutboundType",      Label = "出库类型",   SortKey = "outboundtype",      FilterType = "enum",   Width = "120",
                EnumOptions = DisplayHelper.GetEnumFilterOptions<EntrustedOutboundType>() },
            new() { Key = "OutboundQuantity",  Label = "出库支数",   SortKey = "outboundquantity",  Width = "90" },
            new() { Key = "OutboundWeight",    Label = "出库重量(kg)", SortKey = "outboundweight",  Width = "120" },
            new() { Key = "OutboundDate",      Label = "出库日期",   SortKey = "outbounddate",      Width = "110" },
            new() { Key = "Remark",            Label = "备注",       SortKey = "remark",            FilterType = "string", Width = "140" },
            new() { Key = "CreatedBy",         Label = "创建人",     SortKey = "createdby",         FilterType = "string", Width = "100", Visible = false },
            new() { Key = "CreatedTime",       Label = "创建时间",   SortKey = "createdtime",       FilterType = "string", Width = "130", Visible = false },
        });

        return cols;
    }

    private void GoBack() => Navigation.NavigateTo(StagePath);

    private static bool IsNumericColumn(ColumnDef col) => _centerColumnKeys.Contains(col.Key);

    // ========== 列选择操作 ==========
    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();
    private async Task SaveColumnPrefs() => await ColumnPrefs.SaveAsync(_prefsKey, null, _allColumns);

    private async Task ResetColumnDisplay()
    {
        _allColumns = BuildColumnDefs();
        await SaveColumnPrefs();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 分页汇总 ==========
    private void ComputePageSums()
    {
        _pageSums.Clear();
        if (_pageItems.Count == 0) return;

        foreach (var col in _visibleColumns.Where(c => _summableColumnKeys.Contains(c.Key)))
        {
            switch (col.Key)
            {
                case "OutboundQuantity":
                    _pageSums[col.Key] = _pageItems.Sum(i => i.OutboundQuantity).ToString();
                    break;
                case "OutboundWeight":
                    _pageSums[col.Key] = DisplayHelper.FormatWeight1(_pageItems.Sum(i => i.OutboundWeight));
                    break;
            }
        }
    }

    private string RenderFooterCell(ColumnDef col)
        => _pageSums.TryGetValue(col.Key, out var sum) ? sum : "";

    // ========== 服务端数据加载 ==========
    private async Task<TableData<EntrustedOutboundRecordDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "outbounddate";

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

            var query = new EntrustedOutboundQueryParams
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

            var result = await InventoryService.GetOutboundPagedAsync(
                query,
                stage: Stage.ToString(),
                outboundDateFrom: ParseDate(_dateFrom),
                outboundDateTo: ParseDate(_dateTo));

            // 竞态保护：丢弃过期请求结果
            if (version != _loadVersion)
                return new TableData<EntrustedOutboundRecordDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                _totalCount = result.Data.TotalCount;
                _currentPage = state.Page + 1;
                ComputePageSums();
                BuildTextFilterOptionsFromPage();
                // 勾选只对当前页有效
                _selectedIds.RemoveWhere(id => !_pageItems.Any(x => x.Id == id));
            }
            else
            {
                _pageItems = new();
                _totalCount = 0;
                _pageSums.Clear();
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            _pageItems = new();
            _totalCount = 0;
        }

        return new TableData<EntrustedOutboundRecordDto> { Items = _pageItems, TotalItems = _totalCount };
    }

    private static DateTime? ParseDate(string? value)
        => DateTime.TryParse(value, out var d) ? d : null;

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

    // ========== 筛选上下文 ==========
    private void BuildFilterContextOptions()
    {
        _filterContextOptions.Clear();
        foreach (var col in _allColumns.Where(c => c.IsApplicable))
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
    }

    private void BuildTextFilterOptionsFromPage()
    {
        foreach (var col in _allColumns.Where(c => c.IsApplicable && c.FilterType == "string"))
        {
            var values = _pageItems
                .Select(i => GetCellDisplayText(i, col.Key))
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Distinct()
                .OrderBy(v => v)
                .ToList();

            var merged = values.Select(v => new ExcelFilterOption { Value = v!, Display = v!, Count = 0 }).ToList();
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

    // ========== 事件 ==========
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

    // ========== 勾选 ==========
    private bool AllPageSelected => _pageItems.Count > 0 && _pageItems.All(i => _selectedIds.Contains(i.Id));

    private void ToggleSelectAll(bool selectAll)
    {
        if (selectAll)
            foreach (var i in _pageItems) _selectedIds.Add(i.Id);
        else
            foreach (var i in _pageItems) _selectedIds.Remove(i.Id);
        StateHasChanged();
    }

    private void ToggleRowSelection(int id)
    {
        if (!_selectedIds.Add(id)) _selectedIds.Remove(id);
        StateHasChanged();
    }

    // ========== 打印选中 ==========
    private async Task PrintSelected()
    {
        if (_selectedIds.Count == 0)
        {
            Snackbar.Add("请先选择要打印的出库记录", Severity.Warning);
            return;
        }
        try
        {
            var columns = _visibleColumns.Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label }).ToList();
            var request = new OutboundPrintSelectedRequest
            {
                Ids = _selectedIds.Select(id => (long)id).ToArray(),
                Columns = columns
            };
            Snackbar.Add("正在生成PDF...", Severity.Info);
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.EntrustedInventory}/print-outbound-selected-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    // ========== 单元格显示 ==========
    private static string GetOutboundTypeText(EntrustedOutboundType type) => DisplayHelper.GetEntrustedOutboundTypeText(type);

    private RenderFragment RenderCell(EntrustedOutboundRecordDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "EntrustedBatchNo":
                builder.OpenElement(0, "strong");
                builder.AddContent(1, item.EntrustedBatchNo);
                builder.CloseElement();
                break;
            case "FullOrderNo":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.FullOrderNo) ? "-" : item.FullOrderNo);
                break;
            case "CustomerName":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.CustomerName) ? "-" : item.CustomerName);
                break;
            case "InboundType":
                builder.AddContent(0, DisplayHelper.GetEntrustedInboundTypeText(item.InboundType));
                break;
            case "MaterialForm":
                builder.AddContent(0, DisplayHelper.GetMaterialFormText(item.MaterialForm));
                break;
            case "StandardGrade":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.StandardGrade) ? "-" : item.StandardGrade);
                break;
            case "Specification":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.Specification) ? "-" : item.Specification);
                break;
            case "ManufacturingStatus":
                builder.AddContent(0, DisplayHelper.GetDeliveryStateText(item.ManufacturingStatus));
                break;
            case "ProcessingBatchNo":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.ProcessingBatchNo) ? "-" : item.ProcessingBatchNo);
                break;
            case "OutboundType":
                builder.AddContent(0, GetOutboundTypeText(item.OutboundType));
                break;
            case "OutboundQuantity":
                builder.AddContent(0, item.OutboundQuantity.ToString());
                break;
            case "OutboundWeight":
                builder.AddContent(0, DisplayHelper.FormatWeight1(item.OutboundWeight));
                break;
            case "OutboundDate":
                builder.AddContent(0, item.OutboundDate == default ? "-" : item.OutboundDate.ToString("yyyy-MM-dd"));
                break;
            case "Remark":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.Remark) ? "-" : item.Remark);
                break;
            case "CreatedBy":
                builder.AddContent(0, string.IsNullOrEmpty(item.CreatedBy) ? "-" : item.CreatedBy);
                break;
            case "CreatedTime":
                builder.AddContent(0, item.CreatedTime == default ? "-" : item.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));
                break;
        }
    };

    // 供字符串列筛选选项取值（返回原始值，空值由调用方过滤）
    private static string? GetCellDisplayText(EntrustedOutboundRecordDto item, string key) => key switch
    {
        "EntrustedBatchNo" => item.EntrustedBatchNo,
        "CustomerName" => item.CustomerName,
        "StandardGrade" => item.StandardGrade,
        "Specification" => item.Specification,
        "ProcessingBatchNo" => item.ProcessingBatchNo,
        "Remark" => item.Remark,
        "CreatedBy" => string.IsNullOrEmpty(item.CreatedBy) ? null : item.CreatedBy,
        "CreatedTime" => item.CreatedTime == default ? null : item.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
        _ => null
    };

    // ========== 初始化 ==========
    protected override async Task OnInitializedAsync()
    {
        _allColumns = BuildColumnDefs();
        var saved = await ColumnPrefs.LoadAsync(_prefsKey, null);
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

        var savedState = await PageState.LoadAsync(_stateKey);
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "OutboundDate";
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

    // ========== 持久化 ==========
    private async Task SavePageStateAsync()
    {
        var extras = new Dictionary<string, string>();
        if (!string.IsNullOrEmpty(_dateFrom)) extras["dateFrom"] = _dateFrom;
        if (!string.IsNullOrEmpty(_dateTo)) extras["dateTo"] = _dateTo;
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
        await PageState.SaveAsync(_stateKey, state);
    }

    // ===================== 出库记录更正 / 删除 =====================
    private void StartEdit(EntrustedOutboundRecordDto item)
    {
        _editingId = item.Id;
        _editModel = new OutboundEditModel
        {
            OutboundQuantity = item.OutboundQuantity,
            OutboundWeight = item.OutboundWeight,
            OutboundDate = item.OutboundDate == default ? DateTime.Today.ToString("yyyy-MM-dd") : item.OutboundDate.ToString("yyyy-MM-dd"),
            Remark = item.Remark,
        };
    }

    private void CancelEdit()
    {
        _editingId = null;
        _editModel = null;
    }

    private async Task SaveEditAsync(EntrustedOutboundRecordDto item)
    {
        if (_editModel == null) return;

        var errors = new List<string>();
        if (_editModel.OutboundQuantity < 0) errors.Add("出库支数不能为负数");
        if (_editModel.OutboundWeight <= 0) errors.Add("出库重量必须大于0");
        if (!DateTime.TryParse(_editModel.OutboundDate, out var date)) errors.Add("出库日期格式错误（yyyy-MM-dd）");
        if (errors.Count > 0)
        {
            Snackbar.Add(string.Join("；", errors), Severity.Warning);
            return;
        }

        _editSaving = true;
        try
        {
            var req = new UpdateEntrustedOutboundRequest
            {
                OutboundQuantity = _editModel.OutboundQuantity,
                OutboundWeight = _editModel.OutboundWeight,
                OutboundDate = date,
                OperatorName = item.OperatorName,
                Remark = string.IsNullOrWhiteSpace(_editModel.Remark) ? null : _editModel.Remark!.Trim()
            };
            var result = await InventoryService.UpdateOutboundAsync(item.Id, req);
            if (result.Success)
            {
                Snackbar.Add(result.Message ?? "出库记录已更正", Severity.Success);
                CancelEdit();
                if (table != null) await table.ReloadServerData();
            }
            else
            {
                Snackbar.Add(result.Message ?? "出库记录更正失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add(ErrorMessageHelper.ToChinese(ex), Severity.Error);
        }
        finally
        {
            _editSaving = false;
        }
    }

    private async Task DeleteRowAsync(EntrustedOutboundRecordDto item)
    {
        var dialog = await DialogService.ShowAsync<ConfirmDialog>("删除确认", new DialogParameters
        {
            { "ContentText", $"确认删除出库记录「{item.EntrustedBatchNo}」({GetOutboundTypeText(item.OutboundType)}，{DisplayHelper.FormatWeight1(item.OutboundWeight)}kg)？删除后支数/重量将归还台账结余，且不可恢复。" },
            { "ConfirmText", "确认删除" },
            { "Color", Color.Error }
        });
        var dialogResult = await dialog.Result;
        if (dialogResult == null || dialogResult.Canceled) return;

        try
        {
            var result = await InventoryService.DeleteOutboundAsync(item.Id);
            if (result.Success)
            {
                Snackbar.Add(result.Message ?? "出库记录已删除", Severity.Success);
                if (_editingId == item.Id) CancelEdit();
                if (table != null) await table.ReloadServerData();
            }
            else
            {
                Snackbar.Add(result.Message ?? "出库记录删除失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add(ErrorMessageHelper.ToChinese(ex), Severity.Error);
        }
    }

    // ========== 内联编辑（出库历史） ==========
    private RenderFragment RenderInlineEditor(EntrustedOutboundRecordDto item, ColumnDef col) => builder =>
    {
        if (_editModel == null)
        {
            RenderCell(item, col)(builder);
            return;
        }

        switch (col.Key)
        {
            case "OutboundQuantity":
                builder.OpenComponent<MudNumericField<int>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "HideSpinButtons", true);
                builder.AddAttribute(3, "Value", _editModel.OutboundQuantity);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<int>(this, v => _editModel.OutboundQuantity = v));
                builder.CloseComponent();
                break;

            case "OutboundWeight":
                builder.OpenComponent<MudNumericField<decimal>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "HideSpinButtons", true);
                builder.AddAttribute(3, "Format", "G29");
                builder.AddAttribute(4, "Value", _editModel.OutboundWeight);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<decimal>(this, v => _editModel.OutboundWeight = v));
                builder.CloseComponent();
                break;

            case "OutboundDate":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Placeholder", "yyyy-MM-dd");
                builder.AddAttribute(4, "Value", _editModel.OutboundDate);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => _editModel.OutboundDate = v ?? string.Empty));
                builder.CloseComponent();
                break;

            case "Remark":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Value", _editModel.Remark);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => _editModel.Remark = v));
                builder.CloseComponent();
                break;

            default:
                RenderCell(item, col)(builder);
                break;
        }
    };

    // ========== 内联编辑模型 ==========
    private class OutboundEditModel
    {
        public int OutboundQuantity { get; set; }
        public decimal OutboundWeight { get; set; }
        public string OutboundDate { get; set; } = DateTime.Today.ToString("yyyy-MM-dd");
        public string? Remark { get; set; }
    }
}
