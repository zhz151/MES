using System.Globalization;
using MES.Core.Enums;

namespace MES.Core.Constants;

/// <summary>
/// 单据编号规则定义（2026-12-21 起独立配置表 NumberingRuleConfigs，每类单据一行）。
/// 编号拼装模型：<c>{Prefix}{PrefixDateSeparator}{日期(DateFormat 格式化)}{SeqSeparator}{补零流水}</c>；
/// <see cref="DateFormat"/> 为空时跳过日期段（也不输出 <see cref="PrefixDateSeparator"/>）。
/// </summary>
public sealed class NumberingRuleDefinition
{
    public string RuleKey { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Prefix { get; init; } = "";
    public string DateFormat { get; init; } = "";
    public string PrefixDateSeparator { get; init; } = "";
    public string SeqSeparator { get; init; } = "";
    public int SeqDigits { get; init; } = 3;
    public int DisplayOrder { get; init; }
    public string? Remark { get; init; }

    /// <summary>编号方式：只读=系统生成不可改；编辑=新建时可手工录入（仅白名单规则可设）</summary>
    public NumberingEditMode EditMode { get; init; } = NumberingEditMode.ReadOnly;

    /// <summary>编号字段的数据库列宽上限（校验拼装后长度，避免落库截断）</summary>
    public int MaxLength { get; init; } = 50;

    /// <summary>构造编号前缀段（含流水前分隔符），如 CG261221 / 2612- / ZBS-2612-</summary>
    public string BuildPrefix(DateTime date)
    {
        var sb = Prefix;
        if (!string.IsNullOrEmpty(DateFormat))
            sb += PrefixDateSeparator + date.ToString(DateFormat, CultureInfo.InvariantCulture);
        return sb + SeqSeparator;
    }

    /// <summary>按当前配置拼出示例编号（供配置页预览/测试）</summary>
    public string FormatSample(DateTime date, int sequence = 1)
        => $"{BuildPrefix(date)}{sequence.ToString().PadLeft(SeqDigits, '0')}";
}

/// <summary>
/// 单据编号规则键与默认规则表（NumberingRuleConfigs 表的 RuleKey 稳定标识，不可改名）。
/// 2026-12-21：原 ConfigParameters(NumberingRule) 位数键与 QualityThreshold 包装 2 键整体迁入独立配置表。
/// </summary>
public static class NumberingRuleKeys
{
    // ===== RuleKey 常量 =====
    public const string SalesOrder = "SalesOrder";
    public const string PurchaseOrder = "PurchaseOrder";
    public const string SubcontractOrder = "SubcontractOrder";
    public const string SubcontractFinished = "SubcontractFinished";
    public const string EntrustedProcessing = "EntrustedProcessing";
    public const string EntrustedInventory = "EntrustedInventory";
    public const string WarehouseInbound = "WarehouseInbound";
    public const string Equipment = "Equipment";
    public const string EquipmentInspection = "EquipmentInspection";
    public const string EquipmentMaintenance = "EquipmentMaintenance";
    public const string EquipmentRepair = "EquipmentRepair";
    public const string BatchNo = "BatchNo";
    public const string Certificate = "Certificate";
    public const string Packaging = "Packaging";
    public const string Customer = "Customer";
    public const string Supplier = "Supplier";
    public const string OutsourceVendor = "OutsourceVendor";

    /// <summary>可选日期格式白名单（空串 = 无日期段）</summary>
    public static readonly string[] AllowedDateFormats = ["", "yy", "yyMM", "yyMMdd", "yyyyMMdd"];

    /// <summary>可选分隔符白名单（含空串）</summary>
    public static readonly string[] AllowedSeparators = ["", "-", "_", "/"];

    /// <summary>
    /// 允许设为「编辑（新建时可手工录号）」的规则白名单：仅销售订单 + 生产批号（补账需求）。
    /// 其余规则固定只读。
    /// </summary>
    public static readonly string[] ManualEditableKeys = [SalesOrder, BatchNo];

    /// <summary>手工录入单号的列宽上限（与 SalesOrder.OrderNumber / ProductionBatch.ProductionBatchNo 列宽一致）</summary>
    public const int ManualNumberMaxLength = 50;

    /// <summary>该规则是否允许设为「编辑」（新建时可手工录号）</summary>
    public static bool IsManualEditable(string? ruleKey)
        => ruleKey != null && ManualEditableKeys.Contains(ruleKey, StringComparer.OrdinalIgnoreCase);

    /// <summary>17 条默认编号规则（新建表回填 / 无行兜底 / 种子统一数据源）</summary>
    public static readonly IReadOnlyList<NumberingRuleDefinition> Defaults = new NumberingRuleDefinition[]
    {
        new() { RuleKey = SalesOrder, DisplayName = "销售订单", Prefix = "A", DateFormat = "yyMM", PrefixDateSeparator = "", SeqSeparator = "", SeqDigits = 3, DisplayOrder = 1, MaxLength = 20, Remark = "如 A2612001" },
        new() { RuleKey = PurchaseOrder, DisplayName = "采购订单", Prefix = "CG", DateFormat = "yyMMdd", PrefixDateSeparator = "", SeqSeparator = "", SeqDigits = 3, DisplayOrder = 2, MaxLength = 20, Remark = "如 CG261221001" },
        new() { RuleKey = SubcontractOrder, DisplayName = "委外订单", Prefix = "WW", DateFormat = "yyMMdd", PrefixDateSeparator = "", SeqSeparator = "", SeqDigits = 3, DisplayOrder = 3, MaxLength = 20, Remark = "如 WW261221001" },
        new() { RuleKey = SubcontractFinished, DisplayName = "委外制成品单", Prefix = "WZ", DateFormat = "yyMMdd", PrefixDateSeparator = "", SeqSeparator = "", SeqDigits = 3, DisplayOrder = 4, MaxLength = 20, Remark = "如 WZ261221001" },
        new() { RuleKey = EntrustedProcessing, DisplayName = "对外加工单", Prefix = "JG", DateFormat = "yyMMdd", PrefixDateSeparator = "", SeqSeparator = "", SeqDigits = 2, DisplayOrder = 5, MaxLength = 20, Remark = "如 JG26122101" },
        new() { RuleKey = EntrustedInventory, DisplayName = "对外加工库入库号", Prefix = "DW", DateFormat = "yyMMdd", PrefixDateSeparator = "", SeqSeparator = "", SeqDigits = 3, DisplayOrder = 6, MaxLength = 20, Remark = "如 DW261221001" },
        new() { RuleKey = WarehouseInbound, DisplayName = "仓库入库号", Prefix = "CK", DateFormat = "yyMMdd", PrefixDateSeparator = "", SeqSeparator = "", SeqDigits = 3, DisplayOrder = 7, MaxLength = 20, Remark = "如 CK261221001" },
        new() { RuleKey = Equipment, DisplayName = "设备编号", Prefix = "EQ", DateFormat = "", PrefixDateSeparator = "", SeqSeparator = "-", SeqDigits = 3, DisplayOrder = 8, MaxLength = 20, Remark = "如 EQ-001" },
        new() { RuleKey = EquipmentInspection, DisplayName = "设备点检单号", Prefix = "DJ", DateFormat = "yyyyMMdd", PrefixDateSeparator = "-", SeqSeparator = "-", SeqDigits = 3, DisplayOrder = 9, MaxLength = 20, Remark = "如 DJ-20261221-001" },
        new() { RuleKey = EquipmentMaintenance, DisplayName = "设备保养单号", Prefix = "BY", DateFormat = "yyyyMMdd", PrefixDateSeparator = "-", SeqSeparator = "-", SeqDigits = 3, DisplayOrder = 10, MaxLength = 20, Remark = "如 BY-20261221-001" },
        new() { RuleKey = EquipmentRepair, DisplayName = "设备维修单号", Prefix = "WX", DateFormat = "yyyyMMdd", PrefixDateSeparator = "-", SeqSeparator = "-", SeqDigits = 3, DisplayOrder = 11, MaxLength = 20, Remark = "如 WX-20261221-001" },
        new() { RuleKey = BatchNo, DisplayName = "生产批号", Prefix = "", DateFormat = "yyMM", PrefixDateSeparator = "", SeqSeparator = "-", SeqDigits = 4, DisplayOrder = 12, MaxLength = 20, Remark = "如 2612-0011" },
        new() { RuleKey = Certificate, DisplayName = "质量证明书", Prefix = "ZBS", DateFormat = "yyMM", PrefixDateSeparator = "-", SeqSeparator = "-", SeqDigits = 2, DisplayOrder = 13, MaxLength = 20, Remark = "如 ZBS-2612-01" },
        new() { RuleKey = Packaging, DisplayName = "成品包装编号", Prefix = "P", DateFormat = "yyMMdd", PrefixDateSeparator = "", SeqSeparator = "-", SeqDigits = 3, DisplayOrder = 14, MaxLength = 20, Remark = "如 P261115-001" },
        new() { RuleKey = Customer, DisplayName = "客户编码", Prefix = "KH", DateFormat = "", PrefixDateSeparator = "", SeqSeparator = "", SeqDigits = 4, DisplayOrder = 15, MaxLength = 20, Remark = "如 KH0001" },
        new() { RuleKey = Supplier, DisplayName = "供应商编码", Prefix = "SU", DateFormat = "", PrefixDateSeparator = "", SeqSeparator = "", SeqDigits = 4, DisplayOrder = 16, MaxLength = 20, Remark = "如 SU0001" },
        new() { RuleKey = OutsourceVendor, DisplayName = "委外单位编码", Prefix = "WV", DateFormat = "", PrefixDateSeparator = "", SeqSeparator = "", SeqDigits = 4, DisplayOrder = 17, MaxLength = 20, Remark = "如 WV0001" },
    };

    private static readonly Dictionary<string, NumberingRuleDefinition> DefaultMap =
        Defaults.ToDictionary(d => d.RuleKey, StringComparer.OrdinalIgnoreCase);

    /// <summary>按 RuleKey 查找默认规则（未找到返回 null）</summary>
    public static NumberingRuleDefinition? Find(string? ruleKey)
        => ruleKey != null && DefaultMap.TryGetValue(ruleKey, out var def) ? def : null;

    /// <summary>按 RuleKey 取默认规则（未找到抛异常，仅用于内部固定键调用）</summary>
    public static NumberingRuleDefinition GetDefault(string ruleKey)
        => Find(ruleKey) ?? throw new ArgumentOutOfRangeException(nameof(ruleKey), $"未知的编号规则键：{ruleKey}");
}
