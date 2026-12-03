namespace MES.Core.Constants;

/// <summary>
/// 原锁类型（RawMaterialLockRemark）三类英文稳定 Key 常量及双向映射。
/// 存储层与后端匹配一律使用英文 Key（ImprovePlan/ExecutePlan/QualityReplenish），
/// 显示层使用中文（完善用料/执行用料/质量补料，2026-11-14 由 6 字收敛为 4 字，三档结构统一）。由 WorkOrderExecutionService
/// 在 ScheduleStage=2（原料锁定）工单级判定产生，属固定三值状态机（枚举化，非配置字典）。
/// 存量中文值经 ToKey/ToChinese 幂等兼容（2026-08-06 英文 Key 化后由迁移统一转英文）。
/// <para>
/// ⚠️ 2026-11-13：「生产返整补足」（原 <c>ExecuteRework</c>）已随「返整」概念移除整体删除，
/// 该类由四值收敛为三值；真库存量 0 条，无需数据迁移。
/// </para>
/// </summary>
public static class RawMaterialLockRemarkKeys
{
    /// <summary>质量补料：投料已满足/超量（料已投够）但流转产出未达满足线</summary>
    public const string QualityReplenish = "QualityReplenish";

    /// <summary>执行用料：投料不满足但计划状态满足/超量，需按用料计划投料</summary>
    public const string ExecutePlan = "ExecutePlan";

    /// <summary>完善用料：投料不满足且用料计划不完善，需先完善用料计划</summary>
    public const string ImprovePlan = "ImprovePlan";

    /// <summary>
    /// 全部三类 Key 有序列表（同时是「待投原料 / 待投料量 / 用料计划」矩阵的行序）：
    /// 完善用料 → 执行用料 → 质量补料（2026-09-17 用户指定顺序，删除返整档后顺延）
    /// </summary>
    public static readonly string[] All =
    [
        ImprovePlan, ExecutePlan, QualityReplenish
    ];

    /// <summary>Key → 规范中文（显示兜底）</summary>
    public static readonly IReadOnlyDictionary<string, string> KeyToChinese =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [QualityReplenish] = "质量补料",
            [ExecutePlan] = "执行用料",
            [ImprovePlan] = "完善用料",
        };

    /// <summary>规范中文 → Key（迁移前存量归一用；含旧前缀名兼容）</summary>
    public static readonly IReadOnlyDictionary<string, string> ChineseToKey =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["质量补料"] = QualityReplenish,
            ["执行用料"] = ExecutePlan,
            ["完善用料"] = ImprovePlan,
            // 旧显示名兼容（2026-11-14 由 6 字改 4 字前的值）
            ["执行用料计划"] = ExecutePlan,
            ["完善用料计划"] = ImprovePlan,
            // 旧前缀名兼容（2026-09-07 更名前的 A质量补料/C执行计划/D完善计划）
            ["A质量补料"] = QualityReplenish,
            ["C执行计划"] = ExecutePlan,
            ["D完善计划"] = ImprovePlan,
        };

    private static readonly HashSet<string> KeySet = new(All, StringComparer.Ordinal);

    /// <summary>是否为合法三类 Key（Ordinal）</summary>
    public static bool IsKey(string? value)
        => !string.IsNullOrEmpty(value) && KeySet.Contains(value!);

    /// <summary>归一为稳定 Key：已是 Key 原样返回；中文反查；未知返回 null</summary>
    public static string? ToKey(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (KeySet.Contains(value)) return value;
        return ChineseToKey.TryGetValue(value, out var key) ? key : null;
    }

    /// <summary>归一为显示中文：Key → 中文；已是中文（迁移前存量）原样返回；未知返回 null</summary>
    public static string? ToChinese(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (KeyToChinese.TryGetValue(value, out var cn)) return cn;
        return value;
    }
}
