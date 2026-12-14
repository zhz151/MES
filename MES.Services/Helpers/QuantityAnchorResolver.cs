using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Quality;
using MES.Services.Extensions;

namespace MES.Services.Helpers;

/// <summary>
/// 支数锚点解析器 —— 全仓「加工支数/重量自动回填」唯一口径（2026-12-13，2026-12-14 增补第 5 类）。
/// <para>
/// 支数锚点来自 5 类点位（其中「断切 / 定尺」是支数变化点位），其它工段取「距目标最近且不晚于目标」的锚点值：
/// </para>
/// <list type="number">
/// <item><b>投料</b>：批次领料/投料明细合计（<see cref="ProductionBatch.InputQuantity"/> / <see cref="ProductionBatch.InputWeight"/>），位置 -∞；</item>
/// <item><b>称重</b>：<see cref="BatchWeighing"/>，挂在「下生产模式」、物理位于上一生产模式的结束处，
/// 因此位置记为 (所属模式序号, 0)，即位于该模式全部工段之前；同模式多次称重取最近一次（称重日/Id 倒序）；</item>
/// <item><b>断切</b> / <b>定尺</b>：该工段已登记生产记录的<b>累计</b>支数与重量，位置为 (模式序号, 工段序号)；</item>
/// <item><b>流转</b>（2026-12-14）：<b>过程检验</b>记录的流转支数 <see cref="QualityInspectionRecord.QualifiedQuantity"/>，
/// 位置为 (所属模式序号, 检验项工段序号)。只认过程检（非「成检」模式行）；成检同批次可多条、不代表单条流转量，不参与。
/// 重量按「本记录单支重 × 流转支数」折算，本记录缺重量时回退该位置之前最近锚点的单支重。
/// <b>同模式前序过程检记录参与锚点</b>（2026-12-14 修订）：其单支重已含本道次加工损耗，
/// 最终选中的锚点若来自当前生产模式的过程检记录，通过 <see cref="Result.IsSameModeInspectionAnchor"/> 标记，
/// 调用方<b>不得再扣一次本道次损耗</b>；目标工段即该检验项自身时跳过自身，避免自引用。</item>
/// </list>
/// <para>
/// 目标为普通工段时取其「最近前序锚点（含当期）」；目标为断切/定尺本行时，取<b>其之前</b>的锚点
/// （不把本工段已登记累计当作本行默认值），再由调用方乘以本模式断切倍率作为建议值。
/// </para>
/// <para>
/// ⚠️ 本解析器只读「已落库」数据。新建页中尚未保存的断切/定尺行需由页面自身做内存覆盖
/// （见生产记录新建页的跨行重算逻辑）。
/// </para>
/// </summary>
public static class QuantityAnchorResolver
{
    /// <summary>锚点来源：批次原始投料（未经前序工序损耗 / 断切倍率，调用方需按本道次理论值投影）。</summary>
    public const string SourceInput = "投料";

    /// <summary>锚点来源：过程检验流转支数（2026-12-14 新增第 5 类锚点）。</summary>
    public const string SourceTransfer = "流转";

    /// <summary>
    /// 锚点解析结果。
    /// </summary>
    /// <param name="Quantity">锚点支数（无实测锚点时为 null）</param>
    /// <param name="Weight">锚点重量（kg，无实测锚点时为 null）</param>
    /// <param name="UnitWeight">锚点单支重 = 锚点重量 ÷ 锚点支数（下游手改支数时按此缩放）</param>
    /// <param name="Source">锚点来源：投料 / 称重 / 断切 / 定尺 / 流转</param>
    /// <param name="IsSameModeInspectionAnchor">
    /// 最终选中的锚点是否来自当前生产模式的过程检记录（2026-12-14）。
    /// 此类锚点的单支重已含本道次加工损耗，调用方不得再乘 (1 − 损耗率)。
    /// </param>
    public sealed record Result(
        int? Quantity,
        decimal? Weight,
        decimal? UnitWeight,
        string? Source,
        bool IsSameModeInspectionAnchor = false)
    {
        /// <summary>是否取到了实测锚点（false = 调用方应回落理论值）</summary>
        public bool HasAnchor => Quantity.HasValue;
    }

    /// <summary>是否为支数变化工段（断切 / 定尺）。</summary>
    public static bool IsQuantityChangeSection(string? sectionName)
    {
        var key = SectionKeys.ToKey(sectionName);
        return string.Equals(key, SectionKeys.OilPipeCut, StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, SectionKeys.CutToLength, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 解析目标工段/生产模式末尾的支数与重量锚点。
    /// </summary>
    /// <param name="batch">生产批次（取投料量、产品/理论单支重）</param>
    /// <param name="processGroups">该批次全部生产模式</param>
    /// <param name="records">该批次全部生产记录</param>
    /// <param name="weighings">该批次全部轧拉坯称重记录</param>
    /// <param name="targetProcessGroupId">目标生产模式 Id</param>
    /// <param name="targetSectionName">
    /// 目标工段（Key/中文/别名均可）。为 null 表示「该生产模式末尾」（检验记录用），
    /// 此时包含本模式内的全部断切/定尺累计。
    /// </param>
    /// <param name="quantityChangeOnly">
    /// 只把「支数变化点位」（断切 / 定尺）及过程检「流转支数」当作锚点，忽略投料与称重（2026-12-14 检验侧口径）。
    /// 检验记录非成检单支重不应与称重关联；无断切/定尺/流转锚点时由调用方回落理论值。
    /// </param>
    /// <param name="inspections">
    /// 该批次全部检验记录（2026-12-14 第 5 类锚点来源）；null = 不参与。
    /// 仅其中「过程检」记录的流转支数被采纳，成检记录一律排除。
    /// </param>
    public static Result Resolve(
        ProductionBatch batch,
        IReadOnlyCollection<ProcessGroup> processGroups,
        IReadOnlyCollection<ProductionRecord> records,
        IReadOnlyCollection<BatchWeighing> weighings,
        int targetProcessGroupId,
        string? targetSectionName,
        bool quantityChangeOnly = false,
        IReadOnlyCollection<QualityInspectionRecord>? inspections = null)
    {
        var groupById = processGroups.ToDictionary(pg => pg.Id);
        var targetGroup = groupById.GetValueOrDefault(targetProcessGroupId);

        // 目标位置：模式序号 + 工段序号；工段为 null = 模式末尾（+∞）
        var targetModeSeq = targetGroup?.SequenceNumber ?? int.MaxValue;
        int? targetSectionSeq;
        if (targetSectionName == null)
        {
            targetSectionSeq = int.MaxValue;
        }
        else if (targetGroup != null && !string.IsNullOrWhiteSpace(targetSectionName))
        {
            targetSectionSeq = targetGroup.GetSectionSequence(targetSectionName);
            // 工段名无法解析：按模式末尾处理，宁可放大也不漏锚点
            targetSectionSeq ??= int.MaxValue;
        }
        else
        {
            targetSectionSeq = int.MaxValue;
        }

        var targetKey = SectionKeys.ToKey(targetSectionName);
        var isTargetBranch = string.Equals(targetKey, SectionKeys.OilPipeCut, StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetKey, SectionKeys.CutToLength, StringComparison.OrdinalIgnoreCase);

        // 候选锚点：模式序号, 工段序号（模式级为 0）, 支数, 重量, 来源, 是否同模式过程检锚点
        var candidates = new List<(int ModeSeq, int SectionSeq, int Quantity, decimal Weight, string Source, bool IsSameModeInspection)>(8);

        // 1) 投料（仅支数变化点位模式之外参与）
        if (!quantityChangeOnly && batch.InputQuantity.HasValue && batch.InputQuantity.Value > 0)
        {
            candidates.Add((int.MinValue, 0, batch.InputQuantity.Value,
                batch.InputWeight ?? 0m, SourceInput, false));
        }

        // 2) 称重：同模式取最近一次（称重日/Id 倒序）；支数变化点位模式下一次也不参与
        if (!quantityChangeOnly)
        {
            var latestWeighingByGroup = weighings
                .GroupBy(w => w.ProcessGroupId)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderByDescending(w => w.WeighDate).ThenByDescending(w => w.Id).First());
            foreach (var (groupId, weighing) in latestWeighingByGroup)
            {
                var modeSeq = groupById.GetValueOrDefault(groupId)?.SequenceNumber ?? weighing.SequenceNumber;
                if (weighing.Quantity <= 0) continue;
                candidates.Add((modeSeq, 0, weighing.Quantity, weighing.Weight, "称重", false));
            }
        }

        // 3) 断切 / 定尺：按 (模式, 工段) 累计
        var cutGroups = records
            .Where(r => IsQuantityChangeSection(r.SectionName))
            .GroupBy(r => new
            {
                r.ProcessGroupId,
                Key = SectionKeys.ToKey(r.SectionName)!
            });

        foreach (var group in cutGroups)
        {
            var pg = groupById.GetValueOrDefault(group.Key.ProcessGroupId);
            var sectionSeq = pg?.GetSectionSequence(group.Key.Key) ?? group.Min(r => r.SequenceNumber);
            var totalQty = group.Sum(r => r.Quantity ?? 0);
            if (totalQty <= 0) continue;
            var totalWeight = group.Sum(r => r.Weight ?? 0m);
            var source = string.Equals(group.Key.Key, SectionKeys.CutToLength, StringComparison.OrdinalIgnoreCase)
                ? "定尺"
                : "断切";

            // 目标就是本行（同模式同工段）时跳过自身累计，改由前序锚点 × 断切倍率给建议值
            if (isTargetBranch
                && group.Key.ProcessGroupId == targetProcessGroupId
                && sectionSeq == targetSectionSeq)
            {
                continue;
            }

            // 模式缺失时无法排序，直接跳过（数据异常，不参与锚点）
            if (pg == null) continue;

            candidates.Add((pg.SequenceNumber, sectionSeq, totalQty, totalWeight, source, false));
        }

        // 4) 过程检验流转支数（2026-12-14 新增第 5 类锚点）
        //    只认「过程检」（非「成检」模式行）记录的 QualifiedQuantity；成检同批次可多条、不代表单条流转量，一律排除。
        //    位置 = (所属模式序号, 该检验项工段序号)；重量按「本记录单支重 × 流转支数」折算，
        //    本记录缺重量时回退「该位置之前最近锚点」的单支重；两者皆无则不构成锚点（保守跳过）。
        //    2026-12-14 修订：同模式前序过程检记录参与锚点（如 PMI 取同模式上一表检的流转值），
        //    并以 IsSameModeInspection 标记「单支重已含本道次损耗」，由调用方避免二次扣减。
        if (inspections is { Count: > 0 })
        {
            var transferPoints = new List<(int ModeSeq, int SectionSeq, int Quantity, decimal UnitWeight, bool IsSameMode)>();
            foreach (var inspection in inspections)
            {
                // 成检不参与；无归属模式 / 无流转支数不参与
                if (!InspectionRecordFilters.IsProcess(inspection.ProcessName)) continue;
                if (!inspection.ProcessGroupId.HasValue) continue;
                if (inspection.QualifiedQuantity is not > 0) continue;

                // 流转支数 > 检验支数 = 记录自身矛盾（流转量不可能多于检验量），按异常忽略
                if (inspection.Quantity is > 0
                    && inspection.QualifiedQuantity.Value > inspection.Quantity.Value) continue;

                var pg = groupById.GetValueOrDefault(inspection.ProcessGroupId.Value);
                if (pg == null) continue; // 模式缺失无法排序，不参与锚点（数据异常）

                var sectionSeq = pg.GetSectionSequence(inspection.SectionName)
                    ?? inspection.SequenceNumber;

                var isSameMode = inspection.ProcessGroupId.Value == targetProcessGroupId;

                // 目标工段即该检验项自身时跳过自身（不把本工段已登记记录当作本行默认值，与断切/定尺同口径）
                if (isSameMode
                    && !string.IsNullOrEmpty(targetKey)
                    && string.Equals(SectionKeys.ToKey(inspection.SectionName), targetKey, StringComparison.OrdinalIgnoreCase))
                    continue;

                var recordUnitWeight = inspection.Weight is > 0 && inspection.Quantity is > 0
                    ? inspection.Weight.Value / inspection.Quantity.Value
                    : 0m;

                transferPoints.Add((
                    pg.SequenceNumber, sectionSeq, inspection.QualifiedQuantity.Value, recordUnitWeight, isSameMode));
            }

            // 按位置升序处理，保证后一条缺重量时可回退到已加入的前序流转/实测锚点
            foreach (var point in transferPoints.OrderBy(p => p.ModeSeq).ThenBy(p => p.SectionSeq))
            {
                var pointUnitWeight = point.UnitWeight;
                if (pointUnitWeight <= 0)
                {
                    var preceding = candidates
                        .Where(c => c.ModeSeq < point.ModeSeq
                            || (c.ModeSeq == point.ModeSeq && c.SectionSeq < point.SectionSeq))
                        .OrderBy(c => c.ModeSeq)
                        .ThenBy(c => c.SectionSeq)
                        .LastOrDefault();
                    if (preceding.Quantity > 0 && preceding.Weight > 0)
                        pointUnitWeight = preceding.Weight / preceding.Quantity;
                }

                // 单支重仍无法确定 → 不构成锚点（避免 0 重量污染下游自动回填）
                if (pointUnitWeight <= 0) continue;

                candidates.Add((
                    point.ModeSeq, point.SectionSeq, point.Quantity,
                    WeightRoundingHelper.Round(pointUnitWeight * point.Quantity), SourceTransfer, point.IsSameMode));
            }
        }

        // 取不晚于目标位置的最近锚点；同位置时取最后加入者（流转/断切/定尺优先于称重/投料）
        var best = candidates
            .Where(c => c.ModeSeq < targetModeSeq
                || (c.ModeSeq == targetModeSeq && c.SectionSeq <= targetSectionSeq!.Value))
            .OrderBy(c => c.ModeSeq)
            .ThenBy(c => c.SectionSeq)
            .LastOrDefault();

        if (best.Quantity <= 0)
            return new Result(null, null, null, null);

        decimal? unitWeight = best.Quantity > 0
            ? best.Weight / best.Quantity
            : null;

        return new Result(best.Quantity, best.Weight, unitWeight, best.Source, best.IsSameModeInspection);
    }

    /// <summary>
    /// 建议的支数：前序锚点支数 × 本模式断切倍率（仅用于断切/定尺本行的预填，
    /// 用户必须按实际切后支数修正）。
    /// </summary>
    public static int? SuggestBranchQuantity(int? precedingAnchorQuantity, ProcessGroup? targetGroup)
    {
        if (precedingAnchorQuantity is not > 0) return null;
        var ratio = targetGroup?.CuttingTreatment ?? 1;
        if (ratio <= 0) ratio = 1;
        return (int)Math.Round(precedingAnchorQuantity.Value * (decimal)ratio, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 无实测锚点时的理论兜底支数：本模式投入支数；目标工段位于本模式最早的
    /// 断切/定尺（支数变化工段）及其后时，再乘本模式断切倍率。
    /// </summary>
    /// <param name="group">目标生产模式</param>
    /// <param name="modeInputQuantity">本模式理论投入支数（批次现有效支数 × 之前模式断切倍率）</param>
    /// <param name="sectionName">目标工段（Key/中文/别名均可）</param>
    public static int? SuggestTheoreticalQuantity(
        ProcessGroup? group, int? modeInputQuantity, string? sectionName)
    {
        if (modeInputQuantity is not > 0) return null;
        if (group == null || string.IsNullOrWhiteSpace(sectionName))
            return modeInputQuantity;

        var targetSeq = group.GetSectionSequence(sectionName);
        if (!targetSeq.HasValue) return modeInputQuantity;

        int? firstBranchSeq = null;
        foreach (var (name, seq) in group.GetNonEmptySections())
        {
            if (!IsQuantityChangeSection(name)) continue;
            if (firstBranchSeq == null || seq < firstBranchSeq.Value)
                firstBranchSeq = seq;
        }

        // 无支数变化工段，或目标在最早变化工段之前 → 不放大
        if (!firstBranchSeq.HasValue || targetSeq.Value < firstBranchSeq.Value)
            return modeInputQuantity;

        var ratio = group.CuttingTreatment ?? 1;
        if (ratio <= 0) ratio = 1;
        return (int)Math.Round(modeInputQuantity.Value * (decimal)ratio, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 定尺/成品口径的单支重（W_unit）：产品单支重优先，其次理论单支重，最后回落锚点单支重。
    /// </summary>
    public static decimal? ResolveSuggestedUnitWeight(
        ProductionBatch batch, decimal? fallbackUnitWeight)
        => batch.ProductUnitWeight is > 0
            ? batch.ProductUnitWeight
            : batch.TheoreticalUnitWeight is > 0
                ? batch.TheoreticalUnitWeight
                : fallbackUnitWeight;
}
