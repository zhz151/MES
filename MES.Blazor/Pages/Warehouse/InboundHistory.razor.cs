using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Blazor.Components;
using MES.Blazor.Helpers;
using MES.Blazor.Models;
using MES.Blazor.Services;
using MES.Blazor.Shared;
using MES.Core.Constants;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Rendering;
using MES.Shared.Constants;

namespace MES.Blazor.Pages.Warehouse;

public partial class InboundHistory
{
    [Parameter]
    public string? Code { get; set; }

    // ========== 仓库 ==========
    private int? _warehouseId;
    private string _warehouseName = string.Empty;
    private List<WarehouseDto> _warehouses = new();

    // ========== 工单号不匹配 ==========
    private List<InventoryBatchWorkOrderMismatchDto> _mismatchBatches = new();

    // ========== 来源单工单号变更（实时扫描） ==========
    private List<SourceOrderChangedBatchDto> _sourceOrderChangedBatches = new();

    /// <summary>「物料类别与来源单不一致」的批次 Id 集合：仅这些异常批开放物料三维内联编辑（用于纠正）</summary>
    private HashSet<int> _materialMismatchBatchIds = new();

    // ========== 数据与筛选 ==========
    private List<InventoryBatchDto> _pageItems = new();
    private int _totalCount;
    private string _searchKeyword = string.Empty;
    private string _dateFrom = string.Empty;
    private string _dateTo = string.Empty;
    private int _currentPage = 1;
    private int _restoredPageIndex;
    private bool _isFirstLoad = true;
    private bool _isArrowNavSetup;
    private int _pageSize = 10;
    private int _loadVersion;
    private bool _resetToFirstPage;
    // B33 分页汇总
    private Dictionary<string, string> _pageSums = new();
    private static readonly HashSet<string> _summableColumnKeys = new()
    {
        "InitialQuantity", "InitialWeight", "Meters"
    };
    private string _lastResolvedWarehouseCode = string.Empty;

    // 排序状态
    private string sortColumn = "InboundDate";
    private bool sortDescending = true;

    // ========== ExcelFilter 状态 ==========
    private Dictionary<string, HashSet<string>> _columnFilters = new();
    private Dictionary<string, List<ExcelFilterOption>> _filterContextOptions = new();

    // 编辑状态
    private int? _savingItemId;
    private int? _editingRowId;
    private MudTable<InventoryBatchDto>? _table;

    /// <summary>非成品仓库的可编辑字段（Group 3 手工填写 + InboundDate）</summary>
    private static readonly HashSet<string> _editableFieldsAll = new()
    {
        "InboundDate", "LengthStatus", "MinLength", "MaxLength",
        "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
        "ManufacturingStatus", "ManufacturingStatusAppendix", "LocationArea", "LocationRack", "HeatNo", "Remark",
    };

    /// <summary>成品仓库(FG)的可编辑字段：G4 入库计量 + G5 库位管理</summary>
    private static readonly HashSet<string> _editableFieldsFg = new()
    {
        // G4 入库计量
        "InitialQuantity", "InitialWeight", "UnitWeight", "LengthStatus", "MinLength", "MaxLength", "Meters",
        // G5 库位管理
        "LocationArea", "LocationRack", "Remark",
    };

    private bool IsEditable(InventoryBatchDto item, string key)
    {
        // 物料三维：仅在「与来源单物料类别不一致」时开放纠正（全仓库通用；2026-11-18 成品备料库/余料库/成品不合格区取消全字段可改）
        if (key is "MaterialForm" or "QualityStatus")
            return _materialMismatchBatchIds.Contains(item.Id);

        return _isFgWarehouse
            ? _editableFieldsFg.Contains(key)
            : _editableFieldsAll.Contains(key);
    }

    /// <summary>内联编辑中按 item.Id 暂存的入库日期字符串</summary>
    private Dictionary<int, string> _editDateStrings = new();

    /// <summary>本次保存由「关联工单」操作触发（圆钢库/荒管库/订单成品区），需回传工单号</summary>
    private int? _pendingWorkOrderLinkItemId;

    private void ClearEditState()
    {
        _editingRowId = null;
        _editDateStrings.Clear();
    }

    // ========== 多选 ==========
    private HashSet<InventoryBatchDto> _selectedItems = new();
    private bool allSelected
    {
        get => _pageItems.Any() && _pageItems.All(i => _selectedItems.Contains(i));
        set
        {
            if (value)
            {
                foreach (var item in _pageItems)
                    _selectedItems.Add(item);
            }
            else
            {
                _selectedItems.Clear();
            }
            StateHasChanged();
        }
    }

    // ========== 列定义 ==========

    private List<ColumnDef> _allColumns = new();
    private List<ColumnDef> _visibleColumns =>
        _allColumns.Where(c => c.IsApplicable && c.Visible).ToList();

    // ========== 数值列（数据格居中） ==========
    private static readonly HashSet<string> _centerColumnKeys = new(StringComparer.Ordinal)
    {
        "SourceOrderSequence", "InitialQuantity", "InitialWeight", "UnitWeight",
        "MinLength", "MaxLength", "Meters",
        "RemainingQuantity", "RemainingWeight", "RemainingMeters"
    };
    private static bool IsNumericColumn(ColumnDef col) => _centerColumnKeys.Contains(col.Key);

    private readonly List<(string Value, string Text)> _lengthStatusOptions = new()
    {
        ("Fixed", "定尺"),
        ("Range", "范围尺"),
        ("NonFixed", "非定尺"),
    };

    // 制造状态下拉（DeliveryState 枚举中文，Value 保持英文枚举名）
    private List<(string Value, string Text)> _deliveryStateOptions =>
        DisplayHelper.GetEnumOptions<DeliveryState>().Select(o => (o.Value, o.Display)).ToList();

    /// <summary>制态附录字典下拉选项（DictKey=DeliveryStateAppendixKey，配置表动态）</summary>
    private List<(string Value, string Text)> _statusAppendixOptions = new();

    /// <summary>加载制态附录字典下拉（配置表动态，失败/空兜底内置 9 值）</summary>
    private async Task LoadStatusAppendixOptionsAsync()
    {
        var result = await DictValueDefinitionService.GetEnabledValuesAsync(DictValueDefaults.DeliveryStateAppendixKey);
        if (result.Success && result.Data is { Count: > 0 })
        {
            _statusAppendixOptions = result.Data.Select(d => (d.Value, d.DisplayName)).ToList();
        }
        else
        {
            _statusAppendixOptions = DeliveryStateAppendixKeys.All.Select(k => (k, k)).ToList();
        }
    }

    /// <summary>是否成品仓储（订单成品区或备料成品区）—— 长度值校验适用</summary>
    private bool _isFinishedWarehouse =>
        _lastResolvedWarehouseCode is WarehouseCodes.FinishedGoods or WarehouseCodes.FinishedStock;

    /// <summary>是否订单成品区 FG（工单联动、编辑字段集等特有规则仅对它生效；2026-11-18）</summary>
    private bool _isFgWarehouse => _lastResolvedWarehouseCode == WarehouseCodes.FinishedGoods;

    /// <summary>可用「关联工单」操作的仓库：全部仓库（2026-11-19 放开；按批次来源单/生产批号重新解析工单号）</summary>
    private bool _canRelinkWorkOrder => !string.IsNullOrEmpty(_lastResolvedWarehouseCode);

    /// <summary>当前仓库的物料维度白名单（未知仓库返回 null＝不限制）</summary>
    private WarehouseMaterialDimensions.MaterialDimensionRule? _warehouseDimensionRule =>
        !string.IsNullOrEmpty(_lastResolvedWarehouseCode)
            && WarehouseMaterialDimensions.WarehouseAllowedDimensions.TryGetValue(_lastResolvedWarehouseCode, out var rule)
                ? rule
                : null;

    private List<(string Value, string Text)> _materialFormOptions
    {
        get
        {
            var allowed = _warehouseDimensionRule?.Forms;
            return DisplayHelper.GetEnumOptions<MaterialForm>()
                .Where(o => allowed == null || allowed.Contains(Enum.Parse<MaterialForm>(o.Value)))
                .Select(o => (o.Value, o.Display)).ToList();
        }
    }

    private List<(string Value, string Text)> _qualityStatusOptions
    {
        get
        {
            var allowed = _warehouseDimensionRule?.Qualities;
            return DisplayHelper.GetEnumOptions<QualityStatus>()
                .Where(o => allowed == null || allowed.Contains(Enum.Parse<QualityStatus>(o.Value)))
                .Select(o => (o.Value, o.Display)).ToList();
        }
    }

    /// <summary>入库来源下拉（字典 InboundSourceKey，8 值全量）</summary>
    private List<(string Value, string Text)> _inboundSourceEditOptions
    {
        get
        {
            return InboundSourceKeys.All
                .Select(k => (k, DictValueDisplayHelper.GetText(DictValueDefaults.InboundSourceKey, k) ?? k))
                .ToList();
        }
    }

    private static string? GetMaterialFormText(string? value) =>
        !string.IsNullOrEmpty(value) && Enum.TryParse<MaterialForm>(value, out var parsed)
            ? EnumHelper.GetDisplayName(typeof(MaterialForm), parsed)
            : null;

    private static string? GetQualityStatusText(string? value) =>
        !string.IsNullOrEmpty(value) && Enum.TryParse<QualityStatus>(value, out var parsed)
            ? EnumHelper.GetDisplayName(typeof(QualityStatus), parsed)
            : null;

    /// <summary>列定义（与新建入库页共用同一模板：40 列 / 7 分组）</summary>
    private static List<ColumnDef> GetAllColumnDefs() => WarehouseBatchColumnTemplate.Build(isCreatePage: false);

    /// <summary>按仓库类型应用适用性与默认显隐（共用模板）</summary>
    private static void ApplyWarehouseDefaults(List<ColumnDef> cols, string whCode) =>
        WarehouseBatchColumnTemplate.Apply(cols, whCode, isCreatePage: false);

    // ========== B23 分组列标题栏 ==========

    private int _totalTableWidth =>
        40 + _visibleColumns.Sum(c => GetColWidth(c.Key)) + 150;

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

    private static int GetColWidth(string key) => WarehouseBatchColumnTemplate.Width(key);

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    private async Task SaveColumnPrefs()
    {
        var whCode = Code?.ToUpperInvariant() ?? "";
        await ColumnPrefs.SaveAsync(WarehouseBatchColumnTemplate.ListPrefsKey, whCode, _allColumns);
    }

    private async Task ResetColumnDisplay()
    {
        _allColumns = GetAllColumnDefs();
        ApplyWarehouseDefaults(_allColumns, Code?.ToUpperInvariant() ?? "");
        await SaveColumnPrefs();
        if (_table != null) await _table.ReloadServerData();
    }

    private async Task MoveColumnUp(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    private async Task MoveColumnDown(ColumnDef col)
    {
        await SaveColumnPrefs();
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
                _isFirstLoad = false;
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
                WarehouseId = _warehouseId,
                OnlyWithStock = false,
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
                ComputePageSums();

                // 清理已删除项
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

        // 物料维度列显示中文
        if (_filterContextOptions.TryGetValue("MaterialForm", out var mfOptions))
        {
            foreach (var opt in mfOptions)
                opt.Display = GetMaterialFormText(opt.Value) ?? opt.Value;
        }
        if (_filterContextOptions.TryGetValue("QualityStatus", out var qsOptions))
        {
            foreach (var opt in qsOptions)
                opt.Display = GetQualityStatusText(opt.Value) ?? opt.Value;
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

        // 按仓库白名单过滤三维筛选选项（仅显示该仓库允许的维度值）
        if (_warehouseDimensionRule is { } whRule)
        {
            if (whRule.Forms != null && _filterContextOptions.TryGetValue("MaterialForm", out var mfOpts))
                mfOpts.RemoveAll(opt => !Enum.TryParse<MaterialForm>(opt.Value, out var f) || !whRule.Forms.Contains(f));

            if (whRule.Qualities != null && _filterContextOptions.TryGetValue("QualityStatus", out var qsOpts))
                qsOpts.RemoveAll(opt => !Enum.TryParse<QualityStatus>(opt.Value, out var q) || !whRule.Qualities.Contains(q));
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

    // ========== ExcelFilter 回调 ==========

    private async Task OnColumnFilterChanged(string fieldKey, HashSet<string> selectedValues)
    {
        if (selectedValues.Count > 0)
            _columnFilters[fieldKey] = selectedValues;
        else
            _columnFilters.Remove(fieldKey);
        await SavePageStateAsync();
        if (_table != null) await _table.ReloadServerData();
    }


    // ========== 排序 ==========

    private async Task ToggleSort(string sortKey)
    {
        // 无排序键的列（成品归属 / 标准牌号 / 附加生产批号等）后端无对应分支，
        // 放行会静默按 InboundDate 排序而表头仍显示箭头 —— 直接不响应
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
        if (_table != null) await _table.ReloadServerData();
    }

    // ========== 搜索 ==========

    private async Task OnSearchChanged(string value)
    {
        _searchKeyword = value ?? string.Empty;
        _resetToFirstPage = true;
        ClearEditState();
        _selectedItems.Clear();
        await SavePageStateAsync();
        if (_table != null) await _table.ReloadServerData();
    }

    // ========== 日期搜索 ==========

    private async Task OnDateFromChanged(string value)
    {
        _dateFrom = value ?? string.Empty;
        await SavePageStateAsync();
        if (_table != null) await _table.ReloadServerData();
    }

    private async Task OnDateToChanged(string value)
    {
        _dateTo = value ?? string.Empty;
        await SavePageStateAsync();
        if (_table != null) await _table.ReloadServerData();
    }

    // ========== 编辑器类型推断 ==========

    private string GetEditorType(string key) => key switch
    {
        "InboundSource" => "select",
        "LengthStatus" => "select",
        "MaterialForm" => "select",
        "QualityStatus" => "select",
        "ManufacturingStatus" => "select",
        "ManufacturingStatusAppendix" => "select",
        "InitialQuantity" => "int",
        "InitialWeight" => "decimal",
        "InboundDate" => "date",
        "UnitWeight" or "MinLength" or "MaxLength" or "Meters" => "nullableDecimal",
        _ => "text"
    };

    // ========== 内联编辑渲染 ==========

    private RenderFragment RenderInlineEditor(InventoryBatchDto item, ColumnDef col) => builder =>
    {
        // 入库号只读
        if (col.Key == "InventoryBatchNo")
        {
            builder.AddContent(0, item.InventoryBatchNo);
            return;
        }

        // Group 1（来源信息）和 Group 2（自动填充）字段只读显示
        if (!IsEditable(item, col.Key))
        {
            RenderCellContent(builder, item, col);
            return;
        }

        switch (GetEditorType(col.Key))
        {
            case "select":
                var options = col.Key switch
                {
                    "LengthStatus" => _lengthStatusOptions,
                    "MaterialForm" => _materialFormOptions,
                    "QualityStatus" => _qualityStatusOptions,
                    "ManufacturingStatus" => _deliveryStateOptions,
                    "ManufacturingStatusAppendix" => _statusAppendixOptions,
                    _ => _inboundSourceEditOptions
                };
                // 制态附录大部分为空 → 空项给文字「（无）」（其余下拉维持原样）
                var nullOptText = col.Key == "ManufacturingStatusAppendix" ? "（无）" : null;
                var selVal = GetCellStringValue(item, col.Key);
                builder.OpenComponent<MudSelect<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Value", selVal);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => SetCellStringValue(item, col.Key, v)));
                builder.AddAttribute(5, "ChildContent", (RenderFragment)(b2 =>
                {
                    if (col.Key == "ManufacturingStatusAppendix")
                    {
                        b2.OpenComponent<MudSelectItem<string>>(0);
                        b2.AddAttribute(1, "Value", (string?)null);
                        b2.AddAttribute(2, "Text", nullOptText);
                        b2.AddAttribute(3, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, nullOptText)));
                        b2.CloseComponent();
                    }
                    foreach (var opt in options)
                    {
                        b2.OpenComponent<MudSelectItem<string>>(0);
                        b2.AddAttribute(1, "Value", opt.Value);
                        b2.AddAttribute(2, "Text", opt.Text);
                        b2.AddAttribute(3, "ChildContent", (RenderFragment)(b3 => b3.AddContent(0, opt.Text)));
                        b2.CloseComponent();
                    }
                }));
                builder.CloseComponent();
                break;

            case "int":
                builder.OpenComponent<MudNumericField<int>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "HideSpinButtons", true);
                builder.AddAttribute(3, "Value", item.InitialQuantity);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<int>(this, v => item.InitialQuantity = v));
                builder.CloseComponent();
                break;

            case "decimal":
                builder.OpenComponent<MudNumericField<decimal>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "HideSpinButtons", true);
                builder.AddAttribute(3, "Format", "G29");
                builder.AddAttribute(4, "Value", item.InitialWeight);
                builder.AddAttribute(5, "ValueChanged", EventCallback.Factory.Create<decimal>(this, v => item.InitialWeight = v));
                builder.CloseComponent();
                break;

            case "nullableDecimal":
                builder.OpenComponent<MudNumericField<decimal?>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "HideSpinButtons", true);
                builder.AddAttribute(3, "Format", "G29");
                builder.AddAttribute(3, "Value", GetCellDecimalValue(item, col.Key));
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<decimal?>(this, v => SetCellDecimalValue(item, col.Key, v)));
                builder.CloseComponent();
                break;

            case "date":
                if (!_editDateStrings.ContainsKey(item.Id))
                    _editDateStrings[item.Id] = item.InboundDate.ToString("yyyy-MM-dd");
                var dateVal = _editDateStrings[item.Id];
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Value", dateVal);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<string?>(this, v =>
                {
                    _editDateStrings[item.Id] = v ?? item.InboundDate.ToString("yyyy-MM-dd");
                    if (DateTime.TryParse(v, out var dt))
                        item.InboundDate = dt;
                }));
                builder.CloseComponent();
                break;

            default: // text
                var txtVal = GetCellStringValue(item, col.Key);
                builder.OpenComponent<MudTextField<string>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Variant", Variant.Outlined);
                builder.AddAttribute(3, "Value", txtVal);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<string?>(this, v => SetCellStringValue(item, col.Key, v)));
                builder.CloseComponent();
                break;
        }
    };

    // ========== 只读单元格渲染 ==========

    private void RenderCellContent(RenderTreeBuilder builder, InventoryBatchDto item, ColumnDef col)
    {
        switch (col.Key)
        {
            case "InventoryBatchNo":
                builder.AddContent(0, item.InventoryBatchNo);
                break;
            case "InboundDate":
                builder.AddContent(0, item.InboundDate.ToString("yyyy-MM-dd"));
                break;
            case "InboundSource":
                builder.AddContent(0, DisplayHelper.GetInboundSourceText(item.InboundSource));
                break;
            case "MaterialForm":
                builder.AddContent(0, GetMaterialFormText(item.MaterialForm?.ToString()));
                break;
            case "QualityStatus":
                builder.AddContent(0, GetQualityStatusText(item.QualityStatus?.ToString()));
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
            case "SourceName":
                builder.AddContent(0, TruncateText(item.SourceName));
                break;
            case "SourceRemark":
                if (!string.IsNullOrEmpty(item.SourceRemark))
                    builder.AddContent(0, item.SourceRemark);
                break;
            case "ProductionType":
                if (!string.IsNullOrEmpty(item.ProductionType))
                    builder.AddContent(0, DisplayHelper.GetProductionTypeText(item.ProductionType));
                break;
            case "LocationArea":
                builder.AddContent(0, TruncateText(item.LocationArea));
                break;
            case "InitialQuantity":
                builder.AddContent(0, item.InitialQuantity);
                break;
            case "InitialWeight":
                builder.AddContent(0, ((int)item.InitialWeight).ToString());
                break;
            case "UnitWeight":
                if (item.UnitWeight.HasValue)
                    builder.AddContent(0, item.UnitWeight.Value.ToString("G29"));
                break;
            case "MinLength":
                if (item.MinLength.HasValue)
                    builder.AddContent(0, item.MinLength.Value.ToString("G29"));
                break;
            case "MaxLength":
                if (item.MaxLength.HasValue)
                    builder.AddContent(0, item.MaxLength.Value.ToString("G29"));
                break;
            case "Meters":
                if (item.Meters.HasValue)
                    builder.AddContent(0, ((int)item.Meters.Value).ToString());
                break;
            case "SourceOrderNo":
                if (!string.IsNullOrEmpty(item.SourceOrderNo))
                    builder.AddContent(0, item.SourceOrderNo);
                break;
            case "SourceOrderSequence":
                if (item.SourceOrderSequence.HasValue)
                    builder.AddContent(0, item.SourceOrderSequence.Value.ToString());
                break;
            case "LengthStatus":
                if (item.LengthStatus.HasValue)
                    builder.AddContent(0, DisplayHelper.GetLengthStatusText(item.LengthStatus.Value));
                break;
            case "ManufacturingStatus":
                if (item.ManufacturingStatus.HasValue)
                    builder.AddContent(0, item.ManufacturingStatusDisplay);
                break;
            case "PackagingNo":
                if (!string.IsNullOrEmpty(item.PackagingNo))
                    builder.AddContent(0, item.PackagingNo);
                break;
            case "AdditionalBatchEntries":
                {
                    var entries = BatchEntryHelper.Parse(item.AdditionalBatchEntries);
                    if (entries.Count > 0)
                        builder.AddContent(0, string.Join("；", entries.Select(e => e.Quantity.HasValue ? $"{e.ProductionBatchNo}:{e.Quantity.Value}" : e.ProductionBatchNo)));
                    break;
                }
            case "OrderMatch":
                if (!string.IsNullOrEmpty(item.OrderMatchDisplay))
                    builder.AddContent(0, item.OrderMatchDisplay);
                break;
            case "RemainingQuantity":
                builder.AddContent(0, item.RemainingQuantity);
                break;
            case "RemainingWeight":
                builder.AddContent(0, ((int)item.RemainingWeight).ToString());
                break;
            case "RemainingMeters":
                if (item.RemainingMeters.HasValue)
                    builder.AddContent(0, ((int)item.RemainingMeters.Value).ToString());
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
            default:
                var val = GetCellStringValue(item, col.Key);
                if (!string.IsNullOrEmpty(val))
                    builder.AddContent(0, val);
                break;
        }
    }

    private RenderFragment RenderCell(InventoryBatchDto item, ColumnDef col) => builder =>
    {
        RenderCellContent(builder, item, col);
    };

    // ========== 编辑状态管理 ==========

    private void StartEdit(InventoryBatchDto item)
    {
        _editingRowId = item.Id;
        _editDateStrings[item.Id] = item.InboundDate.ToString("yyyy-MM-dd");
    }

    private void CancelEdit()
    {
        ClearEditState();
    }

    // ========== 辅助方法 ==========

    private static string TruncateText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text.Length > 4 ? text[..4] + "…" : text;
    }

    // ========== Getter/Setter 辅助 ==========

    private string? GetCellStringValue(InventoryBatchDto item, string key) => key switch
    {
        "MaterialForm" => item.MaterialForm?.ToString(),
        "QualityStatus" => item.QualityStatus?.ToString(),
        "InboundSource" => item.InboundSource,
        "SourceName" => item.SourceName,
        "SourceRemark" => item.SourceRemark,
        "ProductionType" => item.ProductionType,
        "HeatNo" => item.HeatNo,
        "PlantGrade" => item.PlantGrade,
        "StandardGrade" => item.StandardGrade,
        "Specification" => item.Specification,
        "LengthStatus" => item.LengthStatus?.ToString(),
        "ManufacturingStatus" => item.ManufacturingStatus?.ToString(),
        "ManufacturingStatusAppendix" => item.ManufacturingStatusAppendix,
        "LocationArea" => item.LocationArea,
        "LocationRack" => item.LocationRack,
        "Remark" => item.Remark,
        "ActualSpecification" => item.ActualSpecification,
        "ProductionBatchNo" => item.ProductionBatchNo,
        "WorkOrderNo" => item.WorkOrderNo,
        "SourceWorkOrderNo" => item.SourceWorkOrderNo,
        "SalesOrderNo" => item.SalesOrderNo,
        "OrderItemIds" => item.OrderItemIds,
        "SourceOrderNo" => item.SourceOrderNo,

        "SourceOrderSequence" => item.SourceOrderSequence?.ToString(),
        "CreatedBy" => item.CreatedBy,
        "CreatedTime" => item.CreatedTime == default ? "" : item.CreatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
        "UpdatedBy" => item.UpdatedBy,
        "UpdatedTime" => item.UpdatedTime == default ? "" : item.UpdatedTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm"),
        _ => null
    };

    private void SetCellStringValue(InventoryBatchDto item, string key, string? value)
    {
        switch (key)
        {
            case "MaterialForm": item.MaterialForm = EnumHelper.TryParse<MaterialForm>(value); break;
            case "QualityStatus": item.QualityStatus = EnumHelper.TryParse<QualityStatus>(value); break;
            case "InboundSource": item.InboundSource = value ?? InboundSourceKeys.Purchase; break;
            case "SourceName": item.SourceName = value ?? ""; break;
            case "HeatNo": item.HeatNo = value; break;
            case "PlantGrade": item.PlantGrade = value ?? ""; break;
            case "Specification": item.Specification = value ?? ""; break;
            case "LengthStatus": item.LengthStatus = EnumHelper.TryParse<LengthStatus>(value); break;
            case "ManufacturingStatus": item.ManufacturingStatus = !string.IsNullOrEmpty(value) ? EnumHelper.Parse<DeliveryState>(value) : null; break;
            case "ManufacturingStatusAppendix": item.ManufacturingStatusAppendix = value; break;
            case "LocationArea": item.LocationArea = value; break;
            case "LocationRack": item.LocationRack = value; break;
            case "Remark": item.Remark = value; break;
            case "ActualSpecification": item.ActualSpecification = value; break;
            case "ProductionBatchNo": item.ProductionBatchNo = value; break;
            case "WorkOrderNo": item.WorkOrderNo = value; break;
            case "SourceOrderNo": item.SourceOrderNo = value; break;
        }
    }

    private decimal? GetCellDecimalValue(InventoryBatchDto item, string key) => key switch
    {
        "UnitWeight" => item.UnitWeight,
        "MinLength" => item.MinLength,
        "MaxLength" => item.MaxLength,
        "Meters" => item.Meters,
        _ => null
    };

    private void SetCellDecimalValue(InventoryBatchDto item, string key, decimal? value)
    {
        switch (key)
        {
            case "UnitWeight": item.UnitWeight = value; break;
            case "MinLength": item.MinLength = value; break;
            case "MaxLength": item.MaxLength = value; break;
            case "Meters": item.Meters = value; break;
        }
    }

    // ========== 初始化 ==========

    protected override async Task OnInitializedAsync()
    {
        var appendixTask = LoadStatusAppendixOptionsAsync();
        var whResult = await WarehouseService.GetAllAsync(true);
        if (whResult.Success && whResult.Data != null)
            _warehouses = whResult.Data;
        await appendixTask;

        if (!string.IsNullOrEmpty(Code))
            await ResolveWarehouse();

        // 恢复排序/筛选状态
        var savedState = await PageState.LoadAsync("inboundhistory");
        if (savedState != null)
        {
            sortColumn = savedState.SortBy ?? "InboundDate";
            sortDescending = savedState.IsDescending;
            _searchKeyword = savedState.Keyword ?? string.Empty;
            _restoredPageIndex = Math.Max(0, savedState.PageIndex - 1);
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

        // 状态恢复后重新加载表格数据（首次渲染时 ServerData 可能已用默认值加载）
        if (savedState != null && _table != null)
            await _table.ReloadServerData();

        // 加载筛选上下文
        await LoadFilterContextsAsync();

        await CheckWorkOrderMismatches();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try
        {
            await JS.InvokeVoidAsync("initGroupHeaders", "#inbound-history-table-wrapper");
        }
        catch { }
        if (!_isArrowNavSetup)
        {
            _isArrowNavSetup = true;
            if (!await JS.InvokeAsync<bool>("enableTableArrowNav", "#inbound-history-table-wrapper"))
                _isArrowNavSetup = false;
        }
    }

    protected override async Task OnParametersSetAsync()
    {
        if (!string.IsNullOrEmpty(Code))
        {
            var prevCode = _lastResolvedWarehouseCode;
            await ResolveWarehouse();
            // 仅在仓库代码实际变更时重新加载数据（OnInitializedAsync 已完成首次加载）
            if (!string.Equals(prevCode, _lastResolvedWarehouseCode, StringComparison.OrdinalIgnoreCase))
            {
                ClearEditState();
                if (_table != null) await _table.ReloadServerData();
            }
        }
        await CheckWorkOrderMismatches();
    }

    private async Task ResolveWarehouse()
    {
        var whCode = Code?.ToUpperInvariant() ?? "";

        // 切换仓库时清空该仓库的筛选状态（首次加载不清空，由 OnInitializedAsync 恢复持久化状态）
        if (!string.IsNullOrEmpty(_lastResolvedWarehouseCode) &&
            !string.Equals(_lastResolvedWarehouseCode, whCode, StringComparison.OrdinalIgnoreCase))
        {
            _searchKeyword = string.Empty;
            _columnFilters.Clear();
        }
        _lastResolvedWarehouseCode = whCode;
        _selectedItems.Clear();
        var wh = _warehouses.FirstOrDefault(w => w.Code.Equals(whCode, StringComparison.OrdinalIgnoreCase));
        if (wh != null)
        {
            _warehouseId = wh.Id;
            _warehouseName = wh.Name;
        }
        else
        {
            _warehouseId = null;
            _warehouseName = Code ?? "";
        }

        // 初始化列定义
        _allColumns = GetAllColumnDefs();
        ApplyWarehouseDefaults(_allColumns, whCode);

        // 加载用户自定义列偏好
        var saved = await ColumnPrefs.LoadAsync(WarehouseBatchColumnTemplate.ListPrefsKey, whCode);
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

        // 不适用列强制隐藏
        foreach (var c in _allColumns)
        {
            if (!c.IsApplicable) c.Visible = false;
        }

        // 重新加载筛选上下文
        await LoadFilterContextsAsync();
    }

    // ========== 行保存（更改） ==========

    private async Task SaveRow(InventoryBatchDto item)
    {
        // 「关联工单」操作标记：本次保存需回传解析出的工单号（消费后立即清除）
        var isWorkOrderLink = _pendingWorkOrderLinkItemId == item.Id;
        _pendingWorkOrderLinkItemId = null;

        // 验证
        var errors = new List<string>();
        if (item.InitialQuantity < 1) errors.Add("支数必须大于0");
        if (item.InitialWeight <= 0) errors.Add("重量必须大于0");

        if (!item.LengthStatus.HasValue)
            errors.Add("长度状态必填");

        if (string.IsNullOrEmpty(item.Specification))
            errors.Add("名义规格必填");

        if (string.IsNullOrEmpty(item.PlantGrade))
            errors.Add("工厂牌号必填");

        // 物料维度：仓库白名单校验（未知仓库不校验；同时兜住各仓库的必填口径）
        if (!string.IsNullOrEmpty(_lastResolvedWarehouseCode))
        {
            if (!WarehouseMaterialDimensions.IsAllowedDimension(
                    _lastResolvedWarehouseCode, item.MaterialForm, item.QualityStatus, item.InboundSource))
            {
                errors.Add($"物料形态「{GetMaterialFormText(item.MaterialForm?.ToString()) ?? "（未选）"}」"
                    + $" + 质量等级「{GetQualityStatusText(item.QualityStatus?.ToString()) ?? "（未选）"}」"
                    + $" + 入库来源「{DisplayHelper.GetInboundSourceText(item.InboundSource)}」"
                    + $"不属于当前仓库({_lastResolvedWarehouseCode})允许的物料维度");
            }
            // 「次品必须选形态」已由上面的仓库维度白名单覆盖（成品不合格区 Forms 只允许成品管，
            // 形态为空时必然命中白名单报错），原 else-if 分支为死代码，2026-11-19 删除。
        }

        // 长度值逻辑验证（仅成品仓储 FG / FG_STOCK 强制；其它仓库不强制必填最小/最大长度，2026-09-08 既有规则）
        var minLenApplicable = _allColumns.FirstOrDefault(c => c.Key == "MinLength")?.IsApplicable ?? false;
        if (item.LengthStatus.HasValue && minLenApplicable
            && _isFinishedWarehouse)
        {
            if (item.LengthStatus.Value.IsFixedFamily())
            {
                if (!item.MinLength.HasValue || !item.MaxLength.HasValue)
                    errors.Add("长度状态为「定尺」时，最小长度和最大长度必填");
                else if (item.MinLength.Value <= 0 || item.MaxLength.Value <= 0)
                    errors.Add("长度状态为「定尺」时，最小长度和最大长度必须大于0");
                else if (item.MinLength.Value != item.MaxLength.Value)
                    errors.Add("长度状态为「定尺」时，最小长度和最大长度必须相等");
            }
            else if (item.LengthStatus == LengthStatus.Range)
            {
                if (!item.MinLength.HasValue || !item.MaxLength.HasValue)
                    errors.Add("长度状态为「范围尺」时，最小长度和最大长度必填");
                else if (item.MinLength.Value <= 0)
                    errors.Add("长度状态为「范围尺」时，最小长度必须大于0");
                else if (item.MaxLength.Value <= item.MinLength.Value)
                    errors.Add("长度状态为「范围尺」时，最大长度必须大于最小长度");
            }
        }

        // 验证入库日期
        DateTime parsedDate = item.InboundDate;
        if (_editDateStrings.TryGetValue(item.Id, out var dateStr))
        {
            if (string.IsNullOrEmpty(dateStr))
                errors.Add("入库日期必填");
            else if (!DateTime.TryParse(dateStr, out parsedDate))
                errors.Add("入库日期无效，请按 yyyy-MM-dd 格式输入");
        }

        if (errors.Any())
        {
            Snackbar.Add(string.Join("\n", errors), Severity.Error);
            return;
        }

        _savingItemId = item.Id;
        StateHasChanged();

        try
        {
            var request = new UpdateInventoryBatchRequest
            {
                InventoryBatchNo = item.InventoryBatchNo,
                // 入库计量(G4) + 库位管理(G5) — 两类仓库均发送
                LengthStatus = item.LengthStatus,
                MinLength = item.MinLength,
                MaxLength = item.MaxLength,
                InitialQuantity = item.InitialQuantity,
                InitialWeight = item.InitialWeight,
                UnitWeight = item.UnitWeight,
                Meters = item.Meters,
                LocationArea = string.IsNullOrEmpty(item.LocationArea) ? null : item.LocationArea,
                LocationRack = string.IsNullOrEmpty(item.LocationRack) ? null : item.LocationRack,
                Remark = string.IsNullOrEmpty(item.Remark) ? null : item.Remark,
            };

            if (!_isFgWarehouse)
            {
                // 非订单成品区额外发送：入库日期、炉号、制造状态、制态附录（2026-11-18 成品备料库随通用集）
                request.InboundDate = parsedDate;
                request.HeatNo = string.IsNullOrEmpty(item.HeatNo) ? null : item.HeatNo;
                request.ManufacturingStatus = item.ManufacturingStatus;
                request.ManufacturingStatusAppendix = string.IsNullOrEmpty(item.ManufacturingStatusAppendix) ? null : item.ManufacturingStatusAppendix;
            }

            // 「关联工单」操作解析出的新工单号（null = 本次保存不改工单号）
            if (isWorkOrderLink)
                request.WorkOrderNo = item.WorkOrderNo ?? string.Empty;

            // 物料维度：行内开放编辑时回传用户改动（仅异常批可纠正）；
            // 订单成品区「关联工单」操作时强制回传当前维度（成品且有工单号 → 订单成品；断连 → 备料成品）
            var fgLinkSync = _isFgWarehouse && isWorkOrderLink;
            if (IsEditable(item, "MaterialForm") || fgLinkSync)
            {
                request.MaterialForm = item.MaterialForm ?? (fgLinkSync ? MaterialForm.Finished : null);
                request.QualityStatus = item.QualityStatus ?? (fgLinkSync ? QualityStatus.Qualified : null);
            }

            var result = await InventoryService.UpdateInventoryBatchAsync(item.Id, request);
            if (result.Success)
            {
                Snackbar.Add("更改成功", Severity.Success);
                _editingRowId = null;
                _editDateStrings.Remove(item.Id);
                if (_table != null) await _table.ReloadServerData();
            }
            else
            {
                Snackbar.Add(result.Message ?? "更改失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add(ErrorMessageHelper.ToChinese(ex), Severity.Error);
        }
        finally
        {
            _savingItemId = null;
            _pendingWorkOrderLinkItemId = null;
            StateHasChanged();
        }
    }

    // ========== 删除 ==========

    private async Task ConfirmDelete(InventoryBatchDto item)
    {
        var dialog = await DialogService.ShowAsync<ConfirmDialog>("确认",
            new DialogParameters
            {
                { "ContentText", $"确认物理删除入库号「{item.InventoryBatchNo}」？\n删除后将同时删除关联的出库记录，且不可恢复！" },
                { "ConfirmText", "确认删除" },
                { "Color", Color.Error }
            });
        var dialogResult = await dialog.Result;
        if (dialogResult.Canceled) return;

        try
        {
            var result = await InventoryService.HardDeleteInventoryBatchAsync(item.Id);
            if (result.Success)
            {
                Snackbar.Add($"入库号「{item.InventoryBatchNo}」已删除", Severity.Success);
                ClearEditState();
                if (_table != null) await _table.ReloadServerData();
            }
            else
            {
                Snackbar.Add(result.Message ?? "删除失败", Severity.Error);
            }
        }
        catch (Exception ex)
        {
            Snackbar.Add(ErrorMessageHelper.ToChinese(ex), Severity.Error);
        }
    }

    // ========== 打印 ==========

    private async Task PrintSelected()
    {
        if (!_selectedItems.Any())
        {
            Snackbar.Add("请先选择要打印的入库记录", Severity.Warning);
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
            var apiUrl = $"{Http.BaseAddress}{ApiEndpoints.Inventory}/print-inbound-selected-file";
            var json = JsonSerializer.Serialize(request);
            await JS.InvokeVoidAsync("openPdfFromApi", apiUrl, json);
        }
        catch (Exception ex) { Snackbar.Add($"打印失败: {ErrorMessageHelper.ToChinese(ex)}", Severity.Error); }
    }

    // ========== 工单号不匹配 / 来源单工单号变更检查（实时扫描） ==========

    private async Task CheckWorkOrderMismatches()
    {
        try
        {
            var result = await InventoryService.GetMismatchedBatchesAsync(_warehouseId);
            if (result.Success && result.Data != null)
            {
                _mismatchBatches = result.Data;
            }
            else
                _mismatchBatches.Clear();
        }
        catch
        {
            _mismatchBatches.Clear();
        }

        // 来源单号关联工单号变更：比对批次冗余工单号与来源单当前工单号
        try
        {
            var result2 = await InventoryService.GetSourceOrderChangedBatchesAsync(_warehouseId);
            if (result2.Success && result2.Data != null)
            {
                _sourceOrderChangedBatches = result2.Data;
            }
            else
                _sourceOrderChangedBatches.Clear();
        }
        catch
        {
            _sourceOrderChangedBatches.Clear();
        }
        finally
        {
            // 物料类别纠错开放范围（方案 C）：仅扫描判定「物料类别与来源单不一致」的批次可改
            _materialMismatchBatchIds = _sourceOrderChangedBatches
                .Where(x => x.IsMaterialCategoryMismatch)
                .Select(x => x.BatchId)
                .ToHashSet();
        }
    }

    /// <summary>
    /// 「关联工单」操作（圆钢库/荒管库/订单成品区）：按批次来源（采购单号/委外单号+序号/生产批号）
    /// 重新解析工单号，确认后写回并保存。用于物料侧采购/委外变更后同步工单号。
    /// </summary>
    private async Task RelinkWorkOrderAsync(InventoryBatchDto item)
    {
        var result = await InventoryService.ResolveLinkedWorkOrderAsync(item.Id);
        if (!result.Success || result.Data == null)
        {
            Snackbar.Add(result.Message ?? "解析关联工单失败", Severity.Error);
            return;
        }
        if (!result.Data.IsValid)
        {
            Snackbar.Add(result.Data.Warnings.Count > 0
                ? string.Join("；", result.Data.Warnings)
                : "无法从来源解析工单号", Severity.Warning);
            return;
        }

        var expected = result.Data.ExpectedWorkOrderNo;
        var newText = string.IsNullOrEmpty(expected) ? "（无，将清空工单号）" : expected;
        if (string.Equals(item.WorkOrderNo, expected, StringComparison.OrdinalIgnoreCase))
        {
            Snackbar.Add($"工单号已是「{newText}」，无需更新", Severity.Info);
            return;
        }

        var dialog = await DialogService.ShowAsync<ConfirmDialog>("重新关联工单", new DialogParameters
        {
            { "ContentText", $"入库号「{item.InventoryBatchNo}」\n当前工单号：{item.WorkOrderNo ?? "（空）"}\n来源工单号：{item.SourceWorkOrderNo ?? "（无）"}\n重新匹配结果：{newText}\n\n是否更新工单号？" },
            { "ConfirmText", "更新" },
            { "Color", Color.Info }
        });
        var dialogResult = await dialog.Result;
        if (dialogResult == null || dialogResult.Canceled) return;

        item.WorkOrderNo = string.IsNullOrEmpty(expected) ? null : expected;
        _pendingWorkOrderLinkItemId = item.Id;
        await SaveRow(item);
    }

    private void GoBack() => Navigation.NavigateTo(!string.IsNullOrEmpty(Code) ? $"/warehouse/{Code.ToLowerInvariant()}" : "/warehouse");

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
        await PageState.SaveAsync("inboundhistory", state);
    }

    private void ComputePageSums()
    {
        _pageSums.Clear();
        var props = typeof(InventoryBatchDto).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        foreach (var key in _summableColumnKeys)
        {
            var prop = props.FirstOrDefault(p => p.Name == key);
            if (prop == null) continue;
            _pageSums[key] = PageSumHelper.SumTruncatedInt(_pageItems, prop);
        }
    }

    private string RenderFooterCell(ColumnDef col)
    {
        return _pageSums.GetValueOrDefault(col.Key, "");
    }
}
