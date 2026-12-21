using MES.Core.Constants;
using MES.Data.Entities.Batch;
using MES.Data.Entities.WorkOrder;
using MES.Services.Extensions;

namespace MES.Services.Helpers;

/// <summary>
/// 「生产执行节点待量」共享计算器 —— 工单执行读模型（<c>WorkOrderExecutionService</c>）与订单进度树
/// （<c>OrderProgressQueryService</c>）同源，消除两侧口径漂移。
///
/// 节点集 = 生产模式定义（<c>ProcessDefinitions</c>）中所有启用项，按 <c>DisplayOrder</c> 排序，**含「成检」**。
/// 每个节点带「主工段（MainSection）」：批次未到达该生产模式的主工段即为该模式待产；
/// 已到达但未越过主工段（当前工段序号 ≤ 主工段序号且主工段未完成）仍在产；越过主工段即视为该节点已完成。
///
/// ⚠️ 前置条件：入参批次的 <see cref="ProductionBatch.ProcessGroups"/> 必须已加载
/// （查询侧须 <c>Include(b =&gt; b.ProcessGroups)</c>）。未加载时该集合为空 → 全部批次判定为「不适用」→ 各节点待量恒为 0，
/// **不会抛异常**，属静默口径错误。
/// </summary>
public static class ProductionPendingNodeHelper
{
    /// <summary>
    /// 单个待量节点定义：<paramref name="Key"/> = 生产模式英文 Key（存储/排序契约），
    /// <paramref name="Label"/> = 配置表显示名，<paramref name="MainSection"/> = 主工段（SectionKey）。
    /// </summary>
    public sealed record PendingNodeDef(string Key, string Label, string MainSection);

    /// <summary>节点名单中的批次引用（重量为该批 CurrentValidWeight，未填按 0）</summary>
    public sealed record BatchRef(int BatchId, string ProductionBatchNo, decimal WeightKg);

    /// <summary>
    /// 单节点待量：<paramref name="TotalKg"/> = 在产 + 在途合计（= 该节点「待产」量，语义为「尚未完成此节点」）。
    /// <paramref name="InProgress"/> = 批次已在该生产模式内（当前模式序号 == 目标序号且未越过主工段）；
    /// <paramref name="InTransit"/> = 批次尚未到达该生产模式（当前模式序号 &lt; 目标序号）。
    /// 恒有 Σ在产 + Σ在途 == TotalKg（分段只是对同一命中集合分区）。
    /// 两段名单均按生产批号 Ordinal 升序（稳定可测，不依赖 ProcessGroups 组序）。
    /// </summary>
    public sealed record NodePending(
        decimal TotalKg,
        IReadOnlyList<BatchRef> InProgress,
        IReadOnlyList<BatchRef> InTransit);

    /// <summary>
    /// 由配置表启用生产模式构造节点定义（按 <c>DisplayOrder</c> 升序）。
    /// 无需主工段/Key 为空的行跳过（正常数据下不会出现，校验层已强制非空）。
    /// </summary>
    public static List<PendingNodeDef> BuildNodeDefs(IEnumerable<ProcessInfoDto> processes)
        => processes
            .Where(p => p.IsEnabled
                     && !string.IsNullOrEmpty(p.ProcessKey)
                     && !string.IsNullOrEmpty(p.MainSection))
            .OrderBy(p => p.DisplayOrder)
            .Select(p => new PendingNodeDef(p.ProcessKey, p.ProcessName, p.MainSection))
            .ToList();

    /// <summary>
    /// 参与待量计算的批次：仅排除「完成」态（成检在产批次计入待量）。
    /// </summary>
    public static List<ProductionBatch> ActiveBatches(IEnumerable<ProductionBatch> batches)
        => batches.Where(b => b.Status != BatchStatus.Completed).ToList();

    /// <summary>
    /// 按配置节点计算待量（返回 Key → <see cref="NodePending"/>，OrdinalIgnoreCase）。
    /// <paramref name="batches"/> 应已由 <see cref="ActiveBatches"/> 过滤（方法内保留「已完成 → 跳过」的二次守卫）。
    /// 本方法为纯内存计算，可对「同工单全部批次的并集」一次调用（逐批可加）。
    /// </summary>
    public static Dictionary<string, NodePending> Compute(
        IReadOnlyList<ProductionBatch> batches,
        IReadOnlyList<PendingNodeDef> nodes,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        // 流程名归一：ProcessGroup.ProcessName / CurrentGroupName 混存英文 Key 与显示名（如 ColdRoll60 / LG60），
        // 统一经别名映射归一为稳定 ProcessKey 后再与节点 def.Key 比较。
        string Norm(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            var v = value.Trim();
            if (processAliasMap != null && processAliasMap.TryGetValue(v, out var key) && !string.IsNullOrEmpty(key))
                return key;
            return ProcessKeys.ToKey(v) ?? v;
        }

        // 预置容器：每节点一段在产 + 一段在途（避免命中时反复建集合）
        var inProgress = new Dictionary<string, List<BatchRef>>(StringComparer.OrdinalIgnoreCase);
        var inTransit = new Dictionary<string, List<BatchRef>>(StringComparer.OrdinalIgnoreCase);
        var totals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in nodes)
        {
            inProgress[def.Key] = new List<BatchRef>();
            inTransit[def.Key] = new List<BatchRef>();
            totals[def.Key] = 0m;
        }

        foreach (var batch in batches)
        {
            if (batch.Status == BatchStatus.Completed)
                continue;
            if (batch.ProcessGroups == null || batch.ProcessGroups.Count == 0)
                continue;

            // 生产模式名（归一后）→ ProcessGroup（同名去重取首条）
            var pgMap = batch.ProcessGroups
                .Where(pg => !string.IsNullOrEmpty(pg.ProcessName))
                .GroupBy(pg => Norm(pg.ProcessName), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            // 批次当前生产模式序号（未投产 = 0）
            int currentSeq = 0;
            ProcessGroup? currentPg = null;
            bool hasCurrent = !string.IsNullOrEmpty(batch.CurrentGroupName)
                && pgMap.TryGetValue(Norm(batch.CurrentGroupName), out currentPg);
            if (hasCurrent) currentSeq = currentPg!.SequenceNumber;

            var batchWeight = batch.CurrentValidWeight ?? 0m;
            var batchRef = new BatchRef(batch.Id, batch.ProductionBatchNo, batchWeight);

            foreach (var def in nodes)
            {
                // 该批次无此生产模式 → 节点不适用
                if (!pgMap.TryGetValue(Norm(def.Key), out var targetPg))
                    continue;

                // 该生产模式不含主工段 → 无法判定，跳过（正常配置不会出现）
                var mainSectionSeq = targetPg.GetSectionSequence(def.MainSection);
                if (mainSectionSeq == null)
                    continue;

                var targetSeq = targetPg.SequenceNumber;

                if (currentSeq < targetSeq)
                {
                    // 批次尚未到达此生产模式 → 在途
                    totals[def.Key] += batchWeight;
                    inTransit[def.Key].Add(batchRef);
                }
                else if (currentSeq == targetSeq)
                {
                    // 同序号但当前模式不是该节点（罕见）→ 不计
                    if (!hasCurrent || !string.Equals(Norm(batch.CurrentGroupName), Norm(def.Key), StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (IsMainSectionPending(batch, targetPg, mainSectionSeq.Value))
                    {
                        totals[def.Key] += batchWeight;
                        inProgress[def.Key].Add(batchRef);
                    }
                }
                // currentSeq > targetSeq → 已越过此生产模式 → 不计
            }
        }

        var result = new Dictionary<string, NodePending>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in nodes)
        {
            result[def.Key] = new NodePending(
                totals[def.Key],
                SortByBatchNo(inProgress[def.Key]),
                SortByBatchNo(inTransit[def.Key]));
        }
        return result;
    }

    /// <summary>
    /// 批次是否仍在主工段待产：未开始任何工段 / 当前工段在主工段之前 → 待产；
    /// 当前工段即主工段且未完成 → 待产；已完成主工段或已越过 → 不再待产。
    /// </summary>
    private static bool IsMainSectionPending(ProductionBatch batch, ProcessGroup pg, int mainSectionSeq)
    {
        // 已进入该生产模式但未开始任何工段 → 视为未到达主工段
        if (string.IsNullOrEmpty(batch.CurrentSectionName))
            return true;

        var currentSectionSeq = pg.GetSectionSequence(batch.CurrentSectionName);
        // 当前工段不属此模式（数据异常）→ 保守视为待产
        if (currentSectionSeq == null)
            return true;

        if (currentSectionSeq.Value < mainSectionSeq)
            return true; // 尚未到达主工段

        if (currentSectionSeq.Value == mainSectionSeq)
            return batch.CurrentSectionCompleted != true; // 正在主工段，未完成则待产

        return false; // 已越过主工段
    }

    /// <summary>段内批次按生产批号 Ordinal 升序（显式排序，勿依赖集合插入序）</summary>
    private static List<BatchRef> SortByBatchNo(List<BatchRef> batches)
        => batches.OrderBy(b => b.ProductionBatchNo, StringComparer.Ordinal).ToList();

    /// <summary>节点 Key → 待量合计</summary>
    public static Dictionary<string, decimal> Totals(
        IReadOnlyDictionary<string, NodePending> pending,
        IReadOnlyList<PendingNodeDef> nodes)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in nodes)
            result[def.Key] = pending.TryGetValue(def.Key, out var node) ? node.TotalKg : 0m;
        return result;
    }

    /// <summary>
    /// 把计算结果写入 <see cref="WorkOrderExecutionSummary.PendingSections"/> 的 16 个成员
    /// （赋值为 0 时写 null，与原实现一致）。
    /// </summary>
    public static void ApplyTo(WorkOrderExecutionSummary summary, IReadOnlyDictionary<string, NodePending> pending)
    {
        decimal? Val(string key) => pending.TryGetValue(key, out var node) && node.TotalKg > 0 ? node.TotalKg : null;

        var ps = summary.PendingSections ??= new PendingSectionValues();
        ps.RoughTubeProcessing = Val(ProcessKeys.RoughTubeProcessing);
        ps.InProcessRepair = Val(ProcessKeys.InProcessRepair);
        ps.ColdRoll110 = Val(ProcessKeys.ColdRoll110);
        ps.ColdRoll90 = Val(ProcessKeys.ColdRoll90);
        ps.ColdRoll60 = Val(ProcessKeys.ColdRoll60);
        ps.ColdRoll50 = Val(ProcessKeys.ColdRoll50);
        ps.ColdRoll30 = Val(ProcessKeys.ColdRoll30);
        ps.ColdRoll20 = Val(ProcessKeys.ColdRoll20);
        ps.LD50 = Val(ProcessKeys.LD50);
        ps.ThreeRollColdRoll = Val(ProcessKeys.ThreeRollColdRoll);
        ps.LD15 = Val(ProcessKeys.LD15);
        ps.ColdDraw = Val(ProcessKeys.ColdDraw);
        ps.PipeBending = Val(ProcessKeys.PipeBending);
        ps.PipeCorrugating = Val(ProcessKeys.PipeCorrugating);
        ps.PipeFinning = Val(ProcessKeys.PipeFinning);
        ps.AdditionalFinalInspection = Val(ProcessKeys.AdditionalFinalInspection);
    }
}
