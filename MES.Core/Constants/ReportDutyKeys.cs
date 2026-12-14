namespace MES.Core.Constants;

/// <summary>
/// 员工「报工职责」字典常量。存储为英文 Key 逗号串（Employee.ReportDuties），
/// 用于「工段+生产模式」匹配不适用的特殊现场报工人员候选（称重/委外经办/巡检）。
/// 设备域与化验域的 Key 当前仅预留字典行，暂不接入任何页面候选过滤。
/// </summary>
public static class ReportDutyKeys
{
    // ========== 8 个报工职责英文 Key 常量 ==========
    /// <summary>称重（轧拉坯称重）</summary>
    public const string Weighing = "Weighing";

    /// <summary>委外经办（委外发出 + 委外回收合并）</summary>
    public const string OutsourceHandling = "OutsourceHandling";

    /// <summary>巡检</summary>
    public const string Patrol = "Patrol";

    /// <summary>设备点检（预留）</summary>
    public const string EquipmentInspection = "EquipmentInspection";

    /// <summary>设备维修（预留）</summary>
    public const string EquipmentRepair = "EquipmentRepair";

    /// <summary>设备保养（预留）</summary>
    public const string EquipmentMaintenance = "EquipmentMaintenance";

    /// <summary>理化检验（预留）</summary>
    public const string LabInspection = "LabInspection";

    /// <summary>无损检验（预留）</summary>
    public const string NdtInspection = "NdtInspection";

    /// <summary>所有报工职责 Key 的有序列表</summary>
    public static readonly string[] All =
    [
        Weighing, OutsourceHandling, Patrol,
        EquipmentInspection, EquipmentRepair, EquipmentMaintenance,
        LabInspection, NdtInspection
    ];

    /// <summary>Key → 中文（显示兜底）</summary>
    public static readonly IReadOnlyDictionary<string, string> KeyToChinese =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Weighing] = "称重",
            [OutsourceHandling] = "委外经办",
            [Patrol] = "巡检",
            [EquipmentInspection] = "设备点检",
            [EquipmentRepair] = "设备维修",
            [EquipmentMaintenance] = "设备保养",
            [LabInspection] = "理化检验",
            [NdtInspection] = "无损检验",
        };

    /// <summary>中文 → Key（存量归一用）</summary>
    public static readonly IReadOnlyDictionary<string, string> ChineseToKey =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["称重"] = Weighing,
            ["委外经办"] = OutsourceHandling,
            ["巡检"] = Patrol,
            ["设备点检"] = EquipmentInspection,
            ["设备维修"] = EquipmentRepair,
            ["设备保养"] = EquipmentMaintenance,
            ["理化检验"] = LabInspection,
            ["无损检验"] = NdtInspection,
        };

    private static readonly HashSet<string> KeySet = new(All, StringComparer.Ordinal);

    /// <summary>是否为合法报工职责 Key（Ordinal）</summary>
    public static bool IsKey(string? value)
        => !string.IsNullOrEmpty(value) && KeySet.Contains(value!);

    /// <summary>归一为稳定 Key：已是 Key 原样返回；中文反查；未知返回 null。</summary>
    public static string? ToKey(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (KeySet.Contains(value)) return value;
        return ChineseToKey.TryGetValue(value, out var key) ? key : null;
    }

    /// <summary>归一为显示中文：Key → 中文；已是中文（存量）原样返回；未知返回 null。</summary>
    public static string? ToChinese(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (KeyToChinese.TryGetValue(value, out var cn)) return cn;
        return value;
    }
}
