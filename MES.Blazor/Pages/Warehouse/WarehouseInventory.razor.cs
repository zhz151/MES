using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Models;
using MES.Blazor.Shared;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Rendering;
using MES.Core.Helpers;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Warehouse;

public partial class WarehouseInventory
{
    [Parameter]
    public string? Code { get; set; }

    private MudTable<InventoryBatchDto>? table;
    private List<InventoryBatchDto> _pageItems = new();
    private int _totalCount;
    private int _currentPage = 1;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private bool _isArrowNavSetup;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    private string _lastResolvedWarehouseCode = string.Empty;
    private List<WarehouseDto> warehouses = new();
    private List<NotificationDto>? _warehouseWorkOrderChangedNotices;

    // 当前仓库信息
    private string warehouseCode = string.Empty;
    private string warehouseName = string.Empty;
    private int warehouseId;

    // 出库模式
    private bool _outboundMode;

    // 关键字搜索
    private string _searchKeyword = string.Empty;

    // 日期搜索
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;

    // 排序状态
    private string sortColumn = "InboundDate";
    private bool sortDescending = true;

    // B33 分页汇总
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "InitialQuantity", "InitialWeight", "Meters", "RemainingMeters", "RemainingQuantity", "RemainingWeight"
    };

    // ========== ExcelFilter 状态 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // 列定义
    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    // ========== 数值列（数据格居中） ==========
    private static readonly HashSet<string> _centerColumnKeys = new(StringComparer.Ordinal)
    {
        "MinLength", "MaxLength",
        "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
        "RemainingMeters", "RemainingQuantity", "RemainingWeight"
    };
    private static bool IsNumericColumn(ColumnDef col) => _centerColumnKeys.Contains(col.Key);

    // 多选
    private HashSet<InventoryBatchDto> _selectedItems = new();

    // ========== 附加生产批号内联编辑（仅成品库 FG，需仓库编辑权限） ==========
    private bool _canEditAdditional;
    private int? _editingAdditionalRowId;
    private string? _additionalEditText;
    private bool _savingAdditional;

    // ========== 列定义（统一模板：与新建入库 / 入库历史同一套 40 列 7 分组） ==========

    private static List<ColumnDef> GetAllColumnDefs() => WarehouseBatchColumnTemplate.Build(isCreatePage: false);

    private static void ApplyWarehouseDefaults(List<ColumnDef> cols, string whCode)
        => WarehouseBatchColumnTemplate.ApplyInventory(cols, whCode);

    // ========== 单元格渲染 ==========

    private RenderFragment RenderCell(InventoryBatchDto item, ColumnDef col) => builder =>
    {
        switch (col.Key)
        {
            case "InventoryBatchNo":
                if (!string.IsNullOrEmpty(item.InventoryBatchNo))
                    builder.AddContent(0, item.InventoryBatchNo);
                break;
            case "MaterialForm":
                builder.AddContent(0, item.MaterialFormDisplay);
                break;
            case "QualityStatus":
                builder.AddContent(0, item.QualityStatusDisplay);
                break;
            case "OrderMatch":
                builder.AddContent(0, item.OrderMatchDisplay);
                break;
            case "InboundSource":
                builder.AddContent(0, DisplayHelper.GetInboundSourceText(item.InboundSource));
                break;
            case "SourceName":
                builder.AddContent(0, TruncateSourceName(item.SourceName));
                break;
            case "SourceRemark":
                if (!string.IsNullOrEmpty(item.SourceRemark))
                    builder.AddContent(0, item.SourceRemark);
                break;
            case "ProductionType":
                if (!string.IsNullOrEmpty(item.ProductionType))
                    builder.AddContent(0, DisplayHelper.GetProductionTypeText(item.ProductionType));
                break;
            case "InboundDate":
                builder.AddContent(0, item.InboundDate.ToString("yyyy-MM-dd"));
                break;
            case "HeatNo":
                builder.AddContent(0, item.HeatNo);
                break;
            case "PlantGrade":
                builder.AddContent(0, item.PlantGrade);
                break;
            case "StandardGrade":
                builder.AddContent(0, item.StandardGrade);
                break;
            case "Specification":
                builder.AddContent(0, item.Specification);
                break;
            case "LengthStatus":
                builder.AddContent(0, DisplayHelper.GetLengthStatusText(item.LengthStatus?.ToString()));
                break;
            case "MinLength":
                if (item.MinLength.HasValue)
                    builder.AddContent(0, item.MinLength.Value.ToString("G29"));
                break;
            case "MaxLength":
                if (item.MaxLength.HasValue)
                    builder.AddContent(0, item.MaxLength.Value.ToString("G29"));
                break;
            case "InitialQuantity":
                builder.AddContent(0, item.InitialQuantity);
                break;
            case "InitialWeight":
                builder.AddContent(0, ((int)item.InitialWeight).ToString());
                break;
            case "Meters":
                if (item.Meters.HasValue)
                    builder.AddContent(0, ((int)item.Meters.Value).ToString());
                break;
            case "RemainingMeters":
                if (item.RemainingMeters.HasValue)
                    builder.AddContent(0, ((int)item.RemainingMeters.Value).ToString());
                break;
            case "RemainingQuantity":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", item.RemainingQuantity > 0 ? Color.Success : Color.Default);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.RemainingQuantity)));
                builder.CloseComponent();
                break;
            case "RemainingWeight":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", item.RemainingWeight > 0 ? Color.Success : Color.Default);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, ((int)item.RemainingWeight).ToString())));
                builder.CloseComponent();
                break;
            case "UnitWeight":
                if (item.UnitWeight.HasValue)
                    builder.AddContent(0, item.UnitWeight.Value.ToString("G29"));
                break;
            case "ActualSpecification":
                builder.AddContent(0, item.ActualSpecification);
                break;
            case "ManufacturingStatus":
                builder.AddContent(0, item.ManufacturingStatusDisplay);
                break;
            case "ManufacturingStatusAppendix":
                if (!string.IsNullOrEmpty(item.ManufacturingStatusAppendix))
                    builder.AddContent(0, item.ManufacturingStatusAppendix);
                break;
            case "LocationArea":
                builder.AddContent(0, TruncateSourceName(item.LocationArea));
                break;
            case "LocationRack":
                builder.AddContent(0, item.LocationRack);
                break;
            case "Remark":
                builder.AddContent(0, item.Remark);
                break;
            case "ProductionBatchNo":
                builder.AddContent(0, item.ProductionBatchNo);
                break;
            case "PackagingNo":
                builder.AddContent(0, item.PackagingNo);
                break;
            case "SourceOrderSequence":
                if (item.SourceOrderSequence.HasValue)
                    builder.AddContent(0, item.SourceOrderSequence.Value);
                break;
            case "CreatedBy":
                builder.AddContent(0, item.CreatedBy);
                break;
            case "CreatedTime":
                builder.AddContent(0, item.CreatedTime.ToString("yyyy-MM-dd HH:mm"));
                break;
            case "UpdatedBy":
                builder.AddContent(0, item.UpdatedBy);
                break;
            case "UpdatedTime":
                builder.AddContent(0, item.UpdatedTime.ToString("yyyy-MM-dd HH:mm"));
                break;
            case "AdditionalBatchEntries":
                RenderAdditionalBatchEntriesCell(builder, item);
                break;
            case "WorkOrderNo":
                builder.AddContent(0, item.WorkOrderNo);
                break;
            case "SourceWorkOrderNo":
                builder.AddContent(0, item.SourceWorkOrderNo);
                break;
            case "SalesOrderNo":
                builder.AddContent(0, item.SalesOrderNo);
                break;
            case "OrderItemIds":
                builder.AddContent(0, item.OrderItemIds);
                break;
            case "SourceOrderNo":
                if (!string.IsNullOrEmpty(item.SourceOrderNo))
                    builder.AddContent(0, item.SourceOrderNo);
                break;
        }
    };

    // ========== 来料单位截断 ==========
    private static string TruncateSourceName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        return name.Length > 4 ? name[..4] + "\u2026" : name;
    }

    // ========== 服务端数据加载 ==========

    private async Task<TableData<InventoryBatchDto>> LoadDataFromServer(TableState state)
    {
        try
        {
            _pageSize = state.PageSize;
            var version = ++_loadVersion;
            var sortBy = _allColumns.FirstOrDefault(c => c.Key == sortColumn)?.SortKey ?? "InboundDate";
            var filtersJson = SerializeFilters();

            // 恢复持久化的页码（MudTable 初始化时始终传 page=0）
            if (_isFirstLoad)
            {
                state.Page = _restoredPageIndex;
            }

            if (_resetToFirstPage)
            {
                state.Page = 0;
                _resetToFirstPage = false;
            }

            var query = new InventoryQueryParams
            {
                PageIndex = state.Page + 1,
                PageSize = state.PageSize,
                SortBy = sortBy,
                IsDescending = sortDescending,
                Keyword = string.IsNullOrWhiteSpace(_searchKeyword) ? null : _searchKeyword,
                WarehouseId = warehouseId,
                OnlyWithStock = true,
                InboundDateFrom = DateTime.TryParse(_dateFrom, out var df) ? df : null,
                InboundDateTo = DateTime.TryParse(_dateTo, out var dt) ? dt : null,
            };

            var result = await InventoryService.GetPagedAsync(query, filtersJson);

            // 竞态保护：丢弃过期请求结果（搜索/筛选并发时旧请求晚返回不得覆盖新结果）
            if (version != _loadVersion)
                return new TableData<InventoryBatchDto> { Items = _pageItems, TotalItems = _totalCount };

            if (result.Success && result.Data != null)
            {
                _pageItems = result.Data.Items;
                _totalCount = result.Data.TotalCount;
                _currentPage = state.Page + 1;

                // 如果持久化的页码超出实际数据页，回退到第1页
                if (_isFirstLoad && _pageItems.Count == 0 && _totalCount > 0 && _restoredPageIndex > 0)
                {
                    _restoredPageIndex = 0;
                    _currentPage = 1;
                    state.Page = 0;
                    query.PageIndex = 1;
                    var retryResult = await InventoryService.GetPagedAsync(query, filtersJson);
                    if (retryResult.Success && retryResult.Data != null)
                    {
                        _pageItems = retryResult.Data.Items;
                        _totalCount = retryResult.Data.TotalCount;
                    }
                }

                _isFirstLoad = false;
                ComputePageSums();

                _selectedItems.RemoveWhere(i => !_pageItems.Any(x => x.Id == i.Id));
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
            _pageSums.Clear();
        }

        return new TableData<InventoryBatchDto>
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
            var result = await InventoryService.GetInventoryFilterContextsAsync();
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
                Display = v,
                Count = 0
            }).ToList();
        }

        // InboundSource 列显示中文
        if (_filterContextOptions.TryGetValue("InboundSource", out var sourceOptions))
        {
            foreach (var opt in sourceOptions)
            {
                opt.Display = DisplayHelper.GetInboundSourceText(opt.Value);
            }
        }

        // LengthStatus 列显示中文并过滤非法值
        if (_filterContextOptions.TryGetValue("LengthStatus", out var lengthOptions))
        {
            lengthOptions.RemoveAll(opt => !Enum.TryParse<LengthStatus>(opt.Value, out _));
            foreach (var opt in lengthOptions)
            {
                opt.Display = DisplayHelper.GetLengthStatusText(opt.Value);
            }
        }

        // ManufacturingStatus 列显示中文并过滤非法值
        if (_filterContextOptions.TryGetValue("ManufacturingStatus", out var surfaceOptions))
        {
            surfaceOptions.RemoveAll(opt => !Enum.TryParse<DeliveryState>(opt.Value, out _));
            foreach (var opt in surfaceOptions)
            {
                opt.Display = DisplayHelper.GetDeliveryStateText(opt.Value);
            }
        }

        // 物料形态 / 质量等级 筛选选项中文显示并过滤非法值
        if (_filterContextOptions.TryGetValue("MaterialForm", out var formOptions))
        {
            formOptions.RemoveAll(opt => !Enum.TryParse<MaterialForm>(opt.Value, out _));
            foreach (var opt in formOptions)
                opt.Display = EnumHelper.GetDisplayName(Enum.Parse<MaterialForm>(opt.Value));
        }

        if (_filterContextOptions.TryGetValue("QualityStatus", out var qualityOptions))
        {
            qualityOptions.RemoveAll(opt => !Enum.TryParse<QualityStatus>(opt.Value, out _));
            foreach (var opt in qualityOptions)
                opt.Display = EnumHelper.GetDisplayName(Enum.Parse<QualityStatus>(opt.Value));
        }

        // 入库来源：字典中文（配置表优先，兜底 InboundSourceKeys）
        if (_filterContextOptions.TryGetValue("InboundSource", out var inboundSourceOptions))
        {
            foreach (var opt in inboundSourceOptions)
                opt.Display = DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, opt.Value) ?? opt.Value;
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

        // 三维筛选选项按仓库白名单裁剪（6 库各有允许维度；未知仓库不裁剪）。
        // 须置于上方「补充枚举列」之后，否则该块用 EnumOptions 全量填充会覆盖裁剪结果。
        if (!string.IsNullOrEmpty(warehouseCode)
            && WarehouseMaterialDimensions.WarehouseAllowedDimensions.TryGetValue(warehouseCode, out var dimRule))
        {
            if (dimRule.Forms != null && _filterContextOptions.TryGetValue("MaterialForm", out var formOpts))
            {
                formOpts.RemoveAll(opt => !Enum.TryParse<MaterialForm>(opt.Value, out var f) || !dimRule.Forms.Contains(f));
            }
            if (dimRule.Qualities != null && _filterContextOptions.TryGetValue("QualityStatus", out var qualityOpts))
            {
                qualityOpts.RemoveAll(opt => !Enum.TryParse<QualityStatus>(opt.Value, out var q) || !dimRule.Qualities.Contains(q));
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

    // ========== B23 分组列标题栏 ==========

    private int _totalTableWidth =>
        40 + _visibleColumns.Sum(c => GetColWidth(c.Key));

    private List<GroupHeaderInfo> _groupHeaders => GetGroupHeaders();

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
        int? lastKey = null; int totalWidth = 0;
        var groupKey = 0; var groupName = ""; var count = 0;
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
                totalWidth = 0; count = 0;
            }
            groupKey = gk; groupName = col.GroupName ?? "";
            totalWidth += GetColWidth(col.Key);
            count++; lastKey = gk;
        }
        if (count > 0)
            result.Add(new GroupHeaderInfo
            {
                GroupKey = groupKey,
                GroupName = groupName,
                TotalWidth = totalWidth,
                ColumnCount = count,
                CssClass = GetHeaderGroupCss(groupKey, true)
            });
        return result;
    }

    private static string GetHeaderGroupCss(int? groupKey, bool isGroupStart)
    {
        var cls = groupKey switch { 1 => "col-g1", 2 => "col-g2", 3 => "col-g3", 4 => "col-g4", 5 => "col-g5", 6 => "col-g6", 7 => "col-g7", _ => "" };
        if (isGroupStart && groupKey > 1) cls += " col-group-start";
        return cls;
    }

    private static string GetCellGroupCss(int? groupKey, bool isGroupStart)
    {
        var cls = groupKey switch { 1 => "col-g1-cell", 2 => "col-g2-cell", 3 => "col-g3-cell", 4 => "col-g4-cell", 5 => "col-g5-cell", 6 => "col-g6-cell", 7 => "col-g7-cell", _ => "" };
        if (isGroupStart && groupKey > 1) cls += " col-group-start-cell";
        return cls;
    }

    /// <summary>
    /// 附加生产批号展示文本：把持久化串 <c>,批号:支数,</c> 还原为「批号:支数，批号:支数」
    /// （支数为空时只显示批号）。只读展示，不参与排序/筛选。
    /// </summary>
    private static string FormatAdditionalBatchEntries(string? raw)
    {
        var entries = BatchEntryHelper.Parse(raw);
        if (entries.Count == 0) return string.Empty;
        return string.Join("，", entries.Select(e =>
            e.Quantity.HasValue ? $"{e.ProductionBatchNo}:{e.Quantity.Value}" : e.ProductionBatchNo));
    }

    /// <summary>
    /// 「附加生产批号」单元格：阅读态显示「批号:支数，批号:支数」并附编辑图标（有权限时）；
    /// 编辑态显示行内输入框 + 保存/取消图标（禁止弹窗编辑表格）。
    /// </summary>
    private void RenderAdditionalBatchEntriesCell(RenderTreeBuilder builder, InventoryBatchDto item)
    {
        if (_editingAdditionalRowId == item.Id)
        {
            builder.OpenComponent<MudTextField<string>>(0);
            builder.AddAttribute(1, "Value", _additionalEditText);
            builder.AddAttribute(2, "ValueChanged", EventCallback.Factory.Create<string>(this, OnAdditionalEditTextChanged));
            builder.AddAttribute(3, "Variant", Variant.Outlined);
            builder.AddAttribute(4, "Margin", Margin.Dense);
            builder.AddAttribute(5, "Dense", true);
            builder.AddAttribute(6, "Style", "width:190px");
            builder.AddAttribute(7, "Placeholder", "批号:支数，批号:支数");
            // 即时回写：点击保存/取消前先确保输入已同步到 _additionalEditText，避免保存到旧值
            builder.AddAttribute(8, "Immediate", true);
            builder.CloseComponent();

            builder.OpenComponent<MudIconButton>(9);
            builder.AddAttribute(10, "Icon", Icons.Material.Filled.Check);
            builder.AddAttribute(11, "Size", Size.Small);
            builder.AddAttribute(12, "Color", Color.Success);
            builder.AddAttribute(13, "Disabled", _savingAdditional);
            builder.AddAttribute(14, "OnClick", EventCallback.Factory.Create<MouseEventArgs>(this, () => SaveAdditionalEntriesAsync(item)));
            builder.CloseComponent();

            builder.OpenComponent<MudIconButton>(15);
            builder.AddAttribute(16, "Icon", Icons.Material.Filled.Close);
            builder.AddAttribute(17, "Size", Size.Small);
            builder.AddAttribute(18, "Disabled", _savingAdditional);
            builder.AddAttribute(19, "OnClick", EventCallback.Factory.Create<MouseEventArgs>(this, CancelAdditionalEdit));
            builder.CloseComponent();
            return;
        }

        builder.AddContent(0, FormatAdditionalBatchEntries(item.AdditionalBatchEntries));

        if (_canEditAdditional)
        {
            builder.OpenComponent<MudIconButton>(1);
            builder.AddAttribute(2, "Icon", Icons.Material.Filled.Edit);
            builder.AddAttribute(3, "Size", Size.Small);
            builder.AddAttribute(4, "Class", "ml-1");
            builder.AddAttribute(5, "OnClick", EventCallback.Factory.Create<MouseEventArgs>(this, () => StartAdditionalEdit(item)));
            builder.CloseComponent();
        }
    }

    private void OnAdditionalEditTextChanged(string? value) => _additionalEditText = value;

    private void StartAdditionalEdit(InventoryBatchDto item)
    {
        _editingAdditionalRowId = item.Id;
        _additionalEditText = FormatAdditionalBatchEntries(item.AdditionalBatchEntries);
    }

    private void CancelAdditionalEdit()
    {
        _editingAdditionalRowId = null;
        _additionalEditText = null;
    }

    /// <summary>
    /// 保存附加生产批号：前端先按与后端同一套 helper 预校验（格式 + 语义），再走入库批次更新接口。
    /// 后端保存后会按「旧 ∪ 新」批号重判生产批次完成状态，故保存成功后重载列表。
    /// </summary>
    private async Task SaveAdditionalEntriesAsync(InventoryBatchDto item)
    {
        if (_savingAdditional) return;

        var text = _additionalEditText ?? string.Empty;
        if (text.Length > 0)
        {
            var formatErrors = BatchEntryHelper.ValidateFormat(text);
            if (formatErrors.Count > 0)
            {
                Snackbar.Add(string.Join("；", formatErrors), Severity.Warning);
                return;
            }

            var entryErrors = BatchEntryHelper.Validate(
                BatchEntryHelper.Parse(text), item.ProductionBatchNo, item.InitialQuantity);
            if (entryErrors.Count > 0)
            {
                Snackbar.Add(string.Join("；", entryErrors), Severity.Warning);
                return;
            }
        }

        _savingAdditional = true;
        try
        {
            var result = await InventoryService.UpdateInventoryBatchAsync(item.Id,
                new UpdateInventoryBatchRequest { AdditionalBatchEntries = text });
            if (result.Success)
            {
                Snackbar.Add("附加生产批号已保存", Severity.Success);
                CancelAdditionalEdit();
                if (table != null) await table.ReloadServerData();
            }
            else
            {
                Snackbar.Add(result.Message ?? "保存失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add(ErrorMessageHelper.ToChinese(ex), Severity.Error);
        }
        finally
        {
            _savingAdditional = false;
            StateHasChanged();
        }
    }

    private static int GetColWidth(string key) => WarehouseBatchColumnTemplate.Width(key);


    private async Task ToggleSort(string sortKey)
    {
        // 无排序键的列（成品归属 / 标准牌号 / 附加生产批号等）后端无对应分支，
        // 放行会静默按 CreatedTime 排序而表头仍显示箭头 —— 直接不响应
        if (_allColumns.FirstOrDefault(c => c.Key == sortKey)?.SortKey == null)
            return;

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
        _selectedItems.Clear();
        await SavePageStateAsync();
        if (table != null) await table.ReloadServerData();
    }

    // ========== 日期搜索 ==========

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

    // ========== 列管理 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    private async Task SaveColumnPrefs()
    {
        await ColumnPrefs.SaveAsync(WarehouseBatchColumnTemplate.InventoryPrefsKey, warehouseCode, _allColumns);
    }

    /// <summary>重置列显示：恢复当前仓库的默认显隐与模板列序</summary>
    private async Task ResetColumnDisplay()
    {
        _allColumns = GetAllColumnDefs();
        ApplyWarehouseDefaults(_allColumns, warehouseCode);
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

    // ========== 初始化 ==========

    private bool _initialized;

    protected override async Task OnInitializedAsync()
    {
        var result = await WarehouseService.GetAllAsync(true);
        if (result.Success && result.Data != null)
            warehouses = result.Data;

        // 附加生产批号行内编辑：需仓库编辑权限（策略串逗号分隔，不能整体传给 IsInRole）
        var user = (await AuthProvider.GetAuthenticationStateAsync()).User;
        _canEditAdditional = Roles.Policies.WarehouseEdit
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Any(user.IsInRole);

        if (!string.IsNullOrEmpty(Code))
        {
            await ResolveWarehouse();

            // 恢复排序/筛选状态
            var savedState = await PageState.LoadAsync("warehouseinventory");
            if (savedState != null)
            {
                sortColumn = savedState.SortBy ?? "InboundDate";
                sortDescending = savedState.IsDescending;
                _searchKeyword = savedState.Keyword ?? string.Empty;
                _restoredPageIndex = savedState.PageIndex;
                if (savedState.Extras?.ContainsKey("dateFrom") == true)
                    _dateFrom = savedState.Extras["dateFrom"] ?? string.Empty;
                if (savedState.Extras?.ContainsKey("dateTo") == true)
                    _dateTo = savedState.Extras["dateTo"] ?? string.Empty;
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

            // 注意：筛选上下文已在 ResolveWarehouse() 中加载
            await CheckWorkOrderChangedNotificationsAsync();
            _initialized = true;
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // 分组标题栏宽度同步
        try
        {
            await JS.InvokeVoidAsync("initGroupHeaders", "#warehouse-inventory-table-wrapper");
        }
        catch { }

        // 方向键导航
        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#warehouse-inventory-table-wrapper"))
                _isArrowNavSetup = false;
        }

        // 首次初始化完成后，table 引用已建立，重新加载数据确保 warehouseId 已正确设置
        if (_initialized && table != null)
        {
            _initialized = false;
            await table.ReloadServerData();
        }
    }

    protected override async Task OnParametersSetAsync()
    {
        if (!string.IsNullOrEmpty(Code))
        {
            var prevCode = warehouseCode;
            await ResolveWarehouse();
            // 仅在仓库代码实际变更时重新加载数据
            if (!string.Equals(prevCode, warehouseCode, StringComparison.OrdinalIgnoreCase))
            {
                if (table != null) await table.ReloadServerData();
            }
        }
    }

    private async Task ResolveWarehouse()
    {
        var newCode = Code?.ToUpperInvariant() ?? "";
        warehouseCode = newCode;

        // 切换仓库时清空该仓库的筛选状态（首次加载不清空，由 OnInitializedAsync 恢复持久化状态）
        if (!string.IsNullOrEmpty(_lastResolvedWarehouseCode) &&
            !string.Equals(_lastResolvedWarehouseCode, newCode, StringComparison.OrdinalIgnoreCase))
        {
            _searchKeyword = string.Empty;
            _columnFilters.Clear();
        }
        _lastResolvedWarehouseCode = newCode;
        _outboundMode = false;
        _selectedItems.Clear();

        var wh = warehouses.FirstOrDefault(w => w.Code.Equals(warehouseCode, StringComparison.OrdinalIgnoreCase));
        if (wh != null)
        {
            warehouseId = wh.Id;
            warehouseName = wh.Name;
        }
        else
        {
            warehouseName = warehouseCode;
        }

        // 初始化列定义
        _allColumns = GetAllColumnDefs();
        ApplyWarehouseDefaults(_allColumns, warehouseCode);

        // 加载用户自定义列偏好
        var saved = await ColumnPrefs.LoadAsync(WarehouseBatchColumnTemplate.InventoryPrefsKey, warehouseCode);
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

        // 「附加生产批号」强制紧随「生产批号」之后（旧偏好里无该列时会被追加到末尾）
        var mainIdx = _allColumns.FindIndex(c => c.Key == "ProductionBatchNo");
        var addIdx = _allColumns.FindIndex(c => c.Key == "AdditionalBatchEntries");
        if (mainIdx >= 0 && addIdx >= 0 && addIdx != mainIdx + 1)
        {
            var addCol = _allColumns[addIdx];
            _allColumns.RemoveAt(addIdx);
            var target = _allColumns.FindIndex(c => c.Key == "ProductionBatchNo");
            _allColumns.Insert(target + 1, addCol);
        }

        // 「标准牌号」强制紧随「工厂牌号」之后（旧偏好里无该列时会被追加到末尾）
        var plantIdx = _allColumns.FindIndex(c => c.Key == "PlantGrade");
        var gradeIdx = _allColumns.FindIndex(c => c.Key == "StandardGrade");
        if (plantIdx >= 0 && gradeIdx >= 0 && gradeIdx != plantIdx + 1)
        {
            var gradeCol = _allColumns[gradeIdx];
            _allColumns.RemoveAt(gradeIdx);
            var target = _allColumns.FindIndex(c => c.Key == "PlantGrade");
            _allColumns.Insert(target + 1, gradeCol);
        }

        // 加载筛选上下文
        await LoadFilterContextsAsync();
    }

    // ========== 出库模式切换 ==========

    private void ToggleOutboundMode()
    {
        _outboundMode = !_outboundMode;
        if (!_outboundMode)
        {
            _selectedItems.Clear();
        }
    }

    private void ToggleItemSelection(InventoryBatchDto item)
    {
        if (_selectedItems.Contains(item))
            _selectedItems.Remove(item);
        else
            _selectedItems.Add(item);
        StateHasChanged();
    }

    // ========== 跳转到出库页面 ==========

    private void NavigateToOutbound()
    {
        if (_selectedItems.Count == 0) return;

        OutboundState.SelectedItems = _selectedItems.ToList();
        OutboundState.WarehouseCode = warehouseCode;
        OutboundState.WarehouseName = warehouseName;
        OutboundState.WarehouseId = warehouseId;

        _outboundMode = false;
        _selectedItems.Clear();

        Navigation.NavigateTo($"/warehouse/outbound/{warehouseCode.ToLowerInvariant()}");
    }

    // ========== 打印 ==========

    private async Task PrintSelected()
    {
        if (!_selectedItems.Any())
        {
            Snackbar.Add("请先选择要打印的入库号", Severity.Warning);
            return;
        }
        try
        {
            var columns = _visibleColumns.Select(c => new PrintColumnDef { Key = c.Key, Label = c.Label }).ToList();
            var ids = _selectedItems.Select(i => i.Id).ToArray();
            var request = new InventoryPrintSelectedRequest
            {
                Ids = ids,
                Columns = columns
            };
            Snackbar.Add("正在生成PDF...", Severity.Info);
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.Inventory}/print-stock-selected-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex) { Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
    }

    // ========== 导航 ==========

    private void NavigateToInbound() => Navigation.NavigateTo($"/warehouse/inbound/{warehouseCode.ToLowerInvariant()}");

    private void NavigateToWarehouse(string code) => Navigation.NavigateTo($"/warehouse/{code.ToLowerInvariant()}");

    private void NavigateToInboundHistory() => Navigation.NavigateTo(string.IsNullOrEmpty(Code) ? "/warehouse/inbound-history" : $"/warehouse/inbound-history/{warehouseCode.ToLowerInvariant()}");
    private void NavigateToOutboundHistory() => Navigation.NavigateTo(string.IsNullOrEmpty(Code) ? "/warehouse/outbound-history" : $"/warehouse/outbound-history/{warehouseCode.ToLowerInvariant()}");

    private static string GetCardStyle(bool isActive) => isActive ? "cursor:pointer;" : "cursor:pointer;opacity:0.5;";

    private static string GetWarehouseIcon(string code) => code.ToUpperInvariant() switch
    {
        WarehouseCodes.RoundBar => Icons.Material.Filled.Straighten,
        WarehouseCodes.Raw => Icons.Material.Filled.Inventory2,
        WarehouseCodes.SemiFinished => Icons.Material.Filled.Layers,
        WarehouseCodes.ExternalFinished => Icons.Material.Filled.LocalShipping,
        WarehouseCodes.FinishedGoods => Icons.Material.Filled.Inventory,
        WarehouseCodes.FinishedStock => Icons.Material.Filled.Warehouse,
        WarehouseCodes.Defect => Icons.Material.Filled.ErrorOutline,
        WarehouseCodes.WorkInProgress => Icons.Material.Filled.PrecisionManufacturing,
        _ => Icons.Material.Filled.Warehouse
    };


    // ========== 工单内容变更通知（按仓库过滤） ==========

    /// <summary>从通知标题中提取工单号，格式："工单 {workOrderNo} 内容已变更"</summary>
    private static string? ExtractWorkOrderNoFromTitle(string? title)
    {
        if (string.IsNullOrEmpty(title)) return null;
        const string prefix = "工单 ";
        const string suffix = " 内容已变更";
        if (title.StartsWith(prefix) && title.EndsWith(suffix))
            return title[prefix.Length..^suffix.Length];
        return null;
    }

    private async Task CheckWorkOrderChangedNotificationsAsync()
    {
        if (warehouseId <= 0) return; // 只在详情页执行

        try
        {
            // 1. 获取所有 WorkOrderChanged 通知
            var result = await NotificationService.GetByTypeAsync("WorkOrderChanged");
            if (!result.Success || result.Data is not { Count: > 0 })
            {
                _warehouseWorkOrderChangedNotices = null;
                return;
            }

            // 2. 获取当前仓库关联的所有工单号
            var woNosResult = await InventoryService.GetWorkOrderNosByWarehouseAsync(warehouseId);
            if (!woNosResult.Success || woNosResult.Data is not { Count: > 0 })
            {
                _warehouseWorkOrderChangedNotices = null;
                return;
            }
            var warehouseWoNos = woNosResult.Data.ToHashSet(StringComparer.OrdinalIgnoreCase);

            // 3. 交叉过滤：只保留当前仓库有关联工单的通知
            _warehouseWorkOrderChangedNotices = result.Data
                .Where(n => ExtractWorkOrderNoFromTitle(n.Title) is string woNo && warehouseWoNos.Contains(woNo))
                .ToList();

            if (_warehouseWorkOrderChangedNotices.Count == 0)
                _warehouseWorkOrderChangedNotices = null;
        }
        catch
        {
            _warehouseWorkOrderChangedNotices = null;
        }
    }

    private async Task DismissWorkOrderChangedNotices()
    {
        if (_warehouseWorkOrderChangedNotices is not { Count: > 0 }) return;

        foreach (var notice in _warehouseWorkOrderChangedNotices)
            await NotificationService.MarkAsReadAsync(notice.Id);

        _warehouseWorkOrderChangedNotices = null;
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
            PageIndex = Math.Max(0, _currentPage - 1), // 保存 0-indexed，与 MudTable state.Page 对齐
            Extras = extras
        };
        await PageState.SaveAsync("warehouseinventory", state);
    }

    private void ComputePageSums()
    {
        _pageSums.Clear();
        var props = typeof(InventoryBatchDto).GetProperties(BindingFlags.Public | BindingFlags.Instance);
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
