using MES.Core.Constants;

namespace MES.Core.Helpers;

/// <summary>
/// 成检模式判定（2026-10-18 起唯一判定依据：生产模式名称）
/// 成品检验 / 质量过程跟踪两处共用，避免各写一份产生漂移。
/// </summary>
public static class InspectionModeHelper
{
    /// <summary>
    /// 是否「成检」生产模式：名称为「成检」→ true；名称为空（历史数据）→ 按成检保守；其它 → false。
    /// </summary>
    public static bool IsFinalInspectionMode(string? processName)
        => string.IsNullOrWhiteSpace(processName)
        || string.Equals(processName, ProcessKeys.AdditionalFinalInspection, StringComparison.OrdinalIgnoreCase);
}
