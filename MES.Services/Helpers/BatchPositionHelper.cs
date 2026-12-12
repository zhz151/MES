using MES.Core.Constants;
using MES.Data.Entities.Batch;
using MES.Services.Extensions;

namespace MES.Services.Helpers;

/// <summary>
/// 批次当前位置建议：巡检等「按批次带出定位」场景的默认值来源。
/// <para>
/// 口径与生产执行计划保持一致：<c>当前工段未完工 → 当前工段（在产）</c>；
/// <c>已完工 / 尚未开工 → 下一工段（待产）</c>。
/// 只给默认值与排序建议，调用方仍须保留全部生产模式/工段供用户改选。
/// </para>
/// </summary>
public sealed record BatchPositionSuggestion(
    int? ProcessGroupId,
    string? SectionKey,
    bool IsPending)
{
    public static readonly BatchPositionSuggestion None = new(null, null, false);
}

public static class BatchPositionHelper
{
    /// <summary>
    /// 解析批次当前位置。返回的工段为英文 Key；解析不到时返回 <see cref="BatchPositionSuggestion.None"/>。
    /// </summary>
    public static BatchPositionSuggestion Resolve(
        string? currentGroupName,
        string? currentSectionName,
        bool? currentSectionCompleted,
        string? nextSectionName,
        IEnumerable<ProcessGroup> processGroups)
    {
        var pgs = processGroups?
            .OrderBy(pg => pg.SequenceNumber)
            .ThenBy(pg => pg.Id)
            .ToList() ?? new List<ProcessGroup>();
        if (pgs.Count == 0) return BatchPositionSuggestion.None;

        // 与 BatchPlanService / ProductionRecordService 同口径：
        // 当前工段明确未完工 → 在产；已完工或尚未开工（CurrentSectionCompleted 为 null）→ 待产下一工段
        var onCurrent = currentSectionCompleted == false && !string.IsNullOrWhiteSpace(currentSectionName);

        var sectionKey = NormalizeSectionKey(onCurrent ? currentSectionName : nextSectionName);
        if (sectionKey == null) return BatchPositionSuggestion.None;

        if (onCurrent)
        {
            var currentPg = FindByName(pgs, currentGroupName);
            if (currentPg != null && ContainsSection(currentPg, sectionKey))
                return new BatchPositionSuggestion(currentPg.Id, sectionKey, false);

            // 兜底：按工段 Key 找第一个包含它的生产模式（批次 CurrentGroupName 缺失/改名时）
            var owner = pgs.FirstOrDefault(pg => ContainsSection(pg, sectionKey));
            return owner == null
                ? BatchPositionSuggestion.None
                : new BatchPositionSuggestion(owner.Id, sectionKey, false);
        }

        // 待产：优先按全局工位序定位（同一工段可能出现在多个生产模式，仅按工段名取首个会错配）
        var currentPgForMap = FindByName(pgs, currentGroupName);
        if (currentPgForMap != null)
        {
            var map = pgs.BuildGlobalSectionSequenceMap();
            var currentSeq = map.GetGlobalSectionSequence(currentPgForMap.Id, currentSectionName);
            if (currentSeq.HasValue)
            {
                var resolved = map.ResolveByGlobalSequence(currentSeq.Value + 1);
                if (resolved.HasValue
                    && string.Equals(resolved.Value.SectionKey, sectionKey, StringComparison.OrdinalIgnoreCase))
                    return new BatchPositionSuggestion(resolved.Value.ProcessGroupId, sectionKey, true);
            }
        }

        var fallbackOwner = pgs.FirstOrDefault(pg => ContainsSection(pg, sectionKey));
        return fallbackOwner == null
            ? BatchPositionSuggestion.None
            : new BatchPositionSuggestion(fallbackOwner.Id, sectionKey, true);
    }

    /// <summary>工段值归一为稳定 Key（兼容中文名/别名与成品检验老枚举名）。</summary>
    private static string? NormalizeSectionKey(string? value)
        => SectionKeys.ToKey(value) ?? InspectionItemDefs.ToSectionKey(value);

    private static ProcessGroup? FindByName(List<ProcessGroup> pgs, string? processName)
        => string.IsNullOrWhiteSpace(processName)
            ? null
            : pgs.FirstOrDefault(pg => string.Equals(pg.ProcessName, processName, StringComparison.OrdinalIgnoreCase));

    private static bool ContainsSection(ProcessGroup pg, string sectionKey)
        => pg.GetNonEmptySectionKeys()
            .Any(s => string.Equals(s.SectionKey, sectionKey, StringComparison.OrdinalIgnoreCase));
}
