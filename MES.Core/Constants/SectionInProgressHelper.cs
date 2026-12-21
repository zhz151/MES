namespace MES.Core.Constants;

/// <summary>
/// 工段「生产中」状态支持判定（2026-12-21）。
/// 仅变形三工段（冷轧/冷拔/其它变形）与去油/酸洗存在「生产中」状态（完工目标 false），
/// 其余工段（检验项、成品包装、入库及其它普通生产工段）均「有记录即完工」，不存在「生产中」。
/// 与 <c>ProductionRecordService.ComputeBatchTrackingCore</c> 的 CurrentSectionCompleted 判定同口径。
/// </summary>
public static class SectionInProgressHelper
{
    /// <summary>支持「生产中」状态的工段集合（英文 Key，OrdinalIgnoreCase）。</summary>
    public static readonly HashSet<string> SupportedSections = new(StringComparer.OrdinalIgnoreCase)
    {
        SectionKeys.ColdRolling,
        SectionKeys.ColdDraw,
        SectionKeys.OtherDeformation,
        SectionKeys.Degrease,
        SectionKeys.Pickle
    };

    /// <summary>指定工段是否存在「生产中」状态。入参可为稳定 Key 或中文名；空/未知返回 false。</summary>
    public static bool SupportsInProgress(string? sectionKeyOrName)
    {
        if (string.IsNullOrWhiteSpace(sectionKeyOrName)) return false;
        var trimmed = sectionKeyOrName.Trim();
        var key = SectionKeys.ToKey(trimmed) ?? trimmed;
        return SupportedSections.Contains(key);
    }
}
