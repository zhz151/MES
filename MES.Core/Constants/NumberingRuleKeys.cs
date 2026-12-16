namespace MES.Core.Constants;

/// <summary>
/// 单据编号规则配置键（ConfigParameter 类目 NumberingRule，2026-12-16 新增）。
/// 配置项为「流水号位数」（ConfigParameters.ParamValue 为 decimal，前缀字符/日期格式仍由共享 Helper 常量承载）。
/// </summary>
public static class NumberingRuleKeys
{
    public const string Category = "NumberingRule";

    public const string PurchaseOrderSeqDigitsKey = "PurchaseOrderSeqDigits";
    public const decimal PurchaseOrderSeqDigitsDefault = 3m;

    public const string SubcontractOrderSeqDigitsKey = "SubcontractOrderSeqDigits";
    public const decimal SubcontractOrderSeqDigitsDefault = 3m;

    public const string SubcontractFinishedSeqDigitsKey = "SubcontractFinishedSeqDigits";
    public const decimal SubcontractFinishedSeqDigitsDefault = 3m;

    public const string EntrustedProcessingSeqDigitsKey = "EntrustedProcessingSeqDigits";
    public const decimal EntrustedProcessingSeqDigitsDefault = 2m;

    public const string EntrustedInventorySeqDigitsKey = "EntrustedInventorySeqDigits";
    public const decimal EntrustedInventorySeqDigitsDefault = 3m;

    public const string WarehouseInboundSeqDigitsKey = "WarehouseInboundSeqDigits";
    public const decimal WarehouseInboundSeqDigitsDefault = 3m;

    public const string EquipmentSeqDigitsKey = "EquipmentSeqDigits";
    public const decimal EquipmentSeqDigitsDefault = 3m;

    /// <summary>设备域单据编号（点检 DJ- / 保养 BY- / 维修 WX-）流水位数</summary>
    public const string EquipmentOrderSeqDigitsKey = "EquipmentOrderSeqDigits";
    public const decimal EquipmentOrderSeqDigitsDefault = 3m;

    public const string BatchNoSeqDigitsKey = "BatchNoSeqDigits";
    public const decimal BatchNoSeqDigitsDefault = 4m;

    public const string CertificateSeqDigitsKey = "CertificateSeqDigits";
    public const decimal CertificateSeqDigitsDefault = 2m;

    /// <summary>档案编码（客户 CU / 供应商 SU / 委外单位 WV）流水位数，默认 4 位（原 2 字母前缀 + 4 位 = 6 位固定）</summary>
    public const string ArchiveSeqDigitsKey = "ArchiveSeqDigits";
    public const decimal ArchiveSeqDigitsDefault = 4m;

    /// <summary>解析流水号位数：非正回退默认，范围 1~9</summary>
    public static int ResolveSeqDigits(decimal? configured, decimal defaultValue)
        => configured is > 0 ? (int)System.Math.Clamp(configured.Value, 1m, 9m) : (int)defaultValue;
}
