using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.Enums;
using MES.Core.Models;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using MES.Shared.Constants;
using System.Text.Json;

namespace MES.Blazor.Pages.Warehouse;

public partial class EntrustedInventoryList
{
    [Parameter] public EntrustedInventoryStage Stage { get; set; }

    /// <summary>
    /// 入库历史模式：展示全部入库记录（含已清零），启用勾选打印与内联更正/删除，隐藏「仅显示有余量」与新建入口。
    /// </summary>
    [Parameter] public bool HistoryMode { get; set; }

    [Inject] private HttpClient Http { get; set; } = default!;

    private MudTable<EntrustedInventoryDto>? table;
    private List<EntrustedInventoryDto> _pageItems = new();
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

    // ========== 勾选出库（库存列表：勾选批次 → 跳转独立出库录入页；成品区=交付，原料区=原料出库） ==========
    private readonly HashSet<int> _selectedIds = new();
    /// <summary>出库筛选开关：开启后显示批量出库按钮（参照 WarehouseInventory）。</summary>
    private bool _outboundMode;

    // ========== 入库历史更正 ==========
    private int? _editingId;
    private EntrustedEditModel? _editModel;
    private bool _editSaving;

    private string sortColumn = "InboundDate";
    private bool sortDescending = true;

    // ========== ExcelFilter 筛选 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // ========== 分页汇总 ==========
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "InitialQuantity", "InitialWeight", "RemainingQuantity", "RemainingWeight",
    };
    private static readonly HashSet<string> _centerColumnKeys = new(StringComparer.Ordinal)
    {
        "InitialQuantity", "InitialWeight", "RemainingQuantity", "RemainingWeight",
    };

    // ========== 列定义 ==========
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    private bool IsFinished => Stage == EntrustedInventoryStage.Finished;
    private string StageSeg => IsFinished ? "finished" : "raw";
    private string _prefsKey => $"entrusted_inventory_{StageSeg}_v2";
    private string _stateKey => $"entrustedinventory{StageSeg}{(HistoryMode ? "_history" : "")}";

    private List<ColumnDef> BuildColumnDefs()
    {
        var isFinished = IsFinished;
        return new List<ColumnDef>
        {
            // ===== ① 基本信息 =====
            new() { Key = "EntrustedBatchNo",  Label = "台账编号", SortKey = "EntrustedBatchNo", FilterType = "string", Width = "130", GroupKey = 1, GroupName = "① 基本信息" },
            new() { Key = "FullOrderNo",       Label = "加工单号", SortKey = "OrderNo",         FilterType = "string", Width = "140", GroupKey = 1, GroupName = "① 基本信息" },
            new() { Key = "CustomerName",      Label = "委托客户", SortKey = "CustomerName",    FilterType = "string", Width = "140", GroupKey = 1, GroupName = "① 基本信息" },
            new() { Key = "InboundType",       Label = "入库类型", SortKey = "InboundType",     FilterType = "enum",   Width = "100", GroupKey = 1, GroupName = "① 基本信息",
                EnumOptions = DisplayHelper.GetEnumFilterOptions<EntrustedInboundType>() },
            new() { Key = "ProcessingBatchNo", Label = "生产批号", SortKey = "ProcessingBatchNo", FilterType = "string", Width = "140", GroupKey = 1, GroupName = "① 基本信息", IsApplicable = isFinished },
            new() { Key = "InboundDate",       Label = "入库日期", SortKey = "InboundDate",     FilterType = "date",   Width = "110", GroupKey = 1, GroupName = "① 基本信息" },

            // ===== ② 物料信息 =====
            new() { Key = "MaterialForm",      Label = "来料形态", SortKey = "MaterialForm",    FilterType = "enum",   Width = "100", GroupKey = 2, GroupName = "② 物料信息",
                EnumOptions = DisplayHelper.GetEnumFilterOptions<MaterialForm>() },
            new() { Key = "StandardGrade",     Label = "标准牌号", SortKey = "StandardGrade",   FilterType = "string", Width = "110", GroupKey = 2, GroupName = "② 物料信息" },
            new() { Key = "PlantGrade",        Label = "工厂牌号", SortKey = "PlantGrade",      FilterType = "string", Width = "100", GroupKey = 2, GroupName = "② 物料信息" },
            new() { Key = "Specification",     Label = "规格",     SortKey = "Specification",   FilterType = "string", Width = "120", GroupKey = 2, GroupName = "② 物料信息" },
            new() { Key = "ManufacturingStatus", Label = "制造状态", SortKey = "ManufacturingStatus", FilterType = "enum", Width = "110", GroupKey = 2, GroupName = "② 物料信息",
                EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>() },
            new() { Key = "ManufacturingStatusAppendix", Label = "制态附录", SortKey = "ManufacturingStatusAppendix", FilterType = "string", Width = "120", GroupKey = 2, GroupName = "② 物料信息" },

            // ===== ③ 数量重量 =====
            new() { Key = "InitialQuantity",   Label = "入库支数",     SortKey = "InitialQuantity",   Width = "90",  GroupKey = 3, GroupName = "③ 数量重量", HeaderLines = new[] { "入库", "支数" } },
            new() { Key = "InitialWeight",     Label = "入库重量(kg)", SortKey = "InitialWeight",     Width = "110", GroupKey = 3, GroupName = "③ 数量重量", HeaderLines = new[] { "入库", "重量(kg)" } },
            new() { Key = "RemainingQuantity", Label = "剩余支数",     SortKey = "RemainingQuantity", Width = "90",  GroupKey = 3, GroupName = "③ 数量重量", HeaderLines = new[] { "剩余", "支数" }, IsApplicable = !HistoryMode },
            new() { Key = "RemainingWeight",   Label = "剩余重量(kg)", SortKey = "RemainingWeight",   Width = "110", GroupKey = 3, GroupName = "③ 数量重量", HeaderLines = new[] { "剩余", "重量(kg)" }, IsApplicable = !HistoryMode },

            // ===== ④ 其他（默认隐藏） =====
            new() { Key = "Remark",      Label = "备注",     SortKey = "Remark",      FilterType = "string", Width = "140", GroupKey = 4, GroupName = "④ 其他" },
            new() { Key = "CreatedBy",   Label = "创建人",   SortKey = "createdby",   FilterType = "string", Width = "100", Visible = false, GroupKey = 4, GroupName = "④ 其他" },
            new() { Key = "CreatedTime", Label = "创建时间", SortKey = "createdtime", FilterType = "date",   Width = "130", Visible = false, GroupKey = 4, GroupName = "④ 其他" },
            new() { Key = "UpdatedBy",   Label = "更新人",   SortKey = "updatedby",   FilterType = "string", Width = "100", Visible = false, GroupKey = 4, GroupName = "④ 其他" },
            new() { Key = "UpdatedTime", Label = "更新时间", SortKey = "updatedtime", FilterType = "date",   Width = "130", Visible = false, GroupKey = 4, GroupName = "④ 其他" },
        };
    }

    // ========== 列选择操作 ==========
    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefs();
    private async Task SaveColumnPrefs() => await ColumnPrefs.SaveAsync(_prefsKey, null, _allColumns);
    private async Task MoveColumnUp(ColumnDef col) => await SaveColumnPrefs();
    private async Task MoveColumnDown(ColumnDef col) => await SaveColumnPrefs();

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
                case "InitialQuantity":
                    _pageSums[col.Key] = _pageItems.Sum(i => i.InitialQuantity).ToString();
                    break;
                case "InitialWeight":
                    _pageSums[col.Key] = DisplayHelper.FormatWeight1(_pageItems.Sum(i => i.InitialWeight));
                    break;
                case "RemainingQuantity":
                    _pageSums[col.Key] = _pageItems.Sum(i => i.RemainingQuantity).ToString();
                    break;
                case "RemainingWeight":
                    _pageSums[col.Key] = DisplayHelper.FormatWeight1(_pageItems.Sum(i => i.RemainingWeight));
                    break;
            }
        }
    }

    private string RenderFooterCell(ColumnDef col)
        => _pageSums.TryGetValue(col.Key, out var sum) ? sum : "-";

    // ========== 服务端数据加载 ==========
    private async Task<TableData<EntrustedInventoryDto>> LoadDataFromServer(TableState state)
    {
        _pageSize = state.PageSize;
        var version = ++_loadVersion;
        try
        {
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "InboundDate";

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

            var query = new EntrustedInventoryQueryParams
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

            // 库存列表只看仍有结余的台账；入库历史看全部（含已清零）
            var result = await InventoryService.GetPagedAsync(
                query,
                stage: Stage.ToString(),
                hasRemaining: HistoryMode ? (bool?)null : true,
                inboundDateFrom: dateFrom,
                inboundDateTo: dateTo);

            // 竞态保护：丢弃过期请求结果
            if (version != _loadVersion)
                return new TableData<EntrustedInventoryDto> { Items = _pageItems, TotalItems = _totalCount };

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
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
            _pageItems = new();
            _totalCount = 0;
        }

        return new TableData<EntrustedInventoryDto> { Items = _pageItems, TotalItems = _totalCount };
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

    private static bool IsNumericColumn(ColumnDef col) => _centerColumnKeys.Contains(col.Key);

    // ===================== 勾选出库 / 历史更正 列开关 =====================
    /// <summary>打印选中：库存列表与入库历史均可用（参照 WarehouseInventory / InboundHistory）。</summary>
    private bool ShowPrintSelection => true;
    /// <summary>前置勾选列：库存列表批量出库 或 历史勾选打印，两态均显示。</summary>
    private bool ShowLeadingSelection => true;
    /// <summary>操作列：仅入库历史显示（更正/删除）。</summary>
    private bool ShowOperationColumn => HistoryMode;
    /// <summary>批量出库按钮文案（成品区=交付，原料区=原料出库）。</summary>
    private string OutboundActionText => IsFinished ? "交付出库" : "原料出库";

    private string StageName => IsFinished ? "对外加工成品区" : "对外加工原料区";
    private string Title => HistoryMode ? $"{StageName} - 入库历史记录查询及更正" : StageName;

    // ===================== 勾选 =====================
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

    // ===================== 库存列表批量出库（成品交付 / 原料出库） =====================
    private void ToggleOutboundMode()
    {
        _outboundMode = !_outboundMode;
        if (!_outboundMode) _selectedIds.Clear();
    }

    private void NavigateToOutbound()
    {
        var rows = _pageItems.Where(i => _selectedIds.Contains(i.Id)).ToList();
        if (rows.Count == 0)
        {
            Snackbar.Add($"请先勾选要{OutboundActionText}的批次", Severity.Warning);
            return;
        }
        OutboundState.SelectedBatches = rows;
        OutboundState.Stage = Stage;
        _outboundMode = false;
        _selectedIds.Clear();
        Navigation.NavigateTo($"{StagePath}/outbound");
    }

    // ===================== 入库历史：更正 / 删除 =====================
    private bool IsEditing(int id) => _editingId == id;

    private void StartEdit(EntrustedInventoryDto item)
    {
        _editingId = item.Id;
        _editModel = new EntrustedEditModel
        {
            MaterialForm = item.MaterialForm,
            StandardGrade = item.StandardGrade,
            PlantGrade = item.PlantGrade,
            Specification = item.Specification ?? string.Empty,
            ManufacturingStatus = item.ManufacturingStatus,
            ManufacturingStatusAppendix = item.ManufacturingStatusAppendix,
            ProcessingBatchNo = item.ProcessingBatchNo,
            InitialQuantity = item.InitialQuantity,
            InitialWeight = item.InitialWeight,
            InboundDate = item.InboundDate == default ? DateTime.Today.ToString("yyyy-MM-dd") : item.InboundDate.ToString("yyyy-MM-dd"),
            Remark = item.Remark,
        };
    }

    private void CancelEdit()
    {
        _editingId = null;
        _editModel = null;
    }

    private async Task SaveEditAsync(EntrustedInventoryDto item)
    {
        if (_editModel == null) return;

        var errors = new List<string>();
        if (_editModel.InitialQuantity <= 0) errors.Add("入库支数必须大于0");
        if (_editModel.InitialWeight <= 0) errors.Add("入库重量必须大于0");
        if (!DateTime.TryParse(_editModel.InboundDate, out var date)) errors.Add("入库日期格式错误（yyyy-MM-dd）");
        if (IsFinished && string.IsNullOrWhiteSpace(_editModel.ProcessingBatchNo)) errors.Add("生产批号不能为空");
        if (errors.Count > 0)
        {
            Snackbar.Add(string.Join("；", errors), Severity.Warning);
            return;
        }

        _editSaving = true;
        try
        {
            var req = new UpdateEntrustedBatchRequest
            {
                MaterialForm = _editModel.MaterialForm,
                StandardGrade = string.IsNullOrWhiteSpace(_editModel.StandardGrade) ? null : _editModel.StandardGrade!.Trim(),
                PlantGrade = string.IsNullOrWhiteSpace(_editModel.PlantGrade) ? null : _editModel.PlantGrade!.Trim(),
                Specification = string.IsNullOrWhiteSpace(_editModel.Specification) ? null : _editModel.Specification!.Trim(),
                ManufacturingStatus = _editModel.ManufacturingStatus,
                ManufacturingStatusAppendix = string.IsNullOrWhiteSpace(_editModel.ManufacturingStatusAppendix) ? null : _editModel.ManufacturingStatusAppendix!.Trim(),
                ProcessingBatchNo = string.IsNullOrWhiteSpace(_editModel.ProcessingBatchNo) ? null : _editModel.ProcessingBatchNo!.Trim(),
                InitialQuantity = _editModel.InitialQuantity,
                InitialWeight = _editModel.InitialWeight,
                InboundDate = date,
                Remark = string.IsNullOrWhiteSpace(_editModel.Remark) ? null : _editModel.Remark!.Trim()
            };
            var result = await InventoryService.UpdateBatchAsync(item.Id, req);
            if (result.Success)
            {
                Snackbar.Add(result.Message ?? "台账已更正", Severity.Success);
                CancelEdit();
                if (table != null) await table.ReloadServerData();
            }
            else
            {
                Snackbar.Add(result.Message ?? "台账更正失败", Severity.Error);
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

    private async Task DeleteRowAsync(EntrustedInventoryDto item)
    {
        var dialog = await DialogService.ShowAsync<ConfirmDialog>("删除确认", new DialogParameters
        {
            { "ContentText", $"确认删除台账「{item.EntrustedBatchNo}」({item.FullOrderNo})？删除后不可恢复。" },
            { "ConfirmText", "确认删除" },
            { "Color", Color.Error }
        });
        var dialogResult = await dialog.Result;
        if (dialogResult == null || dialogResult.Canceled) return;

        try
        {
            var result = await InventoryService.DeleteBatchAsync(item.Id);
            if (result.Success)
            {
                Snackbar.Add(result.Message ?? "台账已删除", Severity.Success);
                if (_editingId == item.Id) CancelEdit();
                if (table != null) await table.ReloadServerData();
            }
            else
            {
                Snackbar.Add(result.Message ?? "台账删除失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add(ErrorMessageHelper.ToChinese(ex), Severity.Error);
        }
    }

    // ========== 单元格渲染 ==========
    private RenderFragment RenderCell(EntrustedInventoryDto item, ColumnDef col) => builder =>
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
            case "ProcessingBatchNo":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.ProcessingBatchNo) ? "-" : item.ProcessingBatchNo);
                break;
            case "InboundDate":
                builder.AddContent(0, item.InboundDate == default ? "-" : item.InboundDate.ToString("yyyy-MM-dd"));
                break;
            case "MaterialForm":
                builder.AddContent(0, DisplayHelper.GetMaterialFormText(item.MaterialForm));
                break;
            case "StandardGrade":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.StandardGrade) ? "-" : item.StandardGrade);
                break;
            case "PlantGrade":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.PlantGrade) ? "-" : item.PlantGrade);
                break;
            case "Specification":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.Specification) ? "-" : item.Specification);
                break;
            case "ManufacturingStatus":
                builder.AddContent(0, DisplayHelper.GetDeliveryStateText(item.ManufacturingStatus));
                break;
            case "ManufacturingStatusAppendix":
                builder.AddContent(0, string.IsNullOrWhiteSpace(item.ManufacturingStatusAppendix) ? "-" : item.ManufacturingStatusAppendix);
                break;
            case "InitialQuantity":
                builder.AddContent(0, item.InitialQuantity.ToString());
                break;
            case "InitialWeight":
                builder.AddContent(0, DisplayHelper.FormatWeight1(item.InitialWeight));
                break;
            case "RemainingQuantity":
                builder.AddContent(0, item.RemainingQuantity.ToString());
                break;
            case "RemainingWeight":
                builder.AddContent(0, DisplayHelper.FormatWeight1(item.RemainingWeight));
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
            case "UpdatedBy":
                builder.AddContent(0, string.IsNullOrEmpty(item.UpdatedBy) ? "-" : item.UpdatedBy);
                break;
            case "UpdatedTime":
                builder.AddContent(0, item.UpdatedTime == default ? "-" : item.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));
                break;
        }
    };

    // ========== 内联编辑（入库历史） ==========
    private RenderFragment RenderInlineEditor(EntrustedInventoryDto item, ColumnDef col) => builder =>
    {
        if (_editModel == null)
        {
            RenderCell(item, col)(builder);
            return;
        }

        switch (col.Key)
        {
            case "MaterialForm":
                builder.OpenComponent<MudSelect<MaterialForm>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Value", _editModel.MaterialForm);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<MaterialForm>(this, v => _editModel.MaterialForm = v));
                builder.AddAttribute(5, "ChildContent", (RenderFragment)(b2 =>
                {
                    foreach (var m in Enum.GetValues<MaterialForm>())
                    {
                        b2.OpenComponent<MudSelectItem<MaterialForm>>(0);
                        b2.AddAttribute(1, "Value", m);
                        b2.AddAttribute(2, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, DisplayHelper.GetMaterialFormText(m))));
                        b2.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;

            case "ManufacturingStatus":
                builder.OpenComponent<MudSelect<DeliveryState?>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Value", _editModel.ManufacturingStatus);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<DeliveryState?>(this, v => _editModel.ManufacturingStatus = v));
                builder.AddAttribute(5, "ChildContent", (RenderFragment)(b2 =>
                {
                    b2.OpenComponent<MudSelectItem<DeliveryState?>>(0);
                    b2.AddAttribute(1, "Value", (DeliveryState?)null);
                    b2.AddAttribute(2, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, "（无）")));
                    b2.CloseComponent();
                    foreach (var s in Enum.GetValues<DeliveryState>())
                    {
                        b2.OpenComponent<MudSelectItem<DeliveryState?>>(0);
                        b2.AddAttribute(1, "Value", (DeliveryState?)s);
                        b2.AddAttribute(2, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, DisplayHelper.GetDeliveryStateText(s))));
                        b2.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;

            case "InitialQuantity":
                builder.OpenComponent<MudNumericField<int>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "HideSpinButtons", true);
                builder.AddAttribute(3, "Value", _editModel.InitialQuantity);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<int>(this, v => _editModel.InitialQuantity = v));
                builder.CloseComponent();
                break;

            case "InitialWeight":
                builder.OpenComponent<MudNumericField<decimal>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "HideSpinButtons", true);
                builder.AddAttribute(3, "Format", "G29");
                builder.AddAttribute(4, "Value", _editModel.InitialWeight);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<decimal>(this, v => _editModel.InitialWeight = v));
                builder.CloseComponent();
                break;

            case "InboundDate":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Placeholder", "yyyy-MM-dd");
                builder.AddAttribute(4, "Value", _editModel.InboundDate);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => _editModel.InboundDate = v ?? string.Empty));
                builder.CloseComponent();
                break;

            case "ProcessingBatchNo":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Value", _editModel.ProcessingBatchNo);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => _editModel.ProcessingBatchNo = v));
                builder.CloseComponent();
                break;

            case "StandardGrade":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Value", _editModel.StandardGrade);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => _editModel.StandardGrade = v));
                builder.CloseComponent();
                break;

            case "PlantGrade":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Value", _editModel.PlantGrade);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => _editModel.PlantGrade = v));
                builder.CloseComponent();
                break;

            case "Specification":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Value", _editModel.Specification);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => _editModel.Specification = v));
                builder.CloseComponent();
                break;

            case "ManufacturingStatusAppendix":
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Value", _editModel.ManufacturingStatusAppendix);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => _editModel.ManufacturingStatusAppendix = v));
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

    // ========== 打印选中（入库历史） ==========
    private async Task PrintSelected()
    {
        if (_selectedIds.Count == 0)
        {
            Snackbar.Add("请先选择要打印的台账记录", Severity.Warning);
            return;
        }
        try
        {
            var columns = _visibleColumns.Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label }).ToList();
            var request = new InventoryPrintSelectedRequest
            {
                Ids = _selectedIds.ToArray(),
                Columns = columns
            };
            Snackbar.Add("正在生成PDF...", Severity.Info);
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.EntrustedInventory}/print-inbound-selected-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private string? GetCellDisplayText(EntrustedInventoryDto item, string key) => key switch
    {
        "EntrustedBatchNo" => item.EntrustedBatchNo,
        "FullOrderNo" => item.FullOrderNo,
        "CustomerName" => item.CustomerName,
        "ProcessingBatchNo" => item.ProcessingBatchNo,
        "StandardGrade" => item.StandardGrade,
        "PlantGrade" => item.PlantGrade,
        "Specification" => item.Specification,
        "ManufacturingStatusAppendix" => item.ManufacturingStatusAppendix,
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

    private List<GroupHeaderInfo> GetGroupHeaders()
    {
        var result = new List<GroupHeaderInfo>();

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

        // 前置勾选列（库存列表交付出库 / 入库历史勾选打印）
        if (ShowLeadingSelection)
            result.Insert(0, new GroupHeaderInfo { GroupKey = 0, GroupName = "", TotalWidth = 40, ColumnCount = 0, CssClass = "" });
        // 后置操作列（入库历史：更正/删除）
        if (ShowOperationColumn)
            result.Add(new GroupHeaderInfo { GroupKey = 0, GroupName = "", TotalWidth = 150, ColumnCount = 0, CssClass = "" });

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

    private int TotalTableWidth => _visibleColumns.Sum(c => int.TryParse(c.Width, out var w) ? w : 100)
        + (ShowLeadingSelection ? 40 : 0)
        + (ShowOperationColumn ? 150 : 0);

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try { await JS.InvokeVoidAsync("initGroupHeaders", "#entrusted-inventory-list-table"); } catch { }
    }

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
            sortColumn = savedState.SortBy ?? "InboundDate";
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
        await PageState.SaveAsync(_stateKey, state);
    }

    // ===================== 导航 =====================
    private string StagePath => $"/warehouse/entrusted-inventory/{StageSeg}";

    private void GoInbound() => Navigation.NavigateTo($"{StagePath}/inbound");
    private void GoInboundHistory() => Navigation.NavigateTo($"{StagePath}/inbound-history");
    private void GoOutboundHistory() => Navigation.NavigateTo($"{StagePath}/outbound-history");
    private void GoBackToStock() => Navigation.NavigateTo(StagePath);

    // ===================== 行辅助类型 =====================
    /// <summary>入库历史内联更正的可编辑快照。</summary>
    private class EntrustedEditModel
    {
        public MaterialForm MaterialForm { get; set; }
        public string? StandardGrade { get; set; }
        public string? PlantGrade { get; set; }
        public string? Specification { get; set; }
        public DeliveryState? ManufacturingStatus { get; set; }
        public string? ManufacturingStatusAppendix { get; set; }
        public string? ProcessingBatchNo { get; set; }
        public int InitialQuantity { get; set; }
        public decimal InitialWeight { get; set; }
        public string InboundDate { get; set; } = DateTime.Today.ToString("yyyy-MM-dd");
        public string? Remark { get; set; }
    }
}
