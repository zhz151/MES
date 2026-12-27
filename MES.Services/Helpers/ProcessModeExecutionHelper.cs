using MES.Core.Constants;
using MES.Data.Entities.Batch;
using MES.Services.Extensions;

namespace MES.Services.Helpers;

/// <summary>
/// 生产模式执行口径统一出口（2026-12-27 抽共享：生产记录创建 / 检验记录创建·批量 / 批次列表流转判定 共用）。
/// <para>
/// 「生产模式已执行」= 该模式任一工段有生产记录 / 检验记录（ProcessGroupId 非空）/ 被委外区间覆盖。
/// 只判定模式级「是否已开始」，<b>不要求模式内工段按顺序执行</b>（实际生产存在不固定按工段顺序生产的场景）。
/// </para>
/// </summary>
public static class ProcessModeExecutionHelper
{
    /// <summary>
    /// 取批内「严格更靠前」的生产模式：
    /// 只认 SequenceNumber 严格更小的模式（并列号异常存量按同一道处理，不互相前置），
    /// 按 SequenceNumber、Id 升序返回。
    /// </summary>
    public static List<ProcessGroup> GetPriorProcessGroups(IReadOnlyCollection<ProcessGroup>? batchGroups, ProcessGroup? current)
    {
        if (batchGroups == null || current == null) return new List<ProcessGroup>();
        return batchGroups
            .Where(pg => pg.SequenceNumber < current.SequenceNumber)
            .OrderBy(pg => pg.SequenceNumber)
            .ThenBy(pg => pg.Id)
            .ToList();
    }

    /// <summary>
    /// 展开委外记录覆盖的（生产模式, 工段 Key）集合：按全局工位号区间 [起始, 截止] 展开（加工贯穿区间全部工位）。
    /// 截止工段/生产模式为空（或 ≤0）时视同起始（单工段）；
    /// 区间展开为空（起止不在批次映射内，如工段已从生产模式移除的存量脏数据）时，回退为起止单点（去重）。
    /// </summary>
    public static List<(int ProcessGroupId, string SectionKey)> ExpandCoveredSections(
        Dictionary<(int ProcessGroupId, string SectionKey), int>? globalSeqMap,
        int processGroupId,
        string? sectionName,
        int endProcessGroupId,
        string? endSectionName)
    {
        var endPgId = endProcessGroupId > 0 ? endProcessGroupId : processGroupId;
        var endSection = string.IsNullOrWhiteSpace(endSectionName) ? sectionName : endSectionName;

        if (globalSeqMap != null)
        {
            var range = globalSeqMap.EnumerateSectionRange(processGroupId, sectionName, endPgId, endSection);
            if (range.Count > 0) return range;
        }

        // 兜底：起止不在批次映射内 → 按非空起止单点计入（起止相同只记一条）
        var fallback = new List<(int ProcessGroupId, string SectionKey)>();
        var startKey = SectionKeys.ToKey(sectionName) ?? sectionName;
        if (processGroupId > 0 && !string.IsNullOrWhiteSpace(startKey))
            fallback.Add((processGroupId, startKey!));
        var endKey = SectionKeys.ToKey(endSection) ?? endSection;
        if (endPgId > 0 && !string.IsNullOrWhiteSpace(endKey)
            && (endPgId != processGroupId || !string.Equals(endKey, startKey, StringComparison.OrdinalIgnoreCase)))
            fallback.Add((endPgId, endKey!));
        return fallback;
    }
}
