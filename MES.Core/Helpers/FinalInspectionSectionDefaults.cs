using MES.Core.Constants;
using MES.Core.Enums;

namespace MES.Core.Helpers;

/// <summary>
/// 「成检」生产模式（<see cref="ProcessKeys.AdditionalFinalInspection"/>）的固定工段（2026-10-17）。
/// <para>
/// 定尺（Fixed / MultiFixed）= 表检 → 内窥 → 水压 → 包装入库；
/// 非定尺（NonFixed / Range）= 表检 → 内窥 → 包装入库。
/// </para>
/// <para>
/// 2026-11-15：「包装入库」与「普通入库」在同一生产模式互斥（只能二选一），
/// 默认只填「包装入库」—— 成品包装台账即成品入库凭证，其数据源为「成品包装」记录。
/// </para>
/// <para>
/// 「成检到料」已于 2026-10-18 从系统中删除（不再人工登记）；进入成检阶段的批次视为已到料。
/// </para>
/// </summary>
public static class FinalInspectionSectionDefaults
{
    private static readonly string[] FixedFamilySections =
    [
        SectionDefs.Inspection,
        SectionDefs.Endoscopy,
        SectionDefs.HydrostaticPressure,
        SectionDefs.Packing
    ];

    private static readonly string[] NonFixedSections =
    [
        SectionDefs.Inspection,
        SectionDefs.Endoscopy,
        SectionDefs.Packing
    ];

    /// <summary>按「是否定尺族」返回成检行应填的工段 Key（顺序即执行序号 1..N）。</summary>
    public static IReadOnlyList<string> GetSectionKeys(bool isFixedFamily)
        => isFixedFamily ? FixedFamilySections : NonFixedSections;

    /// <summary>按长度状态字符串（ProductionBatch.LengthStatus 等快照列）返回成检行工段 Key；空串视为非定尺族。</summary>
    public static IReadOnlyList<string> GetSectionKeys(string? lengthStatus)
        => GetSectionKeys(lengthStatus.IsFixedFamily());

    /// <summary>按可空长度状态值返回成检行工段 Key；null 视为非定尺族。</summary>
    public static IReadOnlyList<string> GetSectionKeys(LengthStatus? lengthStatus)
        => GetSectionKeys(lengthStatus.IsFixedFamily());
}
