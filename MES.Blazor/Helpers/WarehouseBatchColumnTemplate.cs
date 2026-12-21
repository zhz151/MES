using MES.Blazor.Services;
using MES.Core.Constants;
using MES.Core.Enums;

namespace MES.Blazor.Helpers;

/// <summary>
/// 仓库入库列模板（新建入库页 / 入库历史页 / 库存查询页三处共用）。
/// <para>
/// 列表形态共 42 列，固定按 7 个分组声明顺序（声明顺序即最终显示顺序，无需再排序）：
/// 1 来源信息 9 / 2 工单信息 5 / 3 物料信息 11 / 4 长度信息 3 /
/// 5 计量信息 7 / 6 库位管理 3 / 7 审计信息 4。
/// </para>
/// <para>
/// 新建页 29 列（去掉列表专有的 入库号 / 来源工单 / 订单号 / 项次 / 标准牌号 / 成品归属 / 剩余三列 / 审计四列）。
/// </para>
/// <para>
/// 列表页两套默认显隐：入库历史用 <see cref="Apply"/>（剩余三列默认隐藏），
/// 库存查询用 <see cref="ApplyInventory"/>（剩余支数/重量默认显示）。
/// 两套列表均默认隐藏「委外序号」「项次」（2026-12-08）。
/// </para>
/// </summary>
public static class WarehouseBatchColumnTemplate
{
    /// <summary>列偏好键：新建入库页（v3 = 荒管/半成品默认隐藏委外序号，旧偏好自动失效）</summary>
    public const string CreatePrefsKey = "inbound_v3";

    /// <summary>列偏好键：入库历史页（v5 = 工单信息组按库调整默认显隐，2026-12-20）</summary>
    public const string ListPrefsKey = "inbound_history_v5";

    /// <summary>列偏好键：库存查询页（各仓库首页列表；v5 = 工单信息组按库调整默认显隐，2026-12-20）</summary>
    public const string InventoryPrefsKey = "inventory_v5";

    /// <summary>新建页入库日期列键（字符串 yyyy-MM-dd 录入）</summary>
    public const string CreateDateKey = "InboundDateStr";

    /// <summary>列表页入库日期列键</summary>
    public const string ListDateKey = "InboundDate";

    // ========== 分组键 ==========
    public const int GroupSource = 1;
    public const int GroupWorkOrder = 2;
    public const int GroupMaterial = 3;
    public const int GroupLength = 4;
    public const int GroupMeasure = 5;
    public const int GroupLocation = 6;
    public const int GroupAudit = 7;

    public static string GroupName(int groupKey) => groupKey switch
    {
        GroupSource => "来源信息",
        GroupWorkOrder => "工单信息",
        GroupMaterial => "物料信息",
        GroupLength => "长度信息",
        GroupMeasure => "计量信息",
        GroupLocation => "库位管理",
        GroupAudit => "审计信息",
        _ => ""
    };

    /// <summary>
    /// 入库历史页默认隐藏列（= 库存查询页口径 + 额外隐藏剩余三列）。
    /// 新建页仅按各库口径隐藏（必填列始终显示），不使用本集合。
    /// 「委外序号」「项次」全库列表默认隐藏（2026-12-08）。
    /// </summary>
    private static readonly HashSet<string> ListDefaultHiddenKeys = new(StringComparer.Ordinal)
    {
        "RemainingQuantity", "RemainingWeight", "RemainingMeters", "OrderItemIds", "SourceOrderSequence",
        "CreatedBy", "CreatedTime", "UpdatedBy", "UpdatedTime"
    };

    /// <summary>
    /// 库存查询页默认隐藏列（剩余三列在本页是核心信息，默认显示）。
    /// 来源备注 / 生产类型不在此列：各库口径不同，由 <see cref="InventoryHiddenKeysFor"/> 按库判定。
    /// 「委外序号」「项次」（2026-12-08 用户要求）与审计四列一样，所有仓库默认隐藏。
    /// </summary>
    private static readonly HashSet<string> InventoryDefaultHiddenKeys = new(StringComparer.Ordinal)
    {
        "OrderItemIds", "SourceOrderSequence",
        "CreatedBy", "CreatedTime", "UpdatedBy", "UpdatedTime"
    };

    /// <summary>
    /// 构建列定义（isCreatePage=true → 新建页 29 列；false → 列表页 42 列）。
    /// </summary>
    public static List<ColumnDef> Build(bool isCreatePage)
    {
        var cols = new List<ColumnDef>(42);

        void Add(ColumnDef c, int groupKey)
        {
            c.GroupKey = groupKey;
            c.GroupName = GroupName(groupKey);
            c.Width = Width(c.Key, isCreatePage).ToString();
            cols.Add(c);
        }

        // ===== 1 来源信息 (9) =====
        if (!isCreatePage)
            Add(new() { Key = "InventoryBatchNo", Label = "入库号", SortKey = "InventoryBatchNo", FilterType = "string" }, GroupSource);

        if (isCreatePage)
            Add(new() { Key = CreateDateKey, Label = "入库日期", IsCommon = true, Visible = false, IsRequired = true }, GroupSource);
        else
            Add(new() { Key = ListDateKey, Label = "入库日期", SortKey = "InboundDate", IsRequired = true }, GroupSource);

        if (isCreatePage)
            Add(new() { Key = "InboundSource", Label = "来源类型", IsCommon = true, Visible = false, IsRequired = true }, GroupSource);
        else
            Add(new() { Key = "InboundSource", Label = "来源类型", SortKey = "InboundSource", FilterType = "string" }, GroupSource);

        if (isCreatePage)
            Add(new() { Key = "SourceOrderNo", Label = "来源单号", IsCommon = true, Visible = false }, GroupSource);
        else
            Add(new() { Key = "SourceOrderNo", Label = "来源单号", SortKey = "SourceOrderNo", FilterType = "string" }, GroupSource);

        if (isCreatePage)
            Add(new() { Key = "SourceOrderSequence", Label = "委外序号", IsCommon = true, Visible = false }, GroupSource);
        else
            Add(new() { Key = "SourceOrderSequence", Label = "委外序号", SortKey = "SourceOrderSequence" }, GroupSource);

        if (isCreatePage)
            Add(new() { Key = "ProductionBatchNo", Label = "生产批号", IsCommon = true, Visible = false }, GroupSource);
        else
            Add(new() { Key = "ProductionBatchNo", Label = "生产批号", SortKey = "ProductionBatchNo", FilterType = "string" }, GroupSource);

        // 附加生产批号（仅订单成品区）：批号:支数（支数可空）,批号:支数
        Add(new()
        {
            Key = "AdditionalBatchEntries", Label = "附加批号",
            IsCommon = isCreatePage ? false : true,
            Visible = false
        }, GroupSource);

        // 包装编号（仅订单成品区）：成品包装记录快照，1 个包装编号可对应多条入库记录
        if (isCreatePage)
            Add(new() { Key = "PackagingNo", Label = "包装编号", IsCommon = true, Visible = false }, GroupSource);
        else
            Add(new() { Key = "PackagingNo", Label = "包装编号", SortKey = "PackagingNo", FilterType = "string" }, GroupSource);

        // 来源备注（自由文本，2026-11-19 新增）
        if (isCreatePage)
            Add(new() { Key = "SourceRemark", Label = "来源备注", IsCommon = true, Visible = false }, GroupSource);
        else
            Add(new() { Key = "SourceRemark", Label = "来源备注", SortKey = "SourceRemark", FilterType = "string" }, GroupSource);

        // ===== 2 工单信息 =====
        // 新建页只录工单号（归属工单）；订单号/项次由工单号派生（列表页展示，不在新建页录入）。
        if (isCreatePage)
            Add(new() { Key = "WorkOrderNo", Label = "归属工单", IsCommon = true, Visible = false }, GroupWorkOrder);
        else
            Add(new() { Key = "WorkOrderNo", Label = "归属工单", SortKey = "WorkOrderNo", FilterType = "string" }, GroupWorkOrder);

        if (!isCreatePage)
        {
            // 来源工单：按来源单号（采购单 / 委外明细）或生产批号实时派生（纯 DTO，不落库）
            // → 与「归属工单」并列，用于核对入库批归属是否已随来源单据变更。
            // 2026-11-19：后端 BuildInventoryQuery 已按同一口径派生排序/筛选键。
            Add(new() { Key = "SourceWorkOrderNo", Label = "来源工单", SortKey = "SourceWorkOrderNo", FilterType = "string" }, GroupWorkOrder);

            // 订单号/项次为归属工单派生值（WorkOrders 表按工单号关联），支持排序/筛选
            Add(new() { Key = "SalesOrderNo", Label = "订单号", SortKey = "SalesOrderNo", FilterType = "string" }, GroupWorkOrder);
            Add(new() { Key = "OrderItemIds", Label = "项次", SortKey = "OrderItemIds", FilterType = "string" }, GroupWorkOrder);
        }

        // 成品归属（仅列表页）：备料/订单成品/临界成品 —— 由「成品 vs 工单交付要求」比对推导，
        // 属于工单关系列，故归「工单信息」组（非物料固有属性）
        if (!isCreatePage)
            Add(new() { Key = "OrderMatch", Label = "成品归属" }, GroupWorkOrder);

        // ===== 3 物料信息 (11) =====
        if (isCreatePage)
            Add(new() { Key = "MaterialForm", Label = "物料形态", IsCommon = true, Visible = true, IsRequired = true }, GroupMaterial);
        else
            Add(new() { Key = "MaterialForm", Label = "物料形态", SortKey = "MaterialForm", FilterType = "string" }, GroupMaterial);

        if (isCreatePage)
            Add(new() { Key = "QualityStatus", Label = "质量等级", IsCommon = true, Visible = true, IsRequired = true }, GroupMaterial);
        else
            Add(new() { Key = "QualityStatus", Label = "质量等级", SortKey = "QualityStatus", FilterType = "string" }, GroupMaterial);

        if (isCreatePage)
            Add(new() { Key = "PlantGrade", Label = "工厂牌号", IsCommon = true, Visible = false, IsRequired = true }, GroupMaterial);
        else
            Add(new() { Key = "PlantGrade", Label = "工厂牌号", SortKey = "PlantGrade", IsRequired = true, FilterType = "string" }, GroupMaterial);

        // 标准牌号（仅列表页）：按工单号取工单快照，不落库；2026-11-19 起支持排序/筛选
        if (!isCreatePage)
            Add(new() { Key = "StandardGrade", Label = "标准牌号", SortKey = "StandardGrade", FilterType = "string" }, GroupMaterial);

        if (isCreatePage)
            Add(new() { Key = "Specification", Label = "名义规格", IsCommon = true, Visible = true, IsRequired = true }, GroupMaterial);
        else
            Add(new() { Key = "Specification", Label = "名义规格", SortKey = "Specification", IsRequired = true, FilterType = "string" }, GroupMaterial);

        if (isCreatePage)
            Add(new() { Key = "ActualSpecification", Label = "实际规格", IsCommon = true, Visible = false }, GroupMaterial);
        else
            Add(new() { Key = "ActualSpecification", Label = "实际规格", SortKey = "ActualSpecification", FilterType = "string" }, GroupMaterial);

        if (isCreatePage)
            Add(new() { Key = "ManufacturingStatus", Label = "制造状态", IsCommon = true, Visible = true, IsRequired = true }, GroupMaterial);
        else
            Add(new()
            {
                Key = "ManufacturingStatus", Label = "制造状态", SortKey = "ManufacturingStatus",
                FilterType = "enum", EnumOptions = DisplayHelper.GetEnumFilterOptions<DeliveryState>()
            }, GroupMaterial);

        if (isCreatePage)
            Add(new() { Key = "ManufacturingStatusAppendix", Label = "制态附录", IsCommon = true, Visible = false }, GroupMaterial);
        else
            Add(new() { Key = "ManufacturingStatusAppendix", Label = "制态附录", SortKey = "ManufacturingStatusAppendix", FilterType = "string" }, GroupMaterial);

        if (isCreatePage)
            Add(new() { Key = "HeatNo", Label = "炉号", IsCommon = true, Visible = false }, GroupMaterial);
        else
            Add(new() { Key = "HeatNo", Label = "炉号", SortKey = "HeatNo", FilterType = "string" }, GroupMaterial);

        if (isCreatePage)
            Add(new() { Key = "SourceName", Label = "来料单位", IsCommon = true, Visible = false }, GroupMaterial);
        else
            Add(new() { Key = "SourceName", Label = "来料单位", SortKey = "SourceName", FilterType = "string" }, GroupMaterial);

        // 生产类型（2026-11-19 新增）：位于「来料单位」之后，用于区分外来/内部批次
        if (isCreatePage)
            Add(new() { Key = "ProductionType", Label = "生产类型", IsCommon = true, Visible = false }, GroupMaterial);
        else
            Add(new() { Key = "ProductionType", Label = "生产类型", SortKey = "ProductionType", FilterType = "string" }, GroupMaterial);

        // ===== 4 长度信息 (3) =====
        if (isCreatePage)
            Add(new() { Key = "LengthStatus", Label = "长度状态", IsCommon = true, Visible = true, IsRequired = true }, GroupLength);
        else
            Add(new()
            {
                Key = "LengthStatus", Label = "长度状态", SortKey = "LengthStatus",
                FilterType = "enum", EnumOptions = DisplayHelper.GetEnumFilterOptions<LengthStatus>()
            }, GroupLength);

        if (isCreatePage)
            Add(new() { Key = "MinLength", Label = "最小长度", IsCommon = true, Visible = false }, GroupLength);
        else
            Add(new() { Key = "MinLength", Label = "最小长度", SortKey = "MinLength" }, GroupLength);

        if (isCreatePage)
            Add(new() { Key = "MaxLength", Label = "最大长度", IsCommon = true, Visible = false }, GroupLength);
        else
            Add(new() { Key = "MaxLength", Label = "最大长度", SortKey = "MaxLength" }, GroupLength);

        // ===== 5 计量信息 (7) =====
        if (isCreatePage)
            Add(new() { Key = "InitialQuantity", Label = "支数", IsCommon = true, Visible = true, IsRequired = true }, GroupMeasure);
        else
            Add(new() { Key = "InitialQuantity", Label = "支数", SortKey = "InitialQuantity", IsRequired = true }, GroupMeasure);

        if (isCreatePage)
            Add(new() { Key = "InitialWeight", Label = "重量(kg)", IsCommon = true, Visible = true, IsRequired = true }, GroupMeasure);
        else
            Add(new() { Key = "InitialWeight", Label = "重量(kg)", SortKey = "InitialWeight", IsRequired = true }, GroupMeasure);

        if (isCreatePage)
            Add(new() { Key = "UnitWeight", Label = "单支重", IsCommon = true, Visible = false }, GroupMeasure);
        else
            Add(new() { Key = "UnitWeight", Label = "单支重", SortKey = "UnitWeight" }, GroupMeasure);

        if (isCreatePage)
            Add(new() { Key = "Meters", Label = "米数", IsCommon = true, Visible = false }, GroupMeasure);
        else
            Add(new() { Key = "Meters", Label = "米数", SortKey = "Meters" }, GroupMeasure);

        if (!isCreatePage)
        {
            Add(new() { Key = "RemainingQuantity", Label = "剩余支数", SortKey = "RemainingQuantity" }, GroupMeasure);
            Add(new() { Key = "RemainingWeight", Label = "剩余重量(kg)", SortKey = "RemainingWeight" }, GroupMeasure);
            Add(new() { Key = "RemainingMeters", Label = "剩余米数", SortKey = "RemainingMeters" }, GroupMeasure);
        }

        // ===== 6 库位管理 (3) =====
        if (isCreatePage)
            Add(new() { Key = "LocationArea", Label = "区域", IsCommon = true, Visible = false }, GroupLocation);
        else
            Add(new() { Key = "LocationArea", Label = "区域", SortKey = "LocationArea", FilterType = "string" }, GroupLocation);

        if (isCreatePage)
            Add(new() { Key = "LocationRack", Label = "框架", IsCommon = true, Visible = false }, GroupLocation);
        else
            Add(new() { Key = "LocationRack", Label = "框架", SortKey = "LocationRack", FilterType = "string" }, GroupLocation);

        if (isCreatePage)
            Add(new() { Key = "Remark", Label = "备注", IsCommon = true, Visible = false }, GroupLocation);
        else
            Add(new() { Key = "Remark", Label = "备注", SortKey = "Remark", FilterType = "string" }, GroupLocation);

        // ===== 7 审计信息 (4，仅列表页，默认隐藏) =====
        if (!isCreatePage)
        {
            Add(new() { Key = "CreatedBy", Label = "创建人", SortKey = "CreatedBy", Visible = false }, GroupAudit);
            Add(new() { Key = "CreatedTime", Label = "创建时间", SortKey = "CreatedTime", Visible = false }, GroupAudit);
            Add(new() { Key = "UpdatedBy", Label = "更新人", SortKey = "UpdatedBy", Visible = false }, GroupAudit);
            Add(new() { Key = "UpdatedTime", Label = "更新时间", SortKey = "UpdatedTime", Visible = false }, GroupAudit);
        }

        return cols;
    }

    /// <summary>
    /// 按仓库类型应用默认显隐。
    /// 所有列对任何仓库一律可选（不再有「不适用」概念），由用户在「字段」面板自行开关。
    /// 新建页与入库历史页统一使用 <see cref="InventoryHiddenKeysFor"/> 各库口径；
    /// 新建页额外保证**必填列始终显示**（隐藏即无法录入）。
    /// 列表页（入库历史）：在此基础上额外隐藏「剩余支数/剩余重量/剩余米数」三列。
    /// </summary>
    public static void Apply(List<ColumnDef> cols, string? warehouseCode, bool isCreatePage)
        => ApplyCore(cols, warehouseCode, isCreatePage, ListDefaultHiddenKeys, InventoryHiddenKeysFor);

    /// <summary>
    /// 库存查询页（各仓库首页列表）默认显隐。
    /// 列集合与分组同入库历史（42 列 / 7 分组），区别仅在「剩余三列」默认显示（本页核心信息）。
    /// 仓储侧改版：归属工单（WorkOrderNo）与来源工单（SourceWorkOrderNo）并列展示。
    /// </summary>
    public static void ApplyInventory(List<ColumnDef> cols, string? warehouseCode)
        => ApplyCore(cols, warehouseCode, isCreatePage: false, InventoryDefaultHiddenKeys, InventoryHiddenKeysFor);

    private static void ApplyCore(List<ColumnDef> cols, string? warehouseCode, bool isCreatePage,
        HashSet<string> defaultHiddenKeys, Func<string, string[]> hiddenKeysFor)
    {
        var wh = warehouseCode ?? "";
        var libraryHiddenKeys = hiddenKeysFor(wh);

        foreach (var c in cols)
            c.IsApplicable = true;

        // 新建页：按库区分默认显隐 —— 先全部打开，再按该库口径隐藏（与入库历史同口径）。
        // 必填列始终显示（隐藏后无法录入，会直接卡死提交）。
        if (isCreatePage)
        {
            foreach (var c in cols)
                c.Visible = true;

            foreach (var key in libraryHiddenKeys)
            {
                var c = cols.FirstOrDefault(x => x.Key == key);
                if (c != null && !c.IsRequired)
                    c.Visible = false;
            }

            // 成品不合格区「生产批号」为**条件必填**（来源＝检验/生产时才必填），不做静态红标
            return;
        }

        foreach (var c in cols)
            c.Visible = !defaultHiddenKeys.Contains(c.Key);

        // 列表页：在页面基线之上，按仓库隐藏业务上通常不用的列
        foreach (var key in libraryHiddenKeys)
            HideByDefault(cols, key);
    }

    /// <summary>
    /// 各仓库「库存查询页 / 入库历史页 / 新建入库页」共用默认隐藏列
    /// （2026-11-19 用户逐库确认的默认显示清单；三页统一口径）。
    /// 入库历史页在此基础上额外隐藏剩余三列。
    /// </summary>
    private static string[] InventoryHiddenKeysFor(string wh) => wh switch
    {
        // 圆棒库：工单信息组只显归属工单（来源工单/订单号/项次/成品归属默认隐藏）；
        // 另无委外序号/生产批号/附加批号/包装编号/标准牌号/实际规格/制态附录/生产类型/最小最大长度
        WarehouseCodes.RoundBar => new[]
        {
            "SourceOrderSequence", "ProductionBatchNo", "SourceWorkOrderNo", "SalesOrderNo",
            "AdditionalBatchEntries", "PackagingNo", "OrderMatch",
            "StandardGrade", "ActualSpecification", "ManufacturingStatusAppendix",
            "ProductionType", "MinLength", "MaxLength"
        },
        // 荒管库：工单信息组只显归属工单 + 来源工单（订单号/项次/成品归属默认隐藏）；
        // 无委外序号（并入「来源单号」单元格显示/输入，2026-12-07）/附加批号/包装编号/标准牌号/实际规格/制态附录/生产类型/最小最大长度
        // 半成品库：逻辑与荒管库一致（2026-11-23 由荒管库按物料层拆出）
        WarehouseCodes.Raw or WarehouseCodes.SemiFinished => new[]
        {
            "SourceOrderSequence", "SalesOrderNo", "AdditionalBatchEntries", "PackagingNo", "OrderMatch",
            "StandardGrade", "ActualSpecification", "ManufacturingStatusAppendix",
            "ProductionType", "MinLength", "MaxLength"
        },
        // 外来成品待检区：工单信息组只显归属工单（来源工单/订单号/项次/成品归属默认隐藏）；
        // 另无生产批号/附加批号/包装编号/标准牌号/实际规格/生产类型
        WarehouseCodes.ExternalFinished => new[]
        {
            "ProductionBatchNo", "SourceWorkOrderNo", "SalesOrderNo", "OrderMatch",
            "AdditionalBatchEntries", "PackagingNo",
            "StandardGrade", "ActualSpecification", "ProductionType"
        },
        // 订单成品区：工单信息组只显归属工单 + 成品归属（订单号/项次/来源工单默认隐藏）
        WarehouseCodes.FinishedGoods => new[]
        {
            "SourceOrderNo", "SourceOrderSequence", "SourceWorkOrderNo", "SalesOrderNo"
        },
        // 备料成品区：工单信息组只显来源工单（订单号/项次/成品归属/归属工单默认隐藏）；另无来源单号/委外序号/标准牌号
        WarehouseCodes.FinishedStock => new[]
        {
            "SourceOrderNo", "SourceOrderSequence", "WorkOrderNo",
            "SalesOrderNo", "OrderItemIds", "OrderMatch", "StandardGrade"
        },
        // 成品不合格区：工单信息组只显来源工单（订单号/项次/成品归属/归属工单默认隐藏）；
        // 另无来源单号/委外序号/附加批号/包装编号/标准牌号/米数/剩余米数
        WarehouseCodes.Defect => new[]
        {
            "SourceOrderNo", "SourceOrderSequence", "AdditionalBatchEntries", "PackagingNo",
            "WorkOrderNo", "SalesOrderNo", "OrderItemIds", "OrderMatch",
            "StandardGrade", "Meters", "RemainingMeters"
        },
        // 余料库：工单信息组只显来源工单（订单号/项次/成品归属/归属工单默认隐藏）；
        // 另无来源单号/委外序号/附加批号/包装编号/标准牌号/米数/剩余米数
        WarehouseCodes.WorkInProgress => new[]
        {
            "SourceOrderNo", "SourceOrderSequence", "AdditionalBatchEntries", "PackagingNo",
            "WorkOrderNo", "SalesOrderNo", "OrderItemIds", "OrderMatch",
            "StandardGrade", "Meters", "RemainingMeters"
        },
        _ => Array.Empty<string>()
    };

    /// <summary>默认隐藏该列（仍可在「字段」面板中打开）</summary>
    private static void HideByDefault(List<ColumnDef> cols, string key)
    {
        var c = cols.FirstOrDefault(x => x.Key == key);
        if (c != null)
        {
            c.IsApplicable = true;
            c.Visible = false;
        }
    }

    /// <summary>
    /// 统一列宽（px）。
    /// <paramref name="isCreatePage"/> 仅用于个别列在「批量入库新建页」需更宽的场景（当前仅「包装编号」130→200）。
    /// </summary>
    public static int Width(string key, bool isCreatePage = false) => key switch
    {
        "InventoryBatchNo" => 120,
        "InboundDateStr" => 140,
        "InboundDate" => 120,
        "SourceOrderNo" => 180,
        "SourceWorkOrderNo" => 130,
        "SourceOrderSequence" => 65,
        "ProductionBatchNo" => 120,
        "AdditionalBatchEntries" => 200,
        "PackagingNo" => isCreatePage ? 200 : 130,
        "MaterialForm" => 120,
        "QualityStatus" => 110,
        "OrderMatch" => 100,
        "PlantGrade" => 130,
        "Specification" => 160,
        "ActualSpecification" => 120,
        "HeatNo" => 220,
        "SourceName" => 120,
        "SourceRemark" => 140,
        "ProductionType" => 110,
        "ManufacturingStatus" => 110,
        "ManufacturingStatusAppendix" => 130,
        "LengthStatus" => 100,
        "MinLength" => 80,
        "MaxLength" => 80,
        "InitialQuantity" => 90,
        "InitialWeight" => 120,
        "UnitWeight" => 100,
        "Meters" => 80,
        "RemainingQuantity" => 100,
        "RemainingWeight" => 120,
        "RemainingMeters" => 90,
        "CreatedBy" => 100,
        "CreatedTime" => 130,
        "UpdatedBy" => 100,
        "UpdatedTime" => 130,
        _ => 120
    };
}
