namespace MES.Core.Constants;

/// <summary>
/// 排程档位（完成档 CompletionType / 待轧档 RollType）与批次的匹配规则共享出口（Model B）。
/// 冷轧排程 <c>ColdRollPlanService</c> 与批次计划 <c>BatchPlanService</c> 共用同一份档位语义，
/// 避免两处各自维护 switch 导致口径漂移。
/// </summary>
public static class ScheduleTierMatcher
{
    /// <summary>
    /// 关注生产模式是否与当前冷轧层匹配（两侧均经 <see cref="ProcessKeys.ToKey"/> 归一后 OrdinalIgnoreCase 比较）。
    /// </summary>
    public static bool AttentionMatchesLayer(string? attentionProcess, string? layerProcessType)
    {
        if (string.IsNullOrEmpty(attentionProcess) || string.IsNullOrEmpty(layerProcessType))
            return false;

        var attnKey = ProcessKeys.ToKey(attentionProcess) ?? attentionProcess;
        var layerKey = ProcessKeys.ToKey(layerProcessType) ?? layerProcessType;
        return string.Equals(attnKey, layerKey, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 档位是否对批次生效：
    /// All/Subsequent=全量；CrOnly=优先急(正常流转∧关注==该冷轧层)；
    /// Urgent/Partial1=优先急/顺位急(正常流转)；Partial2=A+/A急(IsUrgent)；
    /// Partial3=A+/A急 或 B顺；None/未知/空=不生效。
    /// </summary>
    public static bool Matches(
        string? scheduleType,
        bool isUrgent,
        bool isNormal,
        bool attentionMatchesThisLayer,
        string? urgencyLevel)
    {
        return scheduleType switch
        {
            "All" or "Subsequent" => true,
            "CrOnly" => isUrgent && isNormal && attentionMatchesThisLayer,
            "Urgent" or "Partial1" => isUrgent && isNormal,
            "Partial2" => isUrgent,
            "Partial3" => isUrgent || urgencyLevel == UrgencyLevelKeys.BOrder,
            _ => false,
        };
    }
}
