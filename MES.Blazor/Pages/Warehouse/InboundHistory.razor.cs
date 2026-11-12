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

    /// <summary>「物料类型与来源单不一致」的批次 Id 集合：仅这些异常批开放物料类型内联编辑（用于纠正）</summary>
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

    /// <summary>非成品仓库的可编辑字段（Group 3 手工填写 + InboundDate + 关联工单）</summary>
    private static readonly HashSet<string> _editableFieldsAll = new()
    {
        "InboundDate", "LengthStatus", "MinLength", "MaxLength",
        "InitialQuantity", "InitialWeight", "UnitWeight", "Meters",
        "ManufacturingStatus", "ManufacturingStatusAppendix", "LocationArea", "LocationRack", "HeatNo", "Remark",
        "IsLinkedToWorkOrder",
    };

    /// <summary>成品仓库(FG)的可编辑字段：G4 入库计量 + G5 库位管理 + IsLinkedToWorkOrder(仅是→否)</summary>
    private static readonly HashSet<string> _editableFieldsFg = new()
    {
        // G4 入库计量
        "InitialQuantity", "InitialWeight", "UnitWeight", "LengthStatus", "MinLength", "MaxLength", "Meters",
        // G5 库位管理
        "LocationArea", "LocationRack", "Remark",
        // G2 关联工单（仅"是"可改为"否"，不可反向）
        "IsLinkedToWorkOrder",
    };

    /// <summary>在制品库(WIP)的可编辑字段：全字段可更改（除入库号外）</summary>
    private static readonly HashSet<string> _editableFieldsWip = new()
    {
        "InboundDate", "InboundSource", "ProductionBatchNo",
        "MaterialType", "PlantGrade", "Specification", "ActualSpecification",
        "HeatNo", "ManufacturingStatus", "ManufacturingStatusAppendix",
        "LengthStatus", "MinLength", "MaxLength",
        "InitialQuantity", "InitialWeight", "UnitWeight",
        "LocationArea", "LocationRack", "Remark",
    };

    /// <summary>次品库(DEFECT)的可编辑字段：全字段可更改（除入库号外）</summary>
    private static readonly HashSet<string> _editableFieldsDefect = new()
    {
        "InboundDate", "InboundSource", "SourceOrderNo", "ProductionBatchNo", "TagNo",
        "SalesOrderNo", "IsLinkedToWorkOrder", "WorkOrderNo",
        "MaterialType", "PlantGrade", "Specification", "SourceName",
        "HeatNo", "ManufacturingStatus", "ManufacturingStatusAppendix",
        "LengthStatus", "MinLength", "MaxLength",
        "InitialQuantity", "InitialWeight", "UnitWeight",
        "LocationArea", "LocationRack", "Remark",
        "DefectReason", "LiabilityType", "OriginalSupplier", "DefectRemark",
    };

    private bool IsEditable(InventoryBatchDto item, string key)
    {
        // 物料类型：WIP/DEFECT 全字段可改；FG/普通库仅在「与来源单物料类别不一致」时开放纠正
        if (key == "MaterialType")
        {
            if (_lastResolvedWarehouseCode is "WIP" or "DEFECT")
                return true;
            return _materialMismatchBatchIds.Contains(item.Id);
        }

        return _lastResolvedWarehouseCode == "FG"
            ? _editableFieldsFg.Contains(key)
            : _lastResolvedWarehouseCode == "WIP"
                ? _editableFieldsWip.Contains(key)
                : _lastResolvedWarehouseCode == "DEFECT"
                    ? _editableFieldsDefect.Contains(key)
                    : _editableFieldsAll.Contains(key);
    }

    /// <summary>内联编辑中按 item.Id 暂存的入库日期字符串</summary>
    private Dictionary<int, string> _editDateStrings = new();

    /// <summary>进入编辑行时快照的 IsLinkedToWorkOrder 原始值（用于成品仓级联判断）</summary>
    private Dictionary<int, bool> _editIsLinkedToWorkOrder = new();

    /// <summary>进入编辑行时快照的 WorkOrderNo 原始值（「是→否」提醒时展示被清空的工单号）</summary>
    private Dictionary<int, string?> _editWorkOrderNo = new();

    private void ClearEditState()
    {
        _editingRowId = null;
        _editDateStrings.Clear();
        _editIsLinkedToWorkOrder.Clear();
        _editWorkOrderNo.Clear();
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
        "MinLength", "MaxLength", "Meters"
    };
    private static bool IsNumericColumn(ColumnDef col) => _centerColumnKeys.Contains(col.Key);
    private readonly List<(string Value, string Text)> _inboundSourceOptions = new()
    {
        ("Purchase", "外购"),
        ("Subcontract", "委外"),
        ("ProductionInbound", "生产入库"),
        ("InspectionInbound", "检验入库"),
        ("Other", "其它"),
    };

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

    private List<(string Value, string Text)> _materialTypeOptions =>
        GetMaterialTypeOptions();

    // 责任类型下拉（配置表动态加载，失败兜底内置两值）
    private List<(string Value, string Text)> _liabilityTypeOptions = new()
    {
        (LiabilityTypeKeys.FactoryDepartment, DictValueDisplayHelper.GetText(DictValueDefaults.LiabilityTypeKey, LiabilityTypeKeys.FactoryDepartment) ?? ""),
        (LiabilityTypeKeys.OutsourcedPurchase, DictValueDisplayHelper.GetText(DictValueDefaults.LiabilityTypeKey, LiabilityTypeKeys.OutsourcedPurchase) ?? ""),
    };

    private async Task LoadLiabilityTypeOptionsAsync()
    {
        var result = await DictValueDefinitionService.GetEnabledValuesAsync(DictValueDefaults.LiabilityTypeKey);
        if (result.Success && result.Data is { Count: > 0 })
        {
            _liabilityTypeOptions = result.Data
                .Select(t => (t.Value, t.DisplayName))
                .ToList();
        }
    }

    private List<(string Value, string Text)> GetMaterialTypeOptions()
    {
        IEnumerable<MaterialType> types;
        if (!string.IsNullOrEmpty(_lastResolvedWarehouseCode))
        {
            var allowed = MES.Core.Constants.InventoryMaterialTypes.GetAllowedTypes(_lastResolvedWarehouseCode);
            types = allowed ?? DisplayHelper.GetEnumOptions<MaterialType>().Select(o => Enum.Parse<MaterialType>(o.Value));
        }
        else
        {
            types = DisplayHelper.GetEnumOptions<MaterialType>().Select(o => Enum.Parse<MaterialType>(o.Value));
        }
        return types.Select(t => (t.ToString(), DisplayHelper.GetMaterialTypeText(t))).ToList();
    }

    private static List<ColumnDef> GetAllColumnDefs() => new()
    {
        new() { Key = "InventoryBatchNo",             Label = "入库号", SortKey = "InventoryBatchNo", FilterType = "string", Width = "120",
             },

        // ========== 第一组：来源信息 ==========
        new() { Key = "InboundDate",         Label = "入库日期", SortKey = "InboundDate",    IsRequired = true, Width = "120",
             },
        new() { Key = "InboundSource",       Label = "来源类型",     SortKey = "InboundSource", FilterType = "enum", Width = "120",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<InboundSource>(),
             },
        new() { Key = "SourceOrderNo",       Label = "来源单号", SortKey = "SourceOrderNo", FilterType = "string", Width = "180",
             },
        new() { Key = "SourceOrderSequence", Label = "委外序号", SortKey = "SourceOrderSequence", FilterType = null, Width = "65",
             },

        // ========== 第二组：自动填充 ==========
        new() { Key = "MaterialType",        Label = "物料类型", SortKey = "MaterialType", IsRequired = true, FilterType = "string", Width = "130",
             },
        new() { Key = "PlantGrade",          Label = "工厂牌号", SortKey = "PlantGrade",      IsRequired = true, FilterType = "string", Width = "130",
             },
        new() { Key = "Specification",       Label = "名义规格", SortKey = "Specification",   IsRequired = true, FilterType = "string", Width = "160",
             },
        new() { Key = "SourceName",          Label = "来料单位", SortKey = "SourceName", FilterType = "string", Width = "120",
             },
        new() { Key = "IsLinkedToWorkOrder", Label = "关联工单", SortKey = "IsLinkedToWorkOrder", FilterType = "boolean", Width = "120",
            BoolTrueLabel = "是", BoolFalseLabel = "否",
             },
        new() { Key = "WorkOrderNo",         Label = "工单号",   SortKey = "WorkOrderNo", FilterType = "string", Width = "120",
             },

        // ========== 第三组：手工填写 ==========
        new() { Key = "InitialQuantity",     Label = "支数",     SortKey = "InitialQuantity", IsRequired = true, FilterType = null, Width = "90",
             },
        new() { Key = "InitialWeight",       Label = "重量(kg)", SortKey = "InitialWeight",   IsRequired = true, FilterType = null, Width = "120",
             },
        new() { Key = "UnitWeight",          Label = "单支重",   SortKey = "UnitWeight", FilterType = null, Width = "80",
             },
        new() { Key = "LengthStatus",        Label = "长度状态", SortKey = "LengthStatus", FilterType = "enum", Width = "100",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<LengthStatus>(),
             },
        new() { Key = "HeatNo",              Label = "来料原始炉号",     SortKey = "HeatNo", FilterType = "string", Width = "120",
             },
        new() { Key = "ManufacturingStatus",    Label = "制造状态", SortKey = "ManufacturingStatus", FilterType = "enum", Width = "110",
            EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>() },
        new() { Key = "ManufacturingStatusAppendix", Label = "制态附录", SortKey = "ManufacturingStatusAppendix", FilterType = "string", Width = "120" },
        new() { Key = "LocationArea",        Label = "区域", SortKey = "LocationArea", FilterType = "string", Width = "120",
             },
        new() { Key = "LocationRack",        Label = "框架", SortKey = "LocationRack", FilterType = "string", Width = "120",
             },
        new() { Key = "Remark",              Label = "备注", SortKey = "Remark", FilterType = "string", Width = "120",
             },

        // ========== 不通用（各仓库模板控制显隐） ==========
        new() { Key = "SalesOrderNo",        Label = "订单号",   SortKey = "SalesOrderNo", FilterType = "string", Width = "120" },
        new() { Key = "OrderItemIds",        Label = "项次", SortKey = "OrderItemIds", FilterType = "string", Width = "120" },
        new() { Key = "ProductionBatchNo",   Label = "生产批号", SortKey = "ProductionBatchNo", FilterType = "string", Width = "120" },
        new() { Key = "ActualSpecification", Label = "实际规格", SortKey = "ActualSpecification", FilterType = "string", Width = "120" },
        new() { Key = "MinLength",           Label = "最小长度", SortKey = "MinLength", FilterType = null, Width = "80" },
        new() { Key = "MaxLength",           Label = "最大长度", SortKey = "MaxLength", FilterType = null, Width = "80" },
        new() { Key = "CutLengthMatchType",  Label = "符合工单长度", SortKey = "cutlengthmatchtype", FilterType = "enum", Width = "100",
            EnumOptions = DisplayHelper.GetCutLengthMatchOptions() },
        new() { Key = "Meters",              Label = "米数", SortKey = "Meters", FilterType = null, Width = "80" },
        new() { Key = "DefectReason",        Label = "次品原因", SortKey = "DefectReason", FilterType = "string", Width = "120" },
        new() { Key = "LiabilityType",       Label = "责任类型", SortKey = "LiabilityType", FilterType = "string", Width = "120" },
        new() { Key = "OriginalSupplier",    Label = "原始来料", SortKey = "OriginalSupplier", FilterType = "string", Width = "120" },
        new() { Key = "TagNo",               Label = "挂牌号", SortKey = "TagNo", FilterType = "string", Width = "120" },
        new() { Key = "DefectRemark",        Label = "次品备注", SortKey = "DefectRemark", FilterType = "string", Width = "120" },
        new() { Key = "CreatedBy",           Label = "创建人", SortKey = "CreatedBy", FilterType = "string", Width = "100", GroupKey = 8, GroupName = "审计信息", Visible = false },
        new() { Key = "CreatedTime",         Label = "创建时间", SortKey = "CreatedTime", FilterType = "string", Width = "130", GroupKey = 8, GroupName = "审计信息", Visible = false },
        new() { Key = "UpdatedBy",           Label = "更新人", SortKey = "UpdatedBy", FilterType = "string", Width = "100", GroupKey = 8, GroupName = "审计信息", Visible = false },
        new() { Key = "UpdatedTime",         Label = "更新时间", SortKey = "UpdatedTime", FilterType = "string", Width = "130", GroupKey = 8, GroupName = "审计信息", Visible = false },
    };

    private static void ApplyWarehouseDefaults(List<ColumnDef> cols, string whCode)
    {
        foreach (var c in cols)
        {
            c.IsApplicable = true;
            c.Visible = true;
        }

        switch (whCode)
        {
            case "RAW":
                SetNotApplicable(cols, "SalesOrderNo");
                SetNotApplicable(cols, "OrderItemIds");
                SetNotApplicable(cols, "MinLength");
                SetNotApplicable(cols, "MaxLength");
                SetNotApplicable(cols, "CutLengthMatchType");
                SetNotApplicable(cols, "Meters");
                SetNotApplicable(cols, "ActualSpecification");
                SetNotApplicable(cols, "ProductionBatchNo");
                SetNotApplicable(cols, "DefectReason");
                SetNotApplicable(cols, "LiabilityType");
                SetNotApplicable(cols, "OriginalSupplier");
                SetNotApplicable(cols, "TagNo");
                SetNotApplicable(cols, "DefectRemark");
                AssignRawGroups(cols);
                break;
            case "FG":
                {
                    SetNotApplicable(cols, "DefectReason");
                    SetNotApplicable(cols, "LiabilityType");
                    SetNotApplicable(cols, "OriginalSupplier");
                    SetNotApplicable(cols, "TagNo");
                    SetNotApplicable(cols, "DefectRemark");
                    SetNotApplicable(cols, "SourceOrderSequence");
                    // 项次序号列：成品/缺陷类型无有效项次关联，标记不适用
                    SetNotApplicable(cols, "OrderItemIds");
                    AssignFgGroups(cols);
                    break;
                }
            case "DEFECT":
                SetNotApplicable(cols, "Meters");
                SetNotApplicable(cols, "ActualSpecification");
                SetNotApplicable(cols, "SourceOrderSequence");
                SetNotApplicable(cols, "CutLengthMatchType");
                // 项次序号列：成品/缺陷类型无有效项次关联，标记不适用
                SetNotApplicable(cols, "OrderItemIds");
                AssignDefectGroups(cols);
                break;
            case "WIP":
                SetNotApplicable(cols, "SourceName");
                SetNotApplicable(cols, "IsLinkedToWorkOrder");
                SetNotApplicable(cols, "WorkOrderNo");
                SetNotApplicable(cols, "SalesOrderNo");
                SetNotApplicable(cols, "OrderItemIds");
                SetNotApplicable(cols, "DefectReason");
                SetNotApplicable(cols, "LiabilityType");
                SetNotApplicable(cols, "OriginalSupplier");
                SetNotApplicable(cols, "TagNo");
                SetNotApplicable(cols, "DefectRemark");
                SetNotApplicable(cols, "Meters");
                SetNotApplicable(cols, "SourceOrderNo");
                SetNotApplicable(cols, "SourceOrderSequence");
                SetNotApplicable(cols, "CutLengthMatchType");
                AssignWipGroups(cols);
                break;
        }

        // 审计字段列独立成组，始终默认隐藏（用户可手动开启）
        foreach (var c in cols)
        {
            if (c.Key is "CreatedBy" or "CreatedTime" or "UpdatedBy" or "UpdatedTime")
                c.Visible = false;
        }

        // 按分组排序以确保表格列顺序与分组一致
        SortByGroup(cols);
    }

    private static void SortByGroup(List<ColumnDef> cols)
    {
        var sorted = cols.OrderBy(c => c.GroupKey ?? int.MaxValue).ToList();
        cols.Clear();
        cols.AddRange(sorted);
    }

    private static void SetNotApplicable(List<ColumnDef> cols, string key)
    {
        var c = cols.FirstOrDefault(x => x.Key == key);
        if (c != null)
        {
            c.IsApplicable = false;
            c.Visible = false;
        }
    }

    private static void AssignRawGroups(List<ColumnDef> cols)
    {
        SetGroup(cols, "InventoryBatchNo", 1, "来源信息");
        SetGroup(cols, "InboundDate", 1, "来源信息");
        SetGroup(cols, "InboundSource", 1, "来源信息");
        SetGroup(cols, "SourceOrderNo", 1, "来源信息");
        SetGroup(cols, "SourceOrderSequence", 1, "来源信息");
        SetGroup(cols, "MaterialType", 2, "自动填充");
        SetGroup(cols, "PlantGrade", 2, "自动填充");
        SetGroup(cols, "Specification", 2, "自动填充");
        SetGroup(cols, "SourceName", 2, "自动填充");
        SetGroup(cols, "IsLinkedToWorkOrder", 2, "自动填充");
        SetGroup(cols, "WorkOrderNo", 2, "自动填充");
        SetGroup(cols, "InitialQuantity", 3, "手工填写");
        SetGroup(cols, "InitialWeight", 3, "手工填写");
        SetGroup(cols, "UnitWeight", 3, "手工填写");
        SetGroup(cols, "LengthStatus", 3, "手工填写");
        SetGroup(cols, "HeatNo", 3, "手工填写");
        SetGroup(cols, "ManufacturingStatus", 3, "手工填写");
        SetGroup(cols, "ManufacturingStatusAppendix", 3, "手工填写");
        SetGroup(cols, "LocationArea", 3, "手工填写");
        SetGroup(cols, "LocationRack", 3, "手工填写");
        SetGroup(cols, "Remark", 3, "手工填写");
    }

    private static void AssignFgGroups(List<ColumnDef> cols)
    {
        SetGroup(cols, "InventoryBatchNo", 1, "来源信息");
        SetGroup(cols, "InboundDate", 1, "来源信息");
        SetGroup(cols, "InboundSource", 1, "来源信息");
        SetGroup(cols, "SourceOrderNo", 1, "来源信息");
        SetGroup(cols, "ProductionBatchNo", 1, "来源信息");
        SetGroup(cols, "SalesOrderNo", 2, "订单信息");
        SetGroup(cols, "OrderItemIds", 2, "订单信息");
        SetGroup(cols, "WorkOrderNo", 2, "订单信息");
        SetGroup(cols, "IsLinkedToWorkOrder", 2, "订单信息");
        SetGroup(cols, "MaterialType", 3, "物料信息");
        SetGroup(cols, "PlantGrade", 3, "物料信息");
        SetGroup(cols, "Specification", 3, "物料信息");
        SetGroup(cols, "ActualSpecification", 4, "入库计量");
        SetGroup(cols, "SourceName", 3, "物料信息");
        SetGroup(cols, "HeatNo", 3, "物料信息");
        SetGroup(cols, "ManufacturingStatus", 3, "物料信息");
        SetGroup(cols, "ManufacturingStatusAppendix", 3, "物料信息");
        SetGroup(cols, "InitialQuantity", 4, "入库计量");
        SetGroup(cols, "InitialWeight", 4, "入库计量");
        SetGroup(cols, "UnitWeight", 4, "入库计量");
        SetGroup(cols, "LengthStatus", 4, "入库计量");
        SetGroup(cols, "Meters", 4, "入库计量");
        SetGroup(cols, "MinLength", 4, "入库计量");
        SetGroup(cols, "MaxLength", 4, "入库计量");
        SetGroup(cols, "CutLengthMatchType", 4, "入库计量");
        SetGroup(cols, "LocationArea", 5, "库位管理");
        SetGroup(cols, "LocationRack", 5, "库位管理");
        SetGroup(cols, "Remark", 5, "库位管理");
    }

    private static void AssignWipGroups(List<ColumnDef> cols)
    {
        SetGroup(cols, "InventoryBatchNo", 1, "来源信息");
        SetGroup(cols, "InboundDate", 1, "来源信息");
        SetGroup(cols, "InboundSource", 1, "来源信息");
        SetGroup(cols, "ProductionBatchNo", 1, "来源信息");
        SetGroup(cols, "MaterialType", 2, "物料信息");
        SetGroup(cols, "PlantGrade", 2, "物料信息");
        SetGroup(cols, "Specification", 2, "物料信息");
        SetGroup(cols, "ActualSpecification", 2, "物料信息");
        SetGroup(cols, "HeatNo", 2, "物料信息");
        SetGroup(cols, "ManufacturingStatus", 2, "物料信息");
        SetGroup(cols, "ManufacturingStatusAppendix", 2, "物料信息");
        SetGroup(cols, "LengthStatus", 3, "长度信息");
        SetGroup(cols, "MinLength", 3, "长度信息");
        SetGroup(cols, "MaxLength", 3, "长度信息");
        SetGroup(cols, "InitialQuantity", 4, "库存计量");
        SetGroup(cols, "InitialWeight", 4, "库存计量");
        SetGroup(cols, "UnitWeight", 4, "库存计量");
        SetGroup(cols, "LocationArea", 5, "库位管理");
        SetGroup(cols, "LocationRack", 5, "库位管理");
        SetGroup(cols, "Remark", 5, "库位管理");
    }

    private static void AssignDefectGroups(List<ColumnDef> cols)
    {
        SetGroup(cols, "InventoryBatchNo", 1, "来源信息");
        SetGroup(cols, "InboundDate", 1, "来源信息");
        SetGroup(cols, "InboundSource", 1, "来源信息");
        SetGroup(cols, "SourceOrderNo", 1, "来源信息");
        SetGroup(cols, "ProductionBatchNo", 1, "来源信息");
        SetGroup(cols, "TagNo", 1, "来源信息");
        SetGroup(cols, "SalesOrderNo", 2, "订单信息");
        SetGroup(cols, "OrderItemIds", 2, "订单信息");
        SetGroup(cols, "IsLinkedToWorkOrder", 2, "订单信息");
        SetGroup(cols, "WorkOrderNo", 2, "订单信息");
        SetGroup(cols, "MaterialType", 3, "物料信息");
        SetGroup(cols, "PlantGrade", 3, "物料信息");
        SetGroup(cols, "Specification", 3, "物料信息");
        SetGroup(cols, "SourceName", 3, "物料信息");
        SetGroup(cols, "HeatNo", 3, "物料信息");
        SetGroup(cols, "ManufacturingStatus", 3, "物料信息");
        SetGroup(cols, "ManufacturingStatusAppendix", 3, "物料信息");
        SetGroup(cols, "LengthStatus", 4, "长度信息");
        SetGroup(cols, "MinLength", 4, "长度信息");
        SetGroup(cols, "MaxLength", 4, "长度信息");
        SetGroup(cols, "InitialQuantity", 5, "库存计量");
        SetGroup(cols, "InitialWeight", 5, "库存计量");
        SetGroup(cols, "UnitWeight", 5, "库存计量");
        SetGroup(cols, "LocationArea", 6, "库位管理");
        SetGroup(cols, "LocationRack", 6, "库位管理");
        SetGroup(cols, "Remark", 6, "库位管理");
        SetGroup(cols, "DefectReason", 7, "次品信息");
        SetGroup(cols, "LiabilityType", 7, "次品信息");
        SetGroup(cols, "OriginalSupplier", 7, "次品信息");
        SetGroup(cols, "DefectRemark", 7, "次品信息");
    }

    private static void SetGroup(List<ColumnDef> cols, string key, int groupKey, string groupName)
    {
        var c = cols.FirstOrDefault(x => x.Key == key);
        if (c != null)
        {
            c.GroupKey = groupKey;
            c.GroupName = groupName;
        }
    }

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

    private static int GetColWidth(string key) => key switch
    {
        "SourceOrderNo" => 180,
        "SourceOrderSequence" => 65,
        "InitialQuantity" => 90,
        "InitialWeight" => 120,
        "UnitWeight" => 80,
        "LengthStatus" => 100,
        "InboundDate" => 120,
        "Specification" => 160,
        "MaterialType" => 130,
        "PlantGrade" => 130,
        "HeatNo" => 140,
        "ManufacturingStatus" => 110,
        "ManufacturingStatusAppendix" => 120,
        "InventoryBatchNo" => 120,
        _ => 120
    };

    // ========== 列选择操作 ==========

    private async Task OnColumnToggle(ColumnDef col)
    {
        await SaveColumnPrefs();
    }

    private async Task SaveColumnPrefs()
    {
        var whCode = Code?.ToUpperInvariant() ?? "";
        await ColumnPrefs.SaveAsync("inbound_history", whCode, _allColumns);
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

        // IsLinkedToWorkOrder 列显示中文
        if (_filterContextOptions.TryGetValue("IsLinkedToWorkOrder", out var linkedOptions))
        {
            foreach (var opt in linkedOptions)
            {
                opt.Display = opt.Value == "True" ? "是" : "否";
            }
        }

        // MaterialType 列显示中文
        if (_filterContextOptions.TryGetValue("MaterialType", out var mtOptions))
        {
            foreach (var opt in mtOptions)
            {
                opt.Display = DisplayHelper.GetMaterialTypeText(opt.Value);
            }
        }

        // LiabilityType 列显示中文（配置表优先，兜底 LiabilityTypeKeys）
        if (_filterContextOptions.TryGetValue("LiabilityType", out var liabOptions))
        {
            foreach (var opt in liabOptions)
            {
                opt.Display = DictValueDisplayHelper.GetText(DictValueDefaults.LiabilityTypeKey, opt.Value) ?? opt.Value;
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

        // 按仓库代码过滤 MaterialType 筛选选项（仅显示该仓库允许的物料类型）
        if (!string.IsNullOrEmpty(_lastResolvedWarehouseCode) &&
            _filterContextOptions.TryGetValue("MaterialType", out var materialOptions))
        {
            var allowedTypes = MES.Core.Constants.InventoryMaterialTypes.GetAllowedTypes(_lastResolvedWarehouseCode);
            if (allowedTypes != null)
            {
                var allowedTypeNames = allowedTypes.Select(t => t.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                materialOptions.RemoveAll(opt => !allowedTypeNames.Contains(opt.Value));
            }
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
        "MaterialType" => "select",
        "LiabilityType" => "select",
        "ManufacturingStatus" => "select",
        "ManufacturingStatusAppendix" => "select",
        "IsLinkedToWorkOrder" => "bool",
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
                    "MaterialType" => _materialTypeOptions,
                    "LiabilityType" => _liabilityTypeOptions,
                    "ManufacturingStatus" => _deliveryStateOptions,
                    "ManufacturingStatusAppendix" => _statusAppendixOptions,
                    _ => _inboundSourceOptions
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

            case "bool":
                // 所有仓库均允许「是⇄否」；点击「是」时按来源即时匹配回填工单号+订单号
                builder.OpenComponent<MudSwitch<bool>>(0);
                builder.AddAttribute(1, "Dense", true);
                builder.AddAttribute(2, "Color", Color.Primary);
                builder.AddAttribute(3, "Value", item.IsLinkedToWorkOrder);
                builder.AddAttribute(4, "ValueChanged", EventCallback.Factory.Create<bool>(this, async v =>
                {
                    if (v == item.IsLinkedToWorkOrder) return;
                    if (v)
                    {
                        // 否→是：按来源匹配回填；匹配不到则回弹保持「否」
                        var ok = await TryResolveLinkedWorkOrderAsync(item);
                        if (!ok)
                        {
                            item.IsLinkedToWorkOrder = false;
                            StateHasChanged();
                        }
                    }
                    else
                    {
                        // 是→否：清空工单关联字段
                        item.IsLinkedToWorkOrder = false;
                        item.WorkOrderNo = null;
                        item.SalesOrderNo = null;
                        item.OrderItemIds = null;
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
            case "MaterialType":
                builder.AddContent(0, DisplayHelper.GetMaterialTypeText(item.MaterialType));
                break;
            case "PlantGrade":
                builder.AddContent(0, item.PlantGrade);
                break;
            case "Specification":
                builder.AddContent(0, item.Specification);
                break;
            case "SourceName":
                builder.AddContent(0, TruncateText(item.SourceName));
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
            case "IsLinkedToWorkOrder":
                builder.OpenComponent<MudChip>(0);
                builder.AddAttribute(1, "Size", Size.Small);
                builder.AddAttribute(2, "Color", item.IsLinkedToWorkOrder ? Color.Success : Color.Default);
                builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, DisplayHelper.GetYesNoText(item.IsLinkedToWorkOrder))));
                builder.CloseComponent();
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
            case "CutLengthMatchType":
                if (item.CutLengthMatchType.HasValue)
                {
                    builder.OpenComponent<MudChip>(0);
                    builder.AddAttribute(1, "Size", Size.Small);
                    builder.AddAttribute(2, "Color", DisplayHelper.GetCutLengthMatchColor(item.CutLengthMatchType.Value));
                    builder.AddAttribute(3, "ChildContent", (RenderFragment)(b2 => b2.AddContent(0, item.CutLengthMatchTypeDisplay)));
                    builder.CloseComponent();
                }
                break;
            case "LiabilityType":
                if (!string.IsNullOrEmpty(item.LiabilityType))
                    builder.AddContent(0, DictValueDisplayHelper.GetText(DictValueDefaults.LiabilityTypeKey, item.LiabilityType) ?? item.LiabilityType);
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
        _editIsLinkedToWorkOrder[item.Id] = item.IsLinkedToWorkOrder;
        _editWorkOrderNo[item.Id] = item.WorkOrderNo;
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
        "MaterialType" => item.MaterialType.ToString(),
        "InboundSource" => item.InboundSource.ToString(),
        "SourceName" => item.SourceName,
        "HeatNo" => item.HeatNo,
        "PlantGrade" => item.PlantGrade,
        "Specification" => item.Specification,
        "LengthStatus" => item.LengthStatus?.ToString(),
        "ManufacturingStatus" => item.ManufacturingStatus?.ToString(),
        "ManufacturingStatusAppendix" => item.ManufacturingStatusAppendix,
        "LocationArea" => item.LocationArea,
        "LocationRack" => item.LocationRack,
        "Remark" => item.Remark,
        "ActualSpecification" => item.ActualSpecification,
        "ProductionBatchNo" => item.ProductionBatchNo,
        "DefectReason" => item.DefectReason,
        "LiabilityType" => item.LiabilityType,
        "OriginalSupplier" => item.OriginalSupplier,
        "TagNo" => item.TagNo,
        "DefectRemark" => item.DefectRemark,
        "WorkOrderNo" => item.WorkOrderNo,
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
            case "MaterialType": item.MaterialType = !string.IsNullOrEmpty(value) ? Enum.Parse<MaterialType>(value) : default; break;
            case "InboundSource": item.InboundSource = Enum.Parse<InboundSource>(value ?? "Purchase"); break;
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
            case "DefectReason": item.DefectReason = value; break;
            case "LiabilityType": item.LiabilityType = value; break;
            case "OriginalSupplier": item.OriginalSupplier = value; break;
            case "TagNo": item.TagNo = value; break;
            case "DefectRemark": item.DefectRemark = value; break;
            case "WorkOrderNo": item.WorkOrderNo = value; break;
            case "SalesOrderNo": item.SalesOrderNo = value; break;
            case "OrderItemIds": item.OrderItemIds = value; break;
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

        // 加载责任类型下拉选项（配置表驱动，失败兜底内置两值）
        await LoadLiabilityTypeOptionsAsync();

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
        var saved = await ColumnPrefs.LoadAsync("inbound_history", whCode);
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

        if (!string.IsNullOrEmpty(_lastResolvedWarehouseCode))
        {
            var allowed = MES.Core.Constants.InventoryMaterialTypes.GetAllowedTypes(_lastResolvedWarehouseCode);
            if (allowed != null && !allowed.Contains(item.MaterialType))
                errors.Add($"物料「{DisplayHelper.GetMaterialTypeText(item.MaterialType)}」不属于当前仓库({_lastResolvedWarehouseCode})允许的物料类型");
        }

        if (_lastResolvedWarehouseCode == "DEFECT" && string.IsNullOrEmpty(item.DefectReason))
            errors.Add("次品原因必填");
        if (_lastResolvedWarehouseCode == "DEFECT" && string.IsNullOrEmpty(item.LiabilityType))
            errors.Add("责任类型必填");

        // 长度值逻辑验证（仅 FG 成品库进库强制；其它仓库不强制必填最小/最大长度，2026-09-08）
        var minLenApplicable = _allColumns.FirstOrDefault(c => c.Key == "MinLength")?.IsApplicable ?? false;
        if (item.LengthStatus.HasValue && minLenApplicable
            && _lastResolvedWarehouseCode == "FG")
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

        // 「关联工单」由是改为否：仅当来源单当前仍关联工单时才提醒（来源单的工单确实已取消 → 不提醒）
        var originalLinkedForUnlink = _editIsLinkedToWorkOrder.GetValueOrDefault(item.Id);
        var originalWorkOrderNo = _editWorkOrderNo.GetValueOrDefault(item.Id);
        if (originalLinkedForUnlink
            && !item.IsLinkedToWorkOrder
            && !string.IsNullOrEmpty(originalWorkOrderNo)
            && !string.IsNullOrEmpty(item.SourceOrderNo)
            && (item.InboundSource == InboundSource.Purchase || item.InboundSource == InboundSource.Subcontract))
        {
            var linkValidation = await InventoryService.ValidateSourceOrderAsync(
                item.SourceOrderNo!, item.InboundSource.ToString(), item.SourceOrderSequence);
            // 来源单查不到 / 校验失败 / 当前工单号为空 → 视为工单确已取消，无需提醒
            var sourceWorkOrderNo = linkValidation.Success ? linkValidation.Data?.ExpectedWorkOrderNo : null;
            if (!string.IsNullOrEmpty(sourceWorkOrderNo))
            {
                var unlinkDialog = await DialogService.ShowAsync<ConfirmDialog>("解除工单关联提醒", new DialogParameters
                {
                    { "ContentText", $"入库号「{item.InventoryBatchNo}」原关联工单「{originalWorkOrderNo}」。\n来源单「{item.SourceOrderNo}」当前仍关联工单「{sourceWorkOrderNo}」。\n\n改为「否」将清空本行的工单号、订单号、项次。\n若为误操作，请点「取消」回到编辑状态，再将「关联工单」改回「是」。\n\n是否继续保存？" },
                    { "ConfirmText", "继续保存" },
                    { "Color", Color.Warning }
                });
                var unlinkResult = await unlinkDialog.Result;
                if (unlinkResult == null || unlinkResult.Canceled)
                    return;
            }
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

            if (_lastResolvedWarehouseCode != "FG")
            {
                // 非成品仓额外发送：入库日期、炉号、制造状态、制态附录
                request.InboundDate = parsedDate;
                request.HeatNo = string.IsNullOrEmpty(item.HeatNo) ? null : item.HeatNo;
                request.ManufacturingStatus = item.ManufacturingStatus;
                request.ManufacturingStatusAppendix = string.IsNullOrEmpty(item.ManufacturingStatusAppendix) ? null : item.ManufacturingStatusAppendix;
            }

            // 物料类型：仅当前行开放编辑时回传（WIP/DEFECT 全可改；FG/普通库仅异常批可纠正），
            // 后端硬校验会强制其必须等于来源单物料类别
            if (IsEditable(item, "MaterialType"))
                request.MaterialType = item.MaterialType;

            // IsLinkedToWorkOrder 级联
            var originalLinked = _editIsLinkedToWorkOrder.GetValueOrDefault(item.Id);
            if (originalLinked && !item.IsLinkedToWorkOrder)
            {
                request.IsLinkedToWorkOrder = false;

                if (_lastResolvedWarehouseCode == "FG")
                {
                    request.WorkOrderNo = string.Empty;
                    request.SalesOrderNo = string.Empty;
                    request.OrderItemIds = string.Empty;
                    request.MaterialType = MaterialType.Finished;
                }
                else if (_lastResolvedWarehouseCode == "RAW")
                {
                    request.WorkOrderNo = string.Empty;
                    // 原料库不触发物料名称变更
                }
            }
            else if (!originalLinked && item.IsLinkedToWorkOrder)
            {
                // 否→是：发送按来源匹配回填的工单号+订单号（非空才发送，避免覆盖其它显式值）
                request.IsLinkedToWorkOrder = true;
                if (!string.IsNullOrEmpty(item.WorkOrderNo)) request.WorkOrderNo = item.WorkOrderNo;
                if (!string.IsNullOrEmpty(item.SalesOrderNo)) request.SalesOrderNo = item.SalesOrderNo;
                if (!string.IsNullOrEmpty(item.OrderItemIds)) request.OrderItemIds = item.OrderItemIds;
                // FG 关联工单时联动物料为「成品」
                if (_lastResolvedWarehouseCode == "FG")
                    request.MaterialType = MaterialType.Finished;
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
            // 物料类型纠错开放范围（方案 C）：仅扫描判定「物料类型与来源单不一致」的批次可改
            _materialMismatchBatchIds = _sourceOrderChangedBatches
                .Where(x => x.IsMaterialTypeMismatch)
                .Select(x => x.BatchId)
                .ToHashSet();
        }
    }

    /// <summary>
    /// 点击「关联工单=是」：按批次来源（采购单号/委外单号+序号/生产批号）即时解析并回填
    /// 工单号+订单号；来源单未关联工单或匹配失败时提示并返回 false（开关回弹保持「否」）
    /// </summary>
    private async Task<bool> TryResolveLinkedWorkOrderAsync(InventoryBatchDto item)
    {
        var result = await InventoryService.ResolveLinkedWorkOrderAsync(item.Id);
        if (result.Success && result.Data != null && !string.IsNullOrEmpty(result.Data.ExpectedWorkOrderNo))
        {
            item.WorkOrderNo = result.Data.ExpectedWorkOrderNo;
            item.SalesOrderNo = result.Data.SalesOrderNo;
            item.OrderItemIds = result.Data.OrderItemIds;
            item.IsLinkedToWorkOrder = true;
            // FG 关联工单时联动物料为「成品」（与入库/是→否反向口径一致）
            if (_lastResolvedWarehouseCode == "FG")
                item.MaterialType = MaterialType.Finished;
            return true;
        }

        var msg = result.Success
            ? (result.Data != null && result.Data.Warnings.Count > 0
                ? string.Join("；", result.Data.Warnings)
                : "该来源单未关联工单，无法匹配")
            : (result.Message ?? "解析关联工单失败");
        Snackbar.Add(msg, Severity.Warning);
        return false;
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
            decimal sum = 0;
            foreach (var item in _pageItems)
            {
                var val = prop.GetValue(item);
                if (val == null) continue;
                sum += Convert.ToDecimal(val);
            }
            _pageSums[key] = ((int)sum).ToString();
        }
    }

    private string RenderFooterCell(ColumnDef col)
    {
        return _pageSums.GetValueOrDefault(col.Key, "");
    }
}
