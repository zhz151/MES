using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Quality;
using MES.Core.Enums;
using MES.Core.Models;

namespace MES.Blazor.Pages.Quality;

public partial class CertificateCreate
{
    // ========== 注入 ==========
    [Inject] private CertificateService Svc { get; set; } = null!;
    [Inject] private DictValueDefinitionService DictSvc { get; set; } = null!;
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Inject] private ISnackbar Snackbar { get; set; } = null!;
    [Inject] private ColumnPrefsService ColumnPrefs { get; set; } = null!;

    // ========== 阶段控制 ==========
    private bool _inEditor;

    // ========== Step 1：选择数据源 ==========
    private string _sourceType = "Inventory"; // Inventory | Outbound
    private string _keyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;
    private int _pageIndex = 1;
    private int _pageSize = 20;
    private int _totalCount;
    private string _sortBy = nameof(CertificateInventoryCandidateDto.InventoryBatchNo);
    private bool _sortDesc;
    private bool _isLoading;
    private bool _isBuildingDraft;

    // 候选表列定义与筛选（仿仓库列表：列显隐偏好 + ExcelFilter 全列筛选）
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns => _allColumns.Where(c => c.Visible).ToList();
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();


    private const string InventoryColumnPrefsPage = "certificate_candidate_inventory";
    private const string OutboundColumnPrefsPage = "certificate_candidate_outbound";
    private string CurrentColumnPrefsPage => _sourceType == "Inventory" ? InventoryColumnPrefsPage : OutboundColumnPrefsPage;

    private List<CertificateInventoryCandidateDto> _inventoryRows = new();
    private List<CertificateOutboundCandidateDto> _outboundRows = new();

    // 选中行：Id → 工单号（跨页保留；同一次只能同一个工单号）
    private Dictionary<int, string?> _selectedInventory = new();
    private Dictionary<long, string?> _selectedOutbound = new();

    // ========== Step 2：证书头字段（草稿自动填入，可手动修改） ==========
    private string _certIssueDate = DateTime.Today.ToString("yyyy-MM-dd");
    private string _certOrderNo = string.Empty;
    private string? _certWorkOrderNo;
    private string? _certCustomerName;
    private string? _certProductStandard;
    private string? _certProductName;
    private DeliveryState? _certDeliveryStatus;
    private string? _certDeliveryStateAppendix;
    private string? _certRemark;

    private List<DictValueInfoDto> _appendixOptions = new();

    // ========== Step 2：子表 ==========
    // 基本信息列表模式：单行占位（值绑定在证书头字段上，不使用行对象）
    private static readonly int[] _basicInfoRows = { 0 };

    private List<CertificateItemDto> _subItems = new();
    private bool _isAutoFilling;
    private bool _isSubmitting;

    // ========== 初始化 ==========
    protected override async Task OnInitializedAsync()
    {
        await LoadAppendixOptionsAsync();
        await LoadColumnsAsync();
        await LoadContentColumnsAsync();
        await LoadFilterContextsAsync();
        await LoadCandidatesAsync();
    }

    private async Task LoadAppendixOptionsAsync()
    {
        try
        {
            var result = await DictSvc.GetEnabledValuesAsync(DictValueDefaults.DeliveryStateAppendixKey);
            if (result.Success && result.Data is { Count: > 0 })
                _appendixOptions = result.Data;
            else
                _appendixOptions = DeliveryStateAppendixKeys.All
                    .Select(k => new DictValueInfoDto { Value = k, DisplayName = k, DisplayOrder = 0, IsEnabled = true })
                    .ToList();
        }
        catch
        {
            _appendixOptions = DeliveryStateAppendixKeys.All
                .Select(k => new DictValueInfoDto { Value = k, DisplayName = k, DisplayOrder = 0, IsEnabled = true })
                .ToList();
        }
    }

    // ========== 候选数据加载 ==========

    private async Task LoadCandidatesAsync()
    {
        _isLoading = true;
        try
        {
            var from = DateTime.TryParse(_dateFrom, out var df) ? df : (DateTime?)null;
            var to = DateTime.TryParse(_dateTo, out var dt) ? dt : (DateTime?)null;
            var filters = SerializeFilters();

            if (_sourceType == "Inventory")
            {
                var result = await Svc.GetInventoryCandidatesAsync(
                    _pageIndex, _pageSize, _keyword, _sortBy, _sortDesc, from, to, filters);
                if (result.Success && result.Data != null)
                {
                    _inventoryRows = result.Data.Items;
                    _totalCount = result.Data.TotalCount;
                }
                else
                {
                    _inventoryRows = new();
                    _totalCount = 0;
                    Snackbar.Add(result.Message ?? "加载数据失败", Severity.Error);
                }
            }
            else
            {
                var result = await Svc.GetOutboundCandidatesAsync(
                    _pageIndex, _pageSize, _keyword, _sortBy, _sortDesc, from, to, filters);
                if (result.Success && result.Data != null)
                {
                    _outboundRows = result.Data.Items;
                    _totalCount = result.Data.TotalCount;
                }
                else
                {
                    _outboundRows = new();
                    _totalCount = 0;
                    Snackbar.Add(result.Message ?? "加载数据失败", Severity.Error);
                }
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isLoading = false;
        }
    }

    private async Task SwitchSourceAsync(string source)
    {
        if (_sourceType == source) return;

        _sourceType = source;
        _keyword = string.Empty;
        _dateFrom = string.Empty;
        _dateTo = string.Empty;
        _pageIndex = 1;
        _inventoryRows = new();
        _outboundRows = new();
        _totalCount = 0;
        _selectedInventory.Clear();
        _selectedOutbound.Clear();
        _columnFilters.Clear();
        _filterContextOptions.Clear();

        if (source == "Inventory")
        {
            _sortBy = nameof(CertificateInventoryCandidateDto.InventoryBatchNo);
            _sortDesc = false;
        }
        else
        {
            _sortBy = nameof(CertificateOutboundCandidateDto.OutboundDate);
            _sortDesc = true;
        }

        await LoadColumnsAsync();
        await LoadFilterContextsAsync();
        await LoadCandidatesAsync();
    }

    // ========== 候选表列定义 / 列偏好 / 筛选 ==========

    private static List<ColumnDef> GetAllInventoryColumnDefs() => new()
    {
        new() { Key = "InventoryBatchNo", Width = "60",      Label = "入库号",     SortKey = "InventoryBatchNo",      FilterType = "string" },
        new() { Key = "InboundDate", Width = "60",           Label = "入库日期",   SortKey = "InboundDate" },
        new() { Key = "InboundSource", Width = "60",         Label = "来源类型",   SortKey = "InboundSource",         FilterType = "string" },
        new() { Key = "OrderMatch", Width = "60",            Label = "成品归属",   SortKey = "OrderMatch",            FilterType = "string" },
        new() { Key = "SalesOrderNo", Width = "60",          Label = "订单号",     SortKey = "SalesOrderNo",          FilterType = "string" },
        new() { Key = "WorkOrderNo", Width = "60",           Label = "工单号",     SortKey = "WorkOrderNo",           FilterType = "string" },
        new() { Key = "CustomerShortName", Width = "60",     Label = "客户简称",   SortKey = "CustomerShortName",     FilterType = "string" },
        new() { Key = "ProductionBatchNo", Width = "60",     Label = "生产批号",   SortKey = "ProductionBatchNo",     FilterType = "string" },
        new() { Key = "HeatNo", Width = "60",                Label = "炉号",       SortKey = "HeatNo",                FilterType = "string" },
        new() { Key = "DeliveryStatus", Width = "60",        Label = "交货状态",   SortKey = "DeliveryStatus",        FilterType = "enum" },
        new() { Key = "DeliveryStateAppendix", Width = "60", Label = "交态附录",   SortKey = "DeliveryStateAppendix", FilterType = "string" },
        new() { Key = "StandardGrade", Width = "60",         Label = "标准牌号",   SortKey = "StandardGrade",         FilterType = "string" },
        new() { Key = "ProductStandard", Width = "60",       Label = "产品标准",   SortKey = "ProductStandard",       FilterType = "string" },
        new() { Key = "Specification", Width = "60",         Label = "规格",       SortKey = "Specification",         FilterType = "string" },
        new() { Key = "LengthStatus", Width = "60",          Label = "长度状态",   SortKey = "LengthStatus",          FilterType = "enum" },
        new() { Key = "MinLength", Width = "60",             Label = "最小长度",   SortKey = "MinLength" },
        new() { Key = "MaxLength", Width = "60",             Label = "最大长度",   SortKey = "MaxLength" },
        new() { Key = "RemainingQuantity", Width = "60",     Label = "剩余支数",   SortKey = "RemainingQuantity" },
        new() { Key = "RemainingWeight", Width = "60",       Label = "剩余重量",   SortKey = "RemainingWeight" },
        new() { Key = "RemainingMeters", Width = "60",       Label = "剩余米数",   SortKey = "RemainingMeters" },
    };

    private static List<ColumnDef> GetAllOutboundColumnDefs() => new()
    {
        new() { Key = "OutboundId", Width = "60",            Label = "出库号",     SortKey = "OutboundId" },
        new() { Key = "InventoryBatchNo", Width = "60",      Label = "入库号",     SortKey = "InventoryBatchNo",      FilterType = "string" },
        new() { Key = "OutboundDate", Width = "60",          Label = "出库日期",   SortKey = "OutboundDate" },
        new() { Key = "OutboundType", Width = "60",          Label = "出库类型",   SortKey = "OutboundType",          FilterType = "enum" },
        new() { Key = "OrderMatch", Width = "60",            Label = "成品归属",   SortKey = "OrderMatch",            FilterType = "string" },
        new() { Key = "SalesOrderNo", Width = "60",          Label = "订单号",     SortKey = "SalesOrderNo",          FilterType = "string" },
        new() { Key = "WorkOrderNo", Width = "60",           Label = "工单号",     SortKey = "WorkOrderNo",           FilterType = "string" },
        new() { Key = "CustomerShortName", Width = "60",     Label = "客户简称",   SortKey = "CustomerShortName",     FilterType = "string" },
        new() { Key = "ProductionBatchNo", Width = "60",     Label = "生产批号",   SortKey = "ProductionBatchNo",     FilterType = "string" },
        new() { Key = "HeatNo", Width = "60",                Label = "炉号",       SortKey = "HeatNo",                FilterType = "string" },
        new() { Key = "DeliveryStatus", Width = "60",        Label = "交货状态",   SortKey = "DeliveryStatus",        FilterType = "enum" },
        new() { Key = "DeliveryStateAppendix", Width = "60", Label = "交态附录",   SortKey = "DeliveryStateAppendix", FilterType = "string" },
        new() { Key = "StandardGrade", Width = "60",         Label = "标准牌号",   SortKey = "StandardGrade",         FilterType = "string" },
        new() { Key = "ProductStandard", Width = "60",       Label = "产品标准",   SortKey = "ProductStandard",       FilterType = "string" },
        new() { Key = "Specification", Width = "60",         Label = "规格",       SortKey = "Specification",         FilterType = "string" },
        new() { Key = "LengthStatus", Width = "60",          Label = "长度状态",   SortKey = "LengthStatus",          FilterType = "enum" },
        new() { Key = "MinLength", Width = "60",             Label = "最小长度",   SortKey = "MinLength" },
        new() { Key = "MaxLength", Width = "60",             Label = "最大长度",   SortKey = "MaxLength" },
        new() { Key = "OutboundQuantity", Width = "60",      Label = "出库支数",   SortKey = "OutboundQuantity" },
        new() { Key = "OutboundWeight", Width = "60",        Label = "出库重量",   SortKey = "OutboundWeight" },
        new() { Key = "OutboundMeters", Width = "60",        Label = "出库米数",   SortKey = "OutboundMeters" },
    };

    private async Task LoadColumnsAsync()
    {
        var cols = _sourceType == "Inventory" ? GetAllInventoryColumnDefs() : GetAllOutboundColumnDefs();
        try
        {
            var saved = await ColumnPrefs.LoadAsync(CurrentColumnPrefsPage, null);
            if (saved.Count > 0)
            {
                foreach (var s in saved)
                {
                    var match = cols.FirstOrDefault(c => c.Key == s.Key);
                    if (match != null) { match.Visible = s.Visible; match.UserWidth = s.UserWidth; }
                }
                var reordered = new List<ColumnDef>();
                foreach (var s in saved)
                {
                    var match = cols.FirstOrDefault(c => c.Key == s.Key);
                    if (match != null && !reordered.Contains(match)) reordered.Add(match);
                }
                foreach (var c in cols)
                {
                    if (!reordered.Contains(c)) reordered.Add(c);
                }
                cols = reordered;
            }
        }
        catch { }
        _allColumns = cols;
    }

    private async Task OnColumnToggle(ColumnDef col) => await SaveColumnPrefsAsync();
    private async Task OnColumnMove(ColumnDef col) => await SaveColumnPrefsAsync();
    private async Task SaveColumnPrefsAsync() => await ColumnPrefs.SaveAsync(CurrentColumnPrefsPage, null, _allColumns);

    private async Task ResetColumnDisplayAsync()
    {
        // 重置只恢复显隐与顺序，保留用户列宽（2026-12-24）
        var defaults = _sourceType == "Inventory" ? GetAllInventoryColumnDefs() : GetAllOutboundColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns);
        _allColumns = defaults;
        await SaveColumnPrefsAsync();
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

    private async Task LoadFilterContextsAsync()
    {
        try
        {
            var result = await Svc.GetCandidateFilterContextsAsync(_sourceType);
            _filterContextOptions = new();
            if (!result.Success || result.Data == null) return;
            foreach (var kvp in result.Data)
            {
                _filterContextOptions[kvp.Key] = kvp.Value.Select(v => new ExcelFilterOption
                {
                    Value = v,
                    Display = FormatFilterOptionDisplay(kvp.Key, v),
                    Count = 0
                }).ToList();
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"加载筛选选项失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Warning);
        }
    }

    private static string FormatFilterOptionDisplay(string fieldKey, string value) => fieldKey switch
    {
        "InboundSource" => DisplayHelper.GetInboundSourceText(value),
        "OrderMatch" => DisplayHelper.GetOrderMatchText(value),
        "OutboundType" => DisplayHelper.GetOutboundTypeText(value),
        "DeliveryStatus" => DisplayHelper.GetDeliveryStateText(value),
        "LengthStatus" => DisplayHelper.GetLengthStatusText(value),
        _ => value
    };

    private async Task OnColumnFilterChanged(string fieldKey, HashSet<string> selectedValues)
    {
        if (selectedValues != null && selectedValues.Count > 0)
            _columnFilters[fieldKey] = selectedValues;
        else
            _columnFilters.Remove(fieldKey);
        _pageIndex = 1;
        await LoadCandidatesAsync();
    }

    private RenderFragment RenderInventoryCell(CertificateInventoryCandidateDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case nameof(CertificateInventoryCandidateDto.InventoryBatchNo): builder.AddContent(0, item.InventoryBatchNo); break;
            case nameof(CertificateInventoryCandidateDto.InboundDate): builder.AddContent(0, item.InboundDate.ToString("yyyy-MM-dd")); break;
            case nameof(CertificateInventoryCandidateDto.InboundSource): builder.AddContent(0, DisplayHelper.GetInboundSourceText(item.InboundSource)); break;
            case nameof(CertificateInventoryCandidateDto.OrderMatch): builder.AddContent(0, DisplayHelper.GetOrderMatchText(item.OrderMatch)); break;
            case nameof(CertificateInventoryCandidateDto.SalesOrderNo): builder.AddContent(0, item.SalesOrderNo ?? "-"); break;
            case nameof(CertificateInventoryCandidateDto.WorkOrderNo): builder.AddContent(0, item.WorkOrderNo ?? "-"); break;
            case nameof(CertificateInventoryCandidateDto.CustomerShortName): builder.AddContent(0, item.CustomerShortName ?? "-"); break;
            case nameof(CertificateInventoryCandidateDto.ProductionBatchNo): builder.AddContent(0, item.ProductionBatchNo ?? "-"); break;
            case nameof(CertificateInventoryCandidateDto.HeatNo): builder.AddContent(0, item.HeatNo ?? "-"); break;
            case nameof(CertificateInventoryCandidateDto.DeliveryStatus): builder.AddContent(0, DisplayHelper.GetDeliveryStateText(item.DeliveryStatus)); break;
            case nameof(CertificateInventoryCandidateDto.DeliveryStateAppendix): builder.AddContent(0, item.DeliveryStateAppendix ?? "-"); break;
            case nameof(CertificateInventoryCandidateDto.StandardGrade): builder.AddContent(0, item.StandardGrade ?? "-"); break;
            case nameof(CertificateInventoryCandidateDto.ProductStandard): builder.AddContent(0, item.ProductStandard ?? "-"); break;
            case nameof(CertificateInventoryCandidateDto.Specification): builder.AddContent(0, item.Specification ?? "-"); break;
            case nameof(CertificateInventoryCandidateDto.LengthStatus): builder.AddContent(0, DisplayHelper.GetLengthStatusText(item.LengthStatus)); break;
            case nameof(CertificateInventoryCandidateDto.MinLength): builder.AddContent(0, item.MinLength?.ToString("G29") ?? "-"); break;
            case nameof(CertificateInventoryCandidateDto.MaxLength): builder.AddContent(0, item.MaxLength?.ToString("G29") ?? "-"); break;
            case nameof(CertificateInventoryCandidateDto.RemainingQuantity): builder.AddContent(0, item.RemainingQuantity); break;
            case nameof(CertificateInventoryCandidateDto.RemainingWeight): builder.AddContent(0, DisplayHelper.FormatWeight1(item.RemainingWeight)); break;
            case nameof(CertificateInventoryCandidateDto.RemainingMeters): builder.AddContent(0, item.RemainingMeters?.ToString("G29") ?? "-"); break;
        }
    };

    private RenderFragment RenderOutboundCell(CertificateOutboundCandidateDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case nameof(CertificateOutboundCandidateDto.OutboundId): builder.AddContent(0, item.OutboundId); break;
            case nameof(CertificateOutboundCandidateDto.InventoryBatchNo): builder.AddContent(0, item.InventoryBatchNo ?? "-"); break;
            case nameof(CertificateOutboundCandidateDto.OutboundDate): builder.AddContent(0, item.OutboundDate.ToString("yyyy-MM-dd")); break;
            case nameof(CertificateOutboundCandidateDto.OutboundType): builder.AddContent(0, DisplayHelper.GetOutboundTypeText(item.OutboundType)); break;
            case nameof(CertificateOutboundCandidateDto.OrderMatch): builder.AddContent(0, DisplayHelper.GetOrderMatchText(item.OrderMatch)); break;
            case nameof(CertificateOutboundCandidateDto.SalesOrderNo): builder.AddContent(0, item.SalesOrderNo ?? "-"); break;
            case nameof(CertificateOutboundCandidateDto.WorkOrderNo): builder.AddContent(0, item.WorkOrderNo ?? "-"); break;
            case nameof(CertificateOutboundCandidateDto.CustomerShortName): builder.AddContent(0, item.CustomerShortName ?? "-"); break;
            case nameof(CertificateOutboundCandidateDto.ProductionBatchNo): builder.AddContent(0, item.ProductionBatchNo ?? "-"); break;
            case nameof(CertificateOutboundCandidateDto.HeatNo): builder.AddContent(0, item.HeatNo ?? "-"); break;
            case nameof(CertificateOutboundCandidateDto.DeliveryStatus): builder.AddContent(0, DisplayHelper.GetDeliveryStateText(item.DeliveryStatus)); break;
            case nameof(CertificateOutboundCandidateDto.DeliveryStateAppendix): builder.AddContent(0, item.DeliveryStateAppendix ?? "-"); break;
            case nameof(CertificateOutboundCandidateDto.StandardGrade): builder.AddContent(0, item.StandardGrade ?? "-"); break;
            case nameof(CertificateOutboundCandidateDto.ProductStandard): builder.AddContent(0, item.ProductStandard ?? "-"); break;
            case nameof(CertificateOutboundCandidateDto.Specification): builder.AddContent(0, item.Specification ?? "-"); break;
            case nameof(CertificateOutboundCandidateDto.LengthStatus): builder.AddContent(0, DisplayHelper.GetLengthStatusText(item.LengthStatus)); break;
            case nameof(CertificateOutboundCandidateDto.MinLength): builder.AddContent(0, item.MinLength?.ToString("G29") ?? "-"); break;
            case nameof(CertificateOutboundCandidateDto.MaxLength): builder.AddContent(0, item.MaxLength?.ToString("G29") ?? "-"); break;
            case nameof(CertificateOutboundCandidateDto.OutboundQuantity): builder.AddContent(0, item.OutboundQuantity); break;
            case nameof(CertificateOutboundCandidateDto.OutboundWeight): builder.AddContent(0, DisplayHelper.FormatWeight1(item.OutboundWeight)); break;
            case nameof(CertificateOutboundCandidateDto.OutboundMeters): builder.AddContent(0, item.OutboundMeters?.ToString("G29") ?? "-"); break;
        }
    };

    private async Task OnKeywordChanged(string value)
    {
        _keyword = value ?? string.Empty;
        _pageIndex = 1;
        await LoadCandidatesAsync();
    }

    private async Task OnDateFromChanged(string value)
    {
        _dateFrom = value ?? string.Empty;
        _pageIndex = 1;
        await LoadCandidatesAsync();
    }

    private async Task OnDateToChanged(string value)
    {
        _dateTo = value ?? string.Empty;
        _pageIndex = 1;
        await LoadCandidatesAsync();
    }

    private async Task ToggleSortAsync(string field)
    {
        if (_sortBy == field)
            _sortDesc = !_sortDesc;
        else
        {
            _sortBy = field;
            _sortDesc = false;
        }
        _pageIndex = 1;
        await LoadCandidatesAsync();
    }

    private string SortIndicator(string? field)
    {
        if (string.IsNullOrEmpty(field) || _sortBy != field) return string.Empty;
        return _sortDesc ? " ▼" : " ▲";
    }

    private async Task GoPageAsync(int page)
    {
        _pageIndex = page;
        await LoadCandidatesAsync();
    }

    // ========== 行选择（限制同一工单号） ==========

    private string? CurrentSelectedWorkOrderNo()
    {
        IEnumerable<string?> values = _sourceType == "Inventory"
            ? _selectedInventory.Values
            : _selectedOutbound.Values;
        return values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
    }

    private bool CanSelectWorkOrder(string? workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo))
        {
            Snackbar.Add("该记录缺少工单号，无法选择", Severity.Warning);
            return false;
        }
        var current = CurrentSelectedWorkOrderNo();
        if (!string.IsNullOrEmpty(current)
            && !string.Equals(current, workOrderNo.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            Snackbar.Add($"每张质量证明书只能选择同一个工单号（已选：{current}）", Severity.Warning);
            return false;
        }
        return true;
    }

    private void SetInventorySelection(CertificateInventoryCandidateDto row, bool selected)
    {
        if (selected)
        {
            if (!CanSelectWorkOrder(row.WorkOrderNo)) return;
            _selectedInventory[row.Id] = row.WorkOrderNo;
        }
        else
        {
            _selectedInventory.Remove(row.Id);
        }
    }

    private void SetOutboundSelection(CertificateOutboundCandidateDto row, bool selected)
    {
        if (selected)
        {
            if (!CanSelectWorkOrder(row.WorkOrderNo)) return;
            _selectedOutbound[row.OutboundId] = row.WorkOrderNo;
        }
        else
        {
            _selectedOutbound.Remove(row.OutboundId);
        }
    }

    private bool IsInventorySelected(int id) => _selectedInventory.ContainsKey(id);
    private bool IsOutboundSelected(long outboundId) => _selectedOutbound.ContainsKey(outboundId);

    private bool IsInventoryPageAllSelected()
    {
        var selectable = _inventoryRows.Where(r => !string.IsNullOrWhiteSpace(r.WorkOrderNo)).ToList();
        return selectable.Count > 0 && selectable.All(r => _selectedInventory.ContainsKey(r.Id));
    }

    private bool IsOutboundPageAllSelected()
    {
        var selectable = _outboundRows.Where(r => !string.IsNullOrWhiteSpace(r.WorkOrderNo)).ToList();
        return selectable.Count > 0 && selectable.All(r => _selectedOutbound.ContainsKey(r.OutboundId));
    }

    private void SelectAllInventoryPage(bool value)
    {
        if (!value)
        {
            foreach (var r in _inventoryRows) _selectedInventory.Remove(r.Id);
            return;
        }
        var selectable = _inventoryRows.Where(r => !string.IsNullOrWhiteSpace(r.WorkOrderNo)).ToList();
        if (selectable.Count == 0)
        {
            Snackbar.Add("当前页没有可选择的记录（缺少工单号）", Severity.Warning);
            return;
        }
        var current = CurrentSelectedWorkOrderNo();
        if (string.IsNullOrEmpty(current))
        {
            var distinctWos = selectable.Select(r => r.WorkOrderNo!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (distinctWos.Count > 1)
            {
                Snackbar.Add("当前页包含多个工单号，请先勾选一条记录后再使用全选", Severity.Warning);
                return;
            }
            current = distinctWos[0];
        }
        foreach (var r in selectable.Where(r => string.Equals(r.WorkOrderNo!.Trim(), current, StringComparison.OrdinalIgnoreCase)))
            _selectedInventory[r.Id] = r.WorkOrderNo;
    }

    private void SelectAllOutboundPage(bool value)
    {
        if (!value)
        {
            foreach (var r in _outboundRows) _selectedOutbound.Remove(r.OutboundId);
            return;
        }
        var selectable = _outboundRows.Where(r => !string.IsNullOrWhiteSpace(r.WorkOrderNo)).ToList();
        if (selectable.Count == 0)
        {
            Snackbar.Add("当前页没有可选择的记录（缺少工单号）", Severity.Warning);
            return;
        }
        var current = CurrentSelectedWorkOrderNo();
        if (string.IsNullOrEmpty(current))
        {
            var distinctWos = selectable.Select(r => r.WorkOrderNo!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (distinctWos.Count > 1)
            {
                Snackbar.Add("当前页包含多个工单号，请先勾选一条记录后再使用全选", Severity.Warning);
                return;
            }
            current = distinctWos[0];
        }
        foreach (var r in selectable.Where(r => string.Equals(r.WorkOrderNo!.Trim(), current, StringComparison.OrdinalIgnoreCase)))
            _selectedOutbound[r.OutboundId] = r.WorkOrderNo;
    }

    private int SelectedCount => _sourceType == "Inventory" ? _selectedInventory.Count : _selectedOutbound.Count;
    private bool HasSelection => SelectedCount > 0;

    // ========== 进入编辑（组装草稿 + 自动填充一次） ==========

    private async Task EnterEditorAsync()
    {
        if (!HasSelection)
        {
            Snackbar.Add("请先选择要开具质量证明书的记录", Severity.Warning);
            return;
        }

        _isBuildingDraft = true;
        try
        {
            var request = new CertificateDraftRequest
            {
                SourceType = _sourceType,
                InventoryBatchIds = _sourceType == "Inventory" ? _selectedInventory.Keys.ToList() : new(),
                OutboundIds = _sourceType == "Outbound" ? _selectedOutbound.Keys.ToList() : new()
            };

            var result = await Svc.BuildDraftAsync(request);
            if (!result.Success || result.Data == null)
            {
                Snackbar.Add(result.Message ?? "生成草稿失败", Severity.Error);
                return;
            }

            ApplyDraft(result.Data);
            _inEditor = true;

            // 进入编辑页自动填充一次，此后的修改全部由用户手动控制
            await RunInspectionAutoFillAsync(isInitial: true);
        }
        catch (Exception ex)
        {
            Snackbar.Add($"生成草稿失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isBuildingDraft = false;
        }
    }

    private void ApplyDraft(CertificateDraftDto draft)
    {
        _certIssueDate = DateTime.Today.ToString("yyyy-MM-dd");
        _certOrderNo = draft.OrderNo ?? string.Empty;
        _certWorkOrderNo = draft.WorkOrderNo;
        _certCustomerName = draft.CustomerName;
        _certProductStandard = draft.ProductStandard;
        _certProductName = draft.ProductName;
        _certDeliveryStatus = draft.DeliveryStatus;
        _certDeliveryStateAppendix = draft.DeliveryStateAppendix;
        _certRemark = draft.Remark;
        _subItems = draft.Items.Select(CloneItem).ToList();
    }

    private void BackToSelection()
    {
        _inEditor = false;
        _subItems = new();
        _certWorkOrderNo = null;
    }

    // ========== 生成（自动填充检验数据，可手动二次触发） ==========

    private async Task RunInspectionAutoFillAsync(bool isInitial)
    {
        if (_subItems.Count == 0) return;
        if (!isInitial) _isAutoFilling = true;
        try
        {
            var fillItems = _subItems.Select(s => new AutoFillInspectionItem
            {
                SeqNo = s.SeqNo,
                HeatNo = s.HeatNo,
                ProductionBatchNo = s.ProductionBatchNo
            }).ToList();

            var result = await Svc.AutoFillInspectionDataAsync(fillItems);

            if (result.Success && result.Data != null)
            {
                var fillDict = result.Data.ToDictionary(f => f.SeqNo, f => f);
                foreach (var item in _subItems)
                {
                    if (fillDict.TryGetValue(item.SeqNo, out var filled))
                        CopyInspectionData(filled, item);
                }
                Snackbar.Add(isInitial ? "草稿已生成，检验数据已填充" : "检验数据填充完成", Severity.Success);
            }
            else
            {
                var msg = result.Message ?? "检验数据填充失败";
                Snackbar.Add(isInitial ? $"{msg}（可在编辑区手动修改后点「检验数据填充」重试）" : msg,
                    isInitial ? Severity.Warning : Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"填充失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isAutoFilling = false;
        }
    }

    private static void CopyInspectionData(CertificateItemDto src, CertificateItemDto dst)
    {
        // Chemical (Group 2)
        dst.ChemC = src.ChemC;
        dst.ChemSi = src.ChemSi;
        dst.ChemMn = src.ChemMn;
        dst.ChemP = src.ChemP;
        dst.ChemS = src.ChemS;
        dst.ChemNi = src.ChemNi;
        dst.ChemCr = src.ChemCr;
        dst.ChemMo = src.ChemMo;
        dst.ChemCu = src.ChemCu;
        dst.ChemN = src.ChemN;
        dst.ChemNb = src.ChemNb;
        dst.ChemTi = src.ChemTi;
        dst.ChemFe = src.ChemFe;
        dst.ChemAl = src.ChemAl;
        dst.ChemW = src.ChemW;
        dst.ChemV = src.ChemV;
        dst.ChemPREN = src.ChemPREN;

        // Inspection (Group 3)
        dst.InspPMI = src.InspPMI;
        dst.InspVisual = src.InspVisual;
        dst.InspDimension = src.InspDimension;
        dst.InspEndoscopy = src.InspEndoscopy;
        dst.InspHydro = src.InspHydro;
        dst.InspUnderwaterPneumatic = src.InspUnderwaterPneumatic;
        dst.InspEddyCurrent = src.InspEddyCurrent;
        dst.InspUltrasonic = src.InspUltrasonic;
        dst.InspPortDye = src.InspPortDye;

        // Physical (Group 4)
        dst.TensileStrength_1 = src.TensileStrength_1;
        dst.TensileStrength_2 = src.TensileStrength_2;
        dst.YieldRp02_1 = src.YieldRp02_1;
        dst.YieldRp02_2 = src.YieldRp02_2;
        dst.YieldRp10_1 = src.YieldRp10_1;
        dst.YieldRp10_2 = src.YieldRp10_2;
        dst.Elongation_1 = src.Elongation_1;
        dst.Elongation_2 = src.Elongation_2;
        dst.Hardness_1 = src.Hardness_1;
        dst.Hardness_2 = src.Hardness_2;
        dst.GrainSize_1 = src.GrainSize_1;
        dst.GrainSize_2 = src.GrainSize_2;
        dst.FerriteContent_1 = src.FerriteContent_1;
        dst.FerriteContent_2 = src.FerriteContent_2;
        dst.FlaringResult = src.FlaringResult;
        dst.FlatteningResult = src.FlatteningResult;
        dst.IntergranularResult = src.IntergranularResult;
        dst.PittingResult = src.PittingResult;
    }

    // ========== 子表操作 ==========

    private void RemoveSubItem(CertificateItemDto item)
    {
        _subItems.Remove(item);
        for (int i = 0; i < _subItems.Count; i++)
            _subItems[i].SeqNo = i + 1;
    }

    // ========== 提交保存 ==========

    private async Task SubmitCertificate()
    {
        if (string.IsNullOrWhiteSpace(_certOrderNo))
        {
            Snackbar.Add("订单号不能为空", Severity.Warning);
            return;
        }

        if (!DateTime.TryParseExact(_certIssueDate?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var issueDate))
        {
            Snackbar.Add("签发日期格式不正确（yyyy-MM-dd）", Severity.Warning);
            return;
        }

        if (_subItems.Count == 0)
        {
            Snackbar.Add("子表至少需要一项", Severity.Warning);
            return;
        }

        _isSubmitting = true;
        try
        {
            var request = new CertificateCreateRequest
            {
                OrderNo = _certOrderNo,
                IssueDate = issueDate,
                WorkOrderNo = _certWorkOrderNo,
                CustomerName = _certCustomerName,
                ProductStandard = _certProductStandard,
                ProductName = _certProductName,
                DeliveryStatus = _certDeliveryStatus,
                DeliveryStateAppendix = _certDeliveryStateAppendix,
                Remark = _certRemark,
                Items = _subItems.Select(s => new CertificateItemUpdateDto
                {
                    SeqNo = s.SeqNo,
                    InventoryBatchNo = s.InventoryBatchNo,
                    ProductionBatchNo = s.ProductionBatchNo,
                    HeatNo = s.HeatNo,
                    SteelGrade = s.SteelGrade,
                    Specification = s.Specification,
                    LengthDesc = s.LengthDesc,
                    Quantity = s.Quantity,
                    Meters = s.Meters,
                    Weight = s.Weight,
                    ChemC = s.ChemC,
                    ChemSi = s.ChemSi,
                    ChemMn = s.ChemMn,
                    ChemP = s.ChemP,
                    ChemS = s.ChemS,
                    ChemNi = s.ChemNi,
                    ChemCr = s.ChemCr,
                    ChemMo = s.ChemMo,
                    ChemCu = s.ChemCu,
                    ChemN = s.ChemN,
                    ChemNb = s.ChemNb,
                    ChemTi = s.ChemTi,
                    ChemFe = s.ChemFe,
                    ChemAl = s.ChemAl,
                    ChemW = s.ChemW,
                    ChemV = s.ChemV,
                    ChemPREN = s.ChemPREN,
                    InspPMI = s.InspPMI,
                    InspVisual = s.InspVisual,
                    InspDimension = s.InspDimension,
                    InspEndoscopy = s.InspEndoscopy,
                    InspHydro = s.InspHydro,
                    InspUnderwaterPneumatic = s.InspUnderwaterPneumatic,
                    InspEddyCurrent = s.InspEddyCurrent,
                    InspUltrasonic = s.InspUltrasonic,
                    InspPortDye = s.InspPortDye,
                    TensileStrength_1 = s.TensileStrength_1,
                    TensileStrength_2 = s.TensileStrength_2,
                    YieldRp02_1 = s.YieldRp02_1,
                    YieldRp02_2 = s.YieldRp02_2,
                    YieldRp10_1 = s.YieldRp10_1,
                    YieldRp10_2 = s.YieldRp10_2,
                    Elongation_1 = s.Elongation_1,
                    Elongation_2 = s.Elongation_2,
                    Hardness_1 = s.Hardness_1,
                    Hardness_2 = s.Hardness_2,
                    GrainSize_1 = s.GrainSize_1,
                    GrainSize_2 = s.GrainSize_2,
                    FerriteContent_1 = s.FerriteContent_1,
                    FerriteContent_2 = s.FerriteContent_2,
                    FlaringResult = s.FlaringResult,
                    FlatteningResult = s.FlatteningResult,
                    IntergranularResult = s.IntergranularResult,
                    PittingResult = s.PittingResult
                }).ToList()
            };

            var result = await Svc.CreateAsync(request);

            if (result.Success && result.Data != null)
            {
                Snackbar.Add($"质保书 {result.Data.CertificateNo} 创建成功", Severity.Success);
                Navigation.NavigateTo($"/quality/certificates/{result.Data.Id}");
            }
            else
            {
                Snackbar.Add(result.Message ?? "创建失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add($"提交失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
        finally
        {
            _isSubmitting = false;
        }
    }

    private static CertificateItemDto CloneItem(CertificateItemDto i)
    {
        return new CertificateItemDto
        {
            Id = i.Id,
            SeqNo = i.SeqNo,
            InventoryBatchNo = i.InventoryBatchNo,
            ProductionBatchNo = i.ProductionBatchNo,
            HeatNo = i.HeatNo,
            SteelGrade = i.SteelGrade,
            Specification = i.Specification,
            LengthDesc = i.LengthDesc,
            Quantity = i.Quantity,
            Meters = i.Meters,
            Weight = i.Weight,
            ChemC = i.ChemC,
            ChemSi = i.ChemSi,
            ChemMn = i.ChemMn,
            ChemP = i.ChemP,
            ChemS = i.ChemS,
            ChemNi = i.ChemNi,
            ChemCr = i.ChemCr,
            ChemMo = i.ChemMo,
            ChemCu = i.ChemCu,
            ChemN = i.ChemN,
            ChemNb = i.ChemNb,
            ChemTi = i.ChemTi,
            ChemFe = i.ChemFe,
            ChemAl = i.ChemAl,
            ChemW = i.ChemW,
            ChemV = i.ChemV,
            ChemPREN = i.ChemPREN,
            InspPMI = i.InspPMI,
            InspVisual = i.InspVisual,
            InspDimension = i.InspDimension,
            InspEndoscopy = i.InspEndoscopy,
            InspHydro = i.InspHydro,
            InspUnderwaterPneumatic = i.InspUnderwaterPneumatic,
            InspEddyCurrent = i.InspEddyCurrent,
            InspUltrasonic = i.InspUltrasonic,
            InspPortDye = i.InspPortDye,
            TensileStrength_1 = i.TensileStrength_1,
            TensileStrength_2 = i.TensileStrength_2,
            YieldRp02_1 = i.YieldRp02_1,
            YieldRp02_2 = i.YieldRp02_2,
            YieldRp10_1 = i.YieldRp10_1,
            YieldRp10_2 = i.YieldRp10_2,
            Elongation_1 = i.Elongation_1,
            Elongation_2 = i.Elongation_2,
            Hardness_1 = i.Hardness_1,
            Hardness_2 = i.Hardness_2,
            GrainSize_1 = i.GrainSize_1,
            GrainSize_2 = i.GrainSize_2,
            FerriteContent_1 = i.FerriteContent_1,
            FerriteContent_2 = i.FerriteContent_2,
            FlaringResult = i.FlaringResult,
            FlatteningResult = i.FlatteningResult,
            IntergranularResult = i.IntergranularResult,
            PittingResult = i.PittingResult
        };
    }

    // ========== Step 3~4：证书内容表列显示 ==========

    private const string ContentBasicColumnPrefsKey = "certificate_create_basic";
    private const string ContentInventoryColumnPrefsKey = "certificate_create_inventory";
    private const string ContentChemColumnPrefsKey = "certificate_create_chem";
    private const string ContentInspectionColumnPrefsKey = "certificate_create_inspection";
    private const string ContentPhysicalColumnPrefsKey = "certificate_create_physical";

    private List<ColumnDef> _cBasicColumns = new();
    private List<ColumnDef> _cInvColumns = new();
    private List<ColumnDef> _cChemColumns = new();
    private List<ColumnDef> _cInspColumns = new();
    private List<ColumnDef> _cPhysColumns = new();

    private List<ColumnDef> _cBasicVisibleColumns => _cBasicColumns.Where(c => c.Visible).ToList();
    private List<ColumnDef> _cInvVisibleColumns => _cInvColumns.Where(c => c.Visible).ToList();
    private List<ColumnDef> _cChemVisibleColumns => _cChemColumns.Where(c => c.Visible).ToList();
    private List<ColumnDef> _cInspVisibleColumns => _cInspColumns.Where(c => c.Visible).ToList();
    private List<ColumnDef> _cPhysVisibleColumns => _cPhysColumns.Where(c => c.Visible).ToList();

    private static List<ColumnDef> GetAllContentBasicColumnDefs() => new()
    {
        new() { Key = "OrderNo",              Width = "60", Label = "订单号" },
        new() { Key = "WorkOrderNo",          Width = "60", Label = "工单号" },
        new() { Key = "CustomerName",         Width = "60", Label = "客户名称" },
        new() { Key = "ProductStandard",      Width = "60", Label = "产品标准" },
        new() { Key = "ProductName",          Width = "60", Label = "产品名称" },
        new() { Key = "DeliveryStatus",       Width = "60", Label = "交货状态" },
        new() { Key = "DeliveryStateAppendix",Width = "60", Label = "交态附录" },
    };

    private static List<ColumnDef> GetAllContentInventoryColumnDefs() => new()
    {
        new() { Key = "InventoryBatchNo",  Width = "60", Label = "入库号" },
        new() { Key = "ProductionBatchNo", Width = "60", Label = "生产批号" },
        new() { Key = "HeatNo",            Width = "60", Label = "炉号" },
        new() { Key = "SteelGrade",        Width = "60", Label = "牌号" },
        new() { Key = "Specification",     Width = "60", Label = "规格" },
        new() { Key = "LengthDesc",        Width = "60", Label = "长度" },
        new() { Key = "Quantity",          Width = "60", Label = "支数", FilterType = "number" },
        new() { Key = "Meters",            Width = "60", Label = "米数", FilterType = "number" },
        new() { Key = "Weight",            Width = "60", Label = "重量", FilterType = "number" },
    };

    private static List<ColumnDef> GetAllContentChemColumnDefs() => new()
    {
        new() { Key = "ChemC",    Width = "60", Label = "C",    FilterType = "number" },
        new() { Key = "ChemSi",   Width = "60", Label = "Si",   FilterType = "number" },
        new() { Key = "ChemMn",   Width = "60", Label = "Mn",   FilterType = "number" },
        new() { Key = "ChemP",    Width = "60", Label = "P",    FilterType = "number" },
        new() { Key = "ChemS",    Width = "60", Label = "S",    FilterType = "number" },
        new() { Key = "ChemNi",   Width = "60", Label = "Ni",   FilterType = "number" },
        new() { Key = "ChemCr",   Width = "60", Label = "Cr",   FilterType = "number" },
        new() { Key = "ChemMo",   Width = "60", Label = "Mo",   FilterType = "number" },
        new() { Key = "ChemCu",   Width = "60", Label = "Cu",   FilterType = "number" },
        new() { Key = "ChemN",    Width = "60", Label = "N",    FilterType = "number" },
        new() { Key = "ChemNb",   Width = "60", Label = "Nb",   FilterType = "number" },
        new() { Key = "ChemTi",   Width = "60", Label = "Ti",   FilterType = "number" },
        new() { Key = "ChemFe",   Width = "60", Label = "Fe",   FilterType = "number" },
        new() { Key = "ChemAl",   Width = "60", Label = "Al",   FilterType = "number" },
        new() { Key = "ChemW",    Width = "60", Label = "W",    FilterType = "number" },
        new() { Key = "ChemV",    Width = "60", Label = "V",    FilterType = "number" },
        new() { Key = "ChemPREN", Width = "60", Label = "PREN", FilterType = "number" },
    };

    private static List<ColumnDef> GetAllContentInspectionColumnDefs() => new()
    {
        new() { Key = "InspPMI",                 Width = "60", Label = "PMI" },
        new() { Key = "InspVisual",              Width = "60", Label = "表检" },
        new() { Key = "InspDimension",           Width = "60", Label = "尺寸" },
        new() { Key = "InspEndoscopy",           Width = "60", Label = "内窥" },
        new() { Key = "InspHydro",               Width = "60", Label = "水压" },
        new() { Key = "InspUnderwaterPneumatic", Width = "60", Label = "水下气压" },
        new() { Key = "InspEddyCurrent",         Width = "60", Label = "涡流" },
        new() { Key = "InspUltrasonic",          Width = "60", Label = "超声波" },
        new() { Key = "InspPortDye",             Width = "60", Label = "渗透" },
    };

    private static List<ColumnDef> GetAllContentPhysicalColumnDefs() => new()
    {
        new() { Key = "TensileStrength_1",  Width = "60", Label = "抗拉强度₁", FilterType = "number" },
        new() { Key = "TensileStrength_2",  Width = "60", Label = "抗拉强度₂", FilterType = "number" },
        new() { Key = "YieldRp02_1",        Width = "60", Label = "屈服Rp0.2₁", FilterType = "number" },
        new() { Key = "YieldRp02_2",        Width = "60", Label = "屈服Rp0.2₂", FilterType = "number" },
        new() { Key = "YieldRp10_1",        Width = "60", Label = "屈服Rp1.0₁", FilterType = "number" },
        new() { Key = "YieldRp10_2",        Width = "60", Label = "屈服Rp1.0₂", FilterType = "number" },
        new() { Key = "Elongation_1",       Width = "60", Label = "伸长率₁", FilterType = "number" },
        new() { Key = "Elongation_2",       Width = "60", Label = "伸长率₂", FilterType = "number" },
        new() { Key = "Hardness_1",         Width = "60", Label = "硬度₁", FilterType = "number" },
        new() { Key = "Hardness_2",         Width = "60", Label = "硬度₂", FilterType = "number" },
        new() { Key = "GrainSize_1",        Width = "60", Label = "晶粒度₁", FilterType = "number" },
        new() { Key = "GrainSize_2",        Width = "60", Label = "晶粒度₂", FilterType = "number" },
        new() { Key = "FerriteContent_1",   Width = "60", Label = "铁素体₁", FilterType = "number" },
        new() { Key = "FerriteContent_2",   Width = "60", Label = "铁素体₂", FilterType = "number" },
        new() { Key = "FlaringResult",      Width = "60", Label = "扩口" },
        new() { Key = "FlatteningResult",   Width = "60", Label = "压扁" },
        new() { Key = "IntergranularResult",Width = "60", Label = "晶间腐蚀" },
        new() { Key = "PittingResult",      Width = "60", Label = "点蚀" },
    };

    private async Task LoadContentColumnsAsync()
    {
        _cBasicColumns = await LoadContentColumnsWithPrefsAsync(ContentBasicColumnPrefsKey, GetAllContentBasicColumnDefs());
        _cInvColumns = await LoadContentColumnsWithPrefsAsync(ContentInventoryColumnPrefsKey, GetAllContentInventoryColumnDefs());
        _cChemColumns = await LoadContentColumnsWithPrefsAsync(ContentChemColumnPrefsKey, GetAllContentChemColumnDefs());
        _cInspColumns = await LoadContentColumnsWithPrefsAsync(ContentInspectionColumnPrefsKey, GetAllContentInspectionColumnDefs());
        _cPhysColumns = await LoadContentColumnsWithPrefsAsync(ContentPhysicalColumnPrefsKey, GetAllContentPhysicalColumnDefs());
    }

    private async Task<List<ColumnDef>> LoadContentColumnsWithPrefsAsync(string key, List<ColumnDef> cols)
    {
        try
        {
            var saved = await ColumnPrefs.LoadAsync(key, null);
            if (saved.Count > 0)
            {
                foreach (var s in saved)
                {
                    var match = cols.FirstOrDefault(c => c.Key == s.Key);
                    if (match != null) { match.Visible = s.Visible; match.UserWidth = s.UserWidth; }
                }
                var reordered = new List<ColumnDef>();
                foreach (var s in saved)
                {
                    var match = cols.FirstOrDefault(c => c.Key == s.Key);
                    if (match != null && !reordered.Contains(match)) reordered.Add(match);
                }
                foreach (var c in cols)
                {
                    if (!reordered.Contains(c)) reordered.Add(c);
                }
                cols = reordered;
            }
        }
        catch { }
        return cols;
    }

    private async Task OnContentColumnToggle(ColumnDef col) => await SaveContentColumnsContainingAsync(col);
    private async Task MoveContentColumnUp(ColumnDef col) => await SaveContentColumnsContainingAsync(col);
    private async Task MoveContentColumnDown(ColumnDef col) => await SaveContentColumnsContainingAsync(col);

    private async Task SaveContentColumnsContainingAsync(ColumnDef col)
    {
        if (_cBasicColumns.Contains(col))
            await ColumnPrefs.SaveAsync(ContentBasicColumnPrefsKey, null, _cBasicColumns);
        else if (_cInvColumns.Contains(col))
            await ColumnPrefs.SaveAsync(ContentInventoryColumnPrefsKey, null, _cInvColumns);
        else if (_cChemColumns.Contains(col))
            await ColumnPrefs.SaveAsync(ContentChemColumnPrefsKey, null, _cChemColumns);
        else if (_cInspColumns.Contains(col))
            await ColumnPrefs.SaveAsync(ContentInspectionColumnPrefsKey, null, _cInspColumns);
        else if (_cPhysColumns.Contains(col))
            await ColumnPrefs.SaveAsync(ContentPhysicalColumnPrefsKey, null, _cPhysColumns);
    }

    private async Task ResetContentBasicColumns()
    {
        var defaults = GetAllContentBasicColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _cBasicColumns);
        _cBasicColumns = defaults;
        await ColumnPrefs.SaveAsync(ContentBasicColumnPrefsKey, null, _cBasicColumns);
    }

    private async Task ResetContentInventoryColumns()
    {
        var defaults = GetAllContentInventoryColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _cInvColumns);
        _cInvColumns = defaults;
        await ColumnPrefs.SaveAsync(ContentInventoryColumnPrefsKey, null, _cInvColumns);
    }

    private async Task ResetContentChemColumns()
    {
        var defaults = GetAllContentChemColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _cChemColumns);
        _cChemColumns = defaults;
        await ColumnPrefs.SaveAsync(ContentChemColumnPrefsKey, null, _cChemColumns);
    }

    private async Task ResetContentInspectionColumns()
    {
        var defaults = GetAllContentInspectionColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _cInspColumns);
        _cInspColumns = defaults;
        await ColumnPrefs.SaveAsync(ContentInspectionColumnPrefsKey, null, _cInspColumns);
    }

    private async Task ResetContentPhysicalColumns()
    {
        var defaults = GetAllContentPhysicalColumnDefs();
        ColumnPrefsService.ResetPreservingUserWidths(defaults, _cPhysColumns);
        _cPhysColumns = defaults;
        await ColumnPrefs.SaveAsync(ContentPhysicalColumnPrefsKey, null, _cPhysColumns);
    }

    private void GoBack() => Navigation.NavigateTo("/quality/certificates");
}
