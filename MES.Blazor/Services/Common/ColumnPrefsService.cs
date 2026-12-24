using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Blazored.LocalStorage;
using MES.Core.Models;

namespace MES.Blazor.Services;

/// <summary>
/// 列定义（用于列选择器）
/// </summary>
public class ColumnDef
{
    [JsonPropertyName("k")]
    public string Key { get; set; } = "";
    [JsonPropertyName("l")]
    public string Label { get; set; } = "";

    /// <summary>
    /// 表头多行显示（按顺序逐行渲染，用于压缩过宽的表头列；不影响列选择器显示的 Label）。
    /// 为空则按 Label 单行渲染。不序列化到 localStorage。
    /// </summary>
    [JsonIgnore]
    public string[]? HeaderLines { get; set; }
    [JsonPropertyName("v")]
    public bool Visible { get; set; } = true;

    /// <summary>
    /// 排序字段名（null表示不可排序）
    /// </summary>
    [JsonIgnore]
    public string? SortKey { get; set; }

    /// <summary>
    /// 是否适用于当前仓库类型（仓库固有属性，不序列化到 localStorage）
    /// </summary>
    [JsonIgnore]
    public bool IsApplicable { get; set; } = true;

    /// <summary>
    /// 是否为公共字段（新增行时自动从上一行复制，不序列化到 localStorage）
    /// </summary>
    [JsonIgnore]
    public bool IsCommon { get; set; }

    /// <summary>
    /// 是否为必填字段（数据保留；方案 A 后展示层列表页不渲染红色星号，双态页仅编辑态渲染，新建/编辑页/弹窗硬编码星号；不序列化到 localStorage）
    /// </summary>
    [JsonIgnore]
    public bool IsRequired { get; set; }

    /// <summary>
    /// 默认列宽（px）。渲染为 width（偏好宽度，列多时仍可自动压缩不横向滚动），用户可通过 UserWidth 覆写。
    /// </summary>
    [JsonIgnore]
    public string? Width { get; set; }

    /// <summary>
    /// 用户覆写的列宽（px，持久化到 localStorage）；空/null 表示使用默认 Width。
    /// 允许低于默认值（下限为内容 min-content）。
    /// </summary>
    [JsonPropertyName("w")]
    public string? UserWidth { get; set; }

    /// <summary>
    /// 有效列宽（px 字符串）：用户覆写优先，否则默认 Width（无 Width 时取 ColumnWidthDefaults）
    /// </summary>
    public string? GetEffectiveWidth()
    {
        if (!string.IsNullOrWhiteSpace(UserWidth))
            return UserWidth.Trim();
        var w = string.IsNullOrWhiteSpace(Width)
            ? (ColumnWidthDefaults.TryGetPx(Key, out var dp) ? dp.ToString(CultureInfo.InvariantCulture) : null)
            : Width.Trim();
        return w;
    }

    /// <summary>
    /// 有效列宽数值（px），无有效宽度时返回 fallbackPx
    /// </summary>
    public int GetEffectiveWidthPx(int fallbackPx = 0)
    {
        var w = GetEffectiveWidth();
        return int.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out var px) && px > 0
            ? px
            : fallbackPx;
    }

    /// <summary>
    /// 默认列宽数值（px，忽略 UserWidth）：默认 Width（无 Width 时取 ColumnWidthDefaults）；无有效宽度返回 0
    /// </summary>
    public int GetDefaultWidthPx()
    {
        var w = string.IsNullOrWhiteSpace(Width)
            ? (ColumnWidthDefaults.TryGetPx(Key, out var dp) ? dp.ToString(CultureInfo.InvariantCulture) : null)
            : Width.Trim();
        return int.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) && result > 0
            ? result
            : 0;
    }

    /// <summary>
    /// 生成 th/td 的 width 样式串（偏好宽度，可被表格自动压缩）；无有效宽度时使用 fallbackPx，仍为 0 则返回 null
    /// </summary>
    public string? GetWidthStyle(int fallbackPx = 0)
    {
        var w = GetEffectiveWidth();
        if (!string.IsNullOrWhiteSpace(w))
            return $"width:{w}px;";
        return fallbackPx > 0 ? $"width:{fallbackPx}px;" : null;
    }

    /// <summary>
    /// 全局数值列 key 集合（OrdinalIgnoreCase）：数值型列统一居中对齐，文本/日期型靠左。
    /// 覆盖计算列与无 FilterType 的数值列；新增数值列若未标 FilterType="number"，在此补一个 key 即可。
    /// </summary>
    private static readonly HashSet<string> NumericColumnKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "ActualOut", "ActualOutboundWeight", "AdditionalFinalInspection", "Al", "AlMax", "AlMin", "Aluminum",
        "AnalysisCount", "Arrived", "ArrivedPendingOutWeight", "ArrivedQuantity", "ArrivedTotalWeight",
        "AttachmentCount", "AttentionProcessSectionSequence", "BudgetSurplus", "C", "CapacityWorkDays",
        "Carbon", "Chromium", "CMax", "CMin", "ColdDraw", "ColdRoll110", "ColdRoll20", "ColdRoll30",
        "ColdRoll50", "ColdRoll60", "ColdRoll90", "CompletionGoal", "ConcessionQuantity", "contractweight",
        "ConvertedFinishedDefectQty", "ConvertedFinishedDefectWeight", "Copper", "CorrosionRate", "Cr",
        "CriticalExemptTransferQty", "CriticalExemptTransferRatio", "CriticalExemptTransferWeight",
        "CriticalInboundQty", "CriticalInboundRatio", "CriticalInboundWeight", "CrMax", "CrMin", "Cu", "CuMax",
        "CuMin", "CurrentValidQty", "CurrentValidWeight", "CutBatchActualQty", "CutBatchCount", "CutBatchSurplus",
        "CutBatchTheoreticalQty", "CutLineCount", "CutLines", "CutQuantity", "CutSurplus", "DailyOutput",
        "DailyOutputTons", "DaysDiffFromDelivery", "DefectiveQuantity", "DefectiveWeight", "DefectQuantity",
        "DefectTotalQuantity", "DeliveredFinishedSummary", "Density", "DisplayOrder", "DivertedInputRate",
        "EffectiveInboundRatio", "Elongation", "EstimatedDailyOutput", "EstimatedInputRatio", "ExecutionSequence",
        "Fe", "FeMax", "FeMin", "FerriteContent", "FinalGaugeLength", "FinalInspectionDefectQty", "FinalWeight",
        "FinishedCutLength", "FinishedInboundWeight", "FinishedOutboundWeight", "FinishedStockWeight",
        "FinishInWeight", "FinishNonPickOutWeight", "FinishOrderWeight", "FinishOutOtherUnopenedWeight",
        "FinishOutOtherUsedWeight", "FinishOutSelfUnopenedWeight", "FinishOutSelfUsedWeight", "FinishOutWeight",
        "FinishPendingOutWeight", "FinishPendingPurchaseWeight", "FinishPendingWeight", "FinishPlanWeight",
        "FlaredDiameter", "FlaringRate", "FlatteningGap", "FlowIncompleteBatchCount", "FlowMaxRemainingWorkDays",
        "FlowOutputRatio", "FlowTotalBatchCount", "HoldTime", "InboundQuantity", "InboundSurplus",
        "IncomingQuantity", "IncomingQuantityStr", "IncomingWeight", "IncomingWeightStr",
        "InitialQuantity", "InitialWeight", "InProcessRepair",
        "inputmultiple", "InputMultiple", "InputOutputRatio", "InputQuantity", "InputWeight", "inquantity",
        "InspectionCycleDays", "InspectionQuantity", "InventoryOutSelfUsedWeight", "InventoryOutUnopenedWeight",
        "inweight", "Iron",
        "ItemCount", "LD15", "LD50", "Length", "Manganese", "MaterialPlanRate", "MaxBatchRemainingWorkDays",
        "MaintCycleDays", "maxlength", "MaxLength", "MaxMachines", "MaxPitDepth", "MaxStandardCycle", "meters", "Meters",
        "minlength", "MinLength", "MinMachines", "MinOuterDiameter", "Mn", "MnMax", "MnMin", "Mo", "Molybdenum",
        "MoMax", "MoMin", "N", "Nb", "NbMax", "NbMin", "Ni", "Nickel", "NiMax", "NiMin", "Niobium", "Nitrogen",
        "NMax", "NMin", "NonPickOutTotalWeight", "NonTargetFinishedSummary", "NonTargetRecovered",
        "OrderedPendingWeight", "OrderExemptTransferQty", "OrderExemptTransferRatio", "OrderExemptTransferWeight",
        "OrderInboundQty", "OrderInboundRatio", "OrderInboundWeight", "OriginalGaugeLength",
        "OtherInventoryUnopenedWeight", "OtherInventoryUsedWeight", "OtherSplitInputWeight", "OutboundMeters",
        "OutboundQuantity", "OutboundWeight", "outerdiameter", "outerdiameternegative", "OuterDiameterNegative",
        "outerdiameterpositive", "OuterDiameterPositive", "OutOtherUnopenedTotalWeight", "OutOtherUsedTotalWeight",
        "outquantity", "OutQuantity", "OutSelfUnopenedTotalWeight", "OutSelfUsedTotalWeight", "outweight",
        "OutWeight", "OwnedCount", "P", "Pending", "PendingCutBatchCount", "PendingCutBatchQty",
        "PendingInputTotalWeight", "PendingReturnSummary", "Phosphorus", "PiercingNonPickOutWeight",
        "PiercingOutOtherUnopenedWeight", "PiercingOutOtherUsedWeight", "PiercingOutSelfUnopenedWeight",
        "PiercingOutSelfUsedWeight", "PiercingOutWeight", "PiercingPendingOutsourceWeight",
        "PiercingPendingOutWeight", "PiercingPlanWeight", "PiercingSubInWeight", "PiercingSubOutWeight",
        "PiercingSubPendingWeight", "PipeBending", "PipeCorrugating", "PipeFinning", "PlanCompletionGoal",
        "PlannedQuantity", "PlanOrderedWeight", "PlanTotalWeight", "PMax", "PMin", "PostCutQuantity",
        "PreLossOutputQty", "PREN", "PRENMin", "Pressure", "ProcessInspectionDefectQty", "processtotalamount",
        "ProcessTotalAmount", "processunitprice", "ProcessUnitPrice", "ProductionRatio", "ProductUnitWeight",
        "QualifiedQuantity", "QualifiedSurplus", "quantity", "Quantity", "RawWeight", "RealtimeInboundRate",
        "RealtimeOutputQty", "RealtimePreLossOutputQty", "RealtimePreLossQty", "RealtimeTheoreticalDefectQty",
        "RealtimeTheoreticalDefectWeight", "RealtimeTheoreticalOutputQty", "RealtimeTheoreticalOutputWeight",
        "Received", "ReceivedIncomingSummary", "receivedquantity", "receivedweight", "RecoveryQuantity",
        "RecoveryWeight", "RemainderOutboundSummary", "RemainingMeters", "RemainingQuantity", "RemainingWeight",
        "RemainingWorkDays", "RequiredDeliveryRate", "RequiredDeliveryRateStr", "requiredquantity", "RequiredQuantity",
        "RequiredRecoveryRate", "requiredweight", "RequiredWeight", "Returned", "returnedquantity",
        "ReturnedQuantity", "returnedweight", "ReturnedWeight", "returnquantity", "ReturnQuantity",
        "RoughTubeProcessing", "S", "SampleCount", "SampleNo", "SemiInWeight", "SemiNonPickOutWeight",
        "SemiOrderWeight", "SemiOutOtherUnopenedWeight", "SemiOutOtherUsedWeight", "SemiOutSelfUnopenedWeight",
        "SemiOutSelfUsedWeight", "SemiOutWeight", "SemiPendingOutWeight", "SemiPendingPurchaseWeight",
        "SemiPendingWeight", "SemiPlanWeight", "SendQuantity", "SendWeight", "Seq", "sequence", "Sequence",
        "SequenceDiff", "SequenceNumber", "ShippedDone", "ShippedOther", "Si", "Silicon", "SiMax", "SiMin",
        "SMax", "SMin", "SortOrder", "SourceOrderSequence", "SourceUnitWeight", "SplitInputWeight",
        "StandardDays", "StockDone", "StockOther", "SubInspMadeRatio", "SubInspRawQty", "SubInspRawWeight",
        "SubInspRecoveredQty", "SubInspRecoveredWeight", "SubInspTargetQty", "SubInspTargetWeight",
        "SubProdMadeRatio", "SubProdRawQty", "SubProdRawWeight", "SubProdRecoveredQty", "SubProdRecoveredWeight",
        "SubProdTargetQty", "SubProdTargetWeight", "Sulfur", "TargetFinishedSummary", "TargetQuantity",
        "TargetRecovered", "TargetSequence", "TargetWeight", "TensileStrength", "TheoreticalOutputQty",
        "TheoreticalOutputWeight", "TheoreticalUnitWeight", "theoreticalweight", "TheoreticalWeight",
        "ThreeRollColdRoll", "Ti", "TiMax", "TiMin", "Titanium", "totalamount", "TotalAmount", "TotalBatchCount",
        "TotalBatchInputWeight", "TotalContractWeight", "TotalItemCount", "TotalMeters", "TotalOrdering",
        "totalprice", "TotalQuantity", "TotalRecoveredQuantity", "TotalRecoveredWeight",
        "TotalRemainingWorkDays", "TotalRequirement", "TotalUnprocessedQuantity", "TotalUnprocessedWeight",
        "TotalWeight", "TotalWorkDays", "Tungsten", "unitprice", "UnitPrice", "UnitPriceStr", "unitweight", "UnitWeight",
        "UnplannedInputRate", "Unprocessed", "UnprocessedQuantity", "UnprocessedReturnSummary",
        "UnprocessedWeight", "UnpurchasedWeight", "V", "ValidOutputQty", "ValidOutputWeight", "Vanadium",
        "VMax", "VMin", "W", "wallthickness", "wallthicknessnegative", "WallThicknessNegative",
        "wallthicknesspositive", "WallThicknessPositive", "weight", "Weight", "WeightDayAfter", "WeightDistant",
        "WeightExt3", "WeightExt4", "WeightExt5", "WeightProd", "WeightProdUrgent", "WeightProdUrgentOther",
        "WeightProdUrgentSub", "WeightToday", "WeightTomorrow", "WeightTotal", "WeightWaitNear",
        "WeightWaitNearBackUrgent", "WeightWaitNearOtherUrgent", "WeightWaitNearUrgent", "WipNone",
        "WipPartial", "WMax", "WMin", "womaxlength", "WoMaxLength", "wototalitemcount", "WoTotalItemCount",
        "wototalquantity", "WoTotalQuantity", "wototalweight", "WoTotalWeight", "YearOrdering", "YearRecovered",
        "YearReturn", "YieldStrengthRp02", "YieldStrengthRp1"
    };

    /// <summary>
    /// 是否数值型列（全局统一口径）：FilterType="number" 直接判数值；FilterType 为 date/enum/boolean 直接判非数值；
    /// 其余按全局数值 key 集合匹配（覆盖计算列与无 FilterType 的数值列）。
    /// </summary>
    public bool IsNumericColumn()
    {
        if (string.Equals(FilterType, "number", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(FilterType, "date", StringComparison.OrdinalIgnoreCase)
            || string.Equals(FilterType, "enum", StringComparison.OrdinalIgnoreCase)
            || string.Equals(FilterType, "boolean", StringComparison.OrdinalIgnoreCase))
            return false;
        return NumericColumnKeys.Contains(Key);
    }

    /// <summary>
    /// 数据格/页脚对齐 class：数值型居中，文本/日期型靠左（返回空串）。全局统一出口，页面不再各自维护对齐集合。
    /// </summary>
    public string GetAlignClass() => IsNumericColumn() ? "text-center" : "";

    /// <summary>
    /// 筛选类型：string/enum/date/number/boolean/null（null表示不可筛选）
    /// </summary>
    [JsonIgnore]
    public string? FilterType { get; set; }

    /// <summary>
    /// 筛选时实际使用的后端字段名（默认等于 Key）。
    /// 用于 DTO 显示名与实体字段名不一致的列，如 ActualInputWeight→InputWeight、InputRatio→InputOutputRatio。
    /// </summary>
    [JsonIgnore]
    public string? FilterField { get; set; }

    /// <summary>
    /// 枚举列的可选值列表（用于多选框展示，仅 FilterType="enum" 时有效）
    /// </summary>
    [JsonIgnore]
    public List<EnumOption>? EnumOptions { get; set; }

    /// <summary>
    /// 布尔列为 true 时的按钮文案（默认"是"）
    /// </summary>
    [JsonIgnore]
    public string BoolTrueLabel { get; set; } = "是";

    /// <summary>
    /// 布尔列为 false 时的按钮文案（默认"否"）
    /// </summary>
    [JsonIgnore]
    public string BoolFalseLabel { get; set; } = "否";

    /// <summary>
    /// 当前筛选条件（用于 ColumnFilter 组件通信）
    /// </summary>
    [JsonIgnore]
    public FilterDescriptor? ActiveFilter { get; set; }

    /// <summary>
    /// 分组键（1-4），用于列分组展示，null 表示不分组
    /// </summary>
    [JsonIgnore]
    public int? GroupKey { get; set; }

    /// <summary>
    /// 分组名称（如"基础数据""用料计划"）
    /// </summary>
    [JsonIgnore]
    public string? GroupName { get; set; }

    /// <summary>
    /// 列语义层级（表头标色用）：工单级/主号级/订单级，不序列化到 localStorage
    /// </summary>
    [JsonIgnore]
    public ColumnLevel Level { get; set; } = ColumnLevel.WorkOrder;

    /// <summary>
    /// 表头标色 CSS class（主号级/订单级，带前导空格；工单级为空串）
    /// </summary>
    [JsonIgnore]
    public string LevelCssClass => Level switch
    {
        ColumnLevel.MainNo => " col-level-mainno",
        ColumnLevel.Order => " col-level-order",
        _ => ""
    };

    /// <summary>
    /// 表头高亮 CSS class（特殊判定列，如"用投料核查"，加粗+着色；带前导空格，默认 null 不追加）
    /// </summary>
    [JsonIgnore]
    public string? HighlightCssClass { get; set; }

    /// <summary>
    /// 显示转换器：原始值→中文显示文本
    /// 三处统一调用：RenderCell / ResolvePrintValue / BuildFilterOptionsFromData
    /// </summary>
    [JsonIgnore]
    public Func<object?, string?>? DisplayConverter { get; set; }
}

/// <summary>
/// 列语义层级（表头标色区分）：工单级为默认无标色，主号级青色，订单级橙色
/// </summary>
public enum ColumnLevel
{
    /// <summary>工单级（默认，无特殊标色）</summary>
    WorkOrder = 0,
    /// <summary>主号级（表头青色）</summary>
    MainNo = 1,
    /// <summary>订单级（表头橙色）</summary>
    Order = 2,
}

/// <summary>
/// 枚举选项（用于列筛选多选框）
/// </summary>
public class EnumOption
{
    /// <summary>实际存储值（如 "InProgress"）</summary>
    public string Value { get; set; } = "";
    /// <summary>前端显示文本（如 "在产"）</summary>
    public string Display { get; set; } = "";

    public EnumOption() { }
    public EnumOption(string value, string display) { Value = value; Display = display; }
}

/// <summary>
/// 列偏好持久化服务
/// </summary>
public class ColumnPrefsService
{
    private readonly ILocalStorageService _storage;
    private const string Prefix = "col_prefs";

    public ColumnPrefsService(ILocalStorageService storage)
    {
        _storage = storage;
    }

    public async Task<List<ColumnDef>> LoadAsync(string pageType, string? warehouseCode)
    {
        var key = BuildKey(pageType, warehouseCode);
        try
        {
            var json = await _storage.GetItemAsStringAsync(key);
            if (!string.IsNullOrEmpty(json))
            {
                var defs = JsonSerializer.Deserialize<List<ColumnDef>>(json);
                if (defs != null && defs.Count > 0)
                    return defs;
            }
        }
        catch
        {
            // ignore deserialization errors, use defaults
        }
        return new List<ColumnDef>();
    }

    public async Task SaveAsync(string pageType, string? warehouseCode, List<ColumnDef> columns)
    {
        var key = BuildKey(pageType, warehouseCode);
        var json = JsonSerializer.Serialize(columns);
        await _storage.SetItemAsStringAsync(key, json);
    }

    private static string BuildKey(string pageType, string? warehouseCode) =>
        $"{Prefix}_{pageType}" + (string.IsNullOrEmpty(warehouseCode) ? "" : $"_{warehouseCode.ToLowerInvariant()}");

    /// <summary>
    /// 重置列显隐与排序时保留列宽（2026-12-24）：重置仅恢复默认显隐 + 默认顺序，
    /// 把 current 中同 Key（忽略大小写）的 UserWidth 回填到 defaults，用户自定义列宽不受影响。
    /// 用法：var defaults = GetAllColumnDefs(); ColumnPrefsService.ResetPreservingUserWidths(defaults, _allColumns); _allColumns = defaults;
    /// </summary>
    public static void ResetPreservingUserWidths(List<ColumnDef> defaults, IEnumerable<ColumnDef>? current)
    {
        if (defaults == null || current == null) return;
        var widths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var col in current)
        {
            if (string.IsNullOrWhiteSpace(col.Key)) continue;
            if (!string.IsNullOrWhiteSpace(col.UserWidth))
                widths[col.Key] = col.UserWidth.Trim();
        }
        if (widths.Count == 0) return;
        foreach (var col in defaults)
        {
            if (string.IsNullOrWhiteSpace(col.Key)) continue;
            if (widths.TryGetValue(col.Key, out var w))
                col.UserWidth = w;
        }
    }
}
