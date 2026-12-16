using MES.Core.Constants;
using MES.Data.Entities.Batch;
using MES.Services.Extensions;

namespace MES.Services.Helpers;

/// <summary>
/// 生产模式「加工损耗率」递减层计算 —— 全仓唯一口径（2026-11-05）。
/// <para>
/// 口径（用户 2026-11-05 拍板）：
/// </para>
/// <list type="bullet">
/// <item>第 1 道 = 批次现有效原料重量 W₀（不扣减）；</item>
/// <item>第 i 道 = W₀ × (1 − (i − 1) × r)，四舍五入取整（<see cref="MidpointRounding.AwayFromZero"/>）；</item>
/// <item>「附加成检」计入递减道次；成检及其后道统一取成检的理论重量（后道冻结）；</item>
/// <item>「在制检」不计损耗道次（自身不扣、后续不因此多扣），但其断切倍率参与支数累乘；「工段全空」的生产模式不计任何道次。</item>
/// </list>
/// <para>
/// ⚠️ 仅用于非变形道次的理论重量；变形三工段（冷轧/冷拔/其它变形）的加工重量
/// 走「单支重 × 支数」另一套口径，不经过本计算器。
/// </para>
/// </summary>
public static class ProcessDiscountCalculator
{
    /// <summary>单个生产模式在递减序列中的理论重量</summary>
    /// <param name="ProcessGroupId">生产模式 Id</param>
    /// <param name="ProcessName">生产模式英文 Key</param>
    /// <param name="SequenceNumber">生产模式序号</param>
    /// <param name="TheoreticalWeight">理论重量（kg，整数值）</param>
    /// <param name="IsFrozen">是否因处于成检或其后道而冻结为成检值</param>
    public sealed record Step(
        int ProcessGroupId,
        string? ProcessName,
        int SequenceNumber,
        int TheoreticalWeight,
        bool IsFrozen);

    /// <summary>
    /// 按递减道次计算各生产模式的理论重量。返回按道次升序的列表（不含被过滤的生产模式）。
    /// </summary>
    /// <param name="processGroups">批次全部生产模式</param>
    /// <param name="baseWeight">批次现有效原料重量 W₀（kg）</param>
    /// <param name="discountRate">每道加工损耗率</param>
    public static List<Step> Compute(
        IEnumerable<ProcessGroup> processGroups,
        int baseWeight,
        decimal discountRate)
    {
        // 有效道次：排除在制检、排除工段全空；按生产模式序号升序（同序号按 Id 稳定排序）
        var effective = processGroups
            .Where(pg => !string.Equals(pg.ProcessName, ProcessKeys.InProcessRepair, StringComparison.OrdinalIgnoreCase))
            .Where(pg => pg.GetNonEmptySections().Count > 0)
            .OrderBy(pg => pg.SequenceNumber)
            .ThenBy(pg => pg.Id)
            .ToList();

        var steps = new List<Step>(effective.Count);
        int? finalInspectionSequence = null;
        var frozenWeight = 0;

        for (var i = 0; i < effective.Count; i++)
        {
            var pg = effective[i];

            // 成检及其后道：统一取成检的理论重量
            if (finalInspectionSequence.HasValue && pg.SequenceNumber >= finalInspectionSequence.Value)
            {
                steps.Add(new Step(pg.Id, pg.ProcessName, pg.SequenceNumber, frozenWeight, true));
                continue;
            }

            var factor = 1.0m - i * discountRate;
            if (factor < 0) factor = 0;
            var weight = (int)Math.Round(baseWeight * factor, 0, MidpointRounding.AwayFromZero);

            steps.Add(new Step(pg.Id, pg.ProcessName, pg.SequenceNumber, weight, false));

            if (string.Equals(pg.ProcessName, ProcessKeys.AdditionalFinalInspection, StringComparison.OrdinalIgnoreCase))
            {
                finalInspectionSequence = pg.SequenceNumber;
                frozenWeight = weight;
            }
        }

        return steps;
    }

    /// <summary>
    /// 本生产模式的理论投入支数 = 批次现有效支数 × 本生产模式之前各生产模式的断切倍率累乘（断切倍率空 = 1）。
    /// <para>
    /// 在制检口径（2026-12-13 与 <see cref="ComputeCompletedWeights"/>、检验记录支数统一）：
    /// 「在制检」占支数道次、其断切倍率参与累乘，但不计损耗道次；工段全空的生产模式不参与。
    /// 生产记录新建页与扫码报工的自动算重共用本方法。
    /// </para>
    /// </summary>
    /// <param name="processGroups">批次全部生产模式</param>
    /// <param name="target">目标生产模式</param>
    /// <param name="currentValidQty">批次现有效支数</param>
    public static int ComputeTheoreticalQuantity(
        IEnumerable<ProcessGroup> processGroups,
        ProcessGroup target,
        int currentValidQty)
    {
        decimal ratio = 1;
        foreach (var pg in processGroups
            .Where(p => p.SequenceNumber < target.SequenceNumber)
            .Where(p => p.GetNonEmptySections().Count > 0)
            .OrderBy(p => p.SequenceNumber))
        {
            ratio *= pg.CuttingTreatment ?? 1;
        }

        return (int)Math.Round(currentValidQty * (decimal)ratio, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 按「本模式做完后」口径计算各生产模式的理论重量 —— 检验记录自动折算专用（2026-11-06）。
    /// <para>
    /// 与 <see cref="Compute"/> 的两点差别：
    /// </para>
    /// <list type="bullet">
    /// <item>取「做完后」= 已扣完本道次加工损耗的重量（<see cref="Compute"/> 取的是投入该道次的重量）；</item>
    /// <item>「在制检」占一个支数道次（其断切倍率仍参与支数累乘），但<b>不扣自身损耗</b> ——
    /// 用户 2026-11-06 拍板：在制检工段少，纯理论推算时默认不扣无形损耗，其折算重量等于上游道次做完后的重量。</item>
    /// </list>
    /// <para>返回 生产模式 Id → 理论重量（kg，整数值）；工段全空的生产模式不参与。</para>
    /// </summary>
    /// <param name="processGroups">批次全部生产模式</param>
    /// <param name="baseWeight">批次现有效原料重量 W₀（kg）</param>
    /// <param name="discountRate">每道加工损耗率</param>
    public static Dictionary<int, int> ComputeCompletedWeights(
        IEnumerable<ProcessGroup> processGroups,
        int baseWeight,
        decimal discountRate)
    {
        // 参与排序的模式：排除工段全空，但**不排除在制检**（它占道次、参与支数累乘）
        var ordered = processGroups
            .Where(pg => pg.GetNonEmptySections().Count > 0)
            .OrderBy(pg => pg.SequenceNumber)
            .ThenBy(pg => pg.Id)
            .ToList();

        var result = new Dictionary<int, int>(ordered.Count);
        var lossCount = 0;
        int? frozenWeight = null;

        foreach (var pg in ordered)
        {
            // 成检及其后道：统一取成检做完后的重量
            if (frozenWeight.HasValue)
            {
                result[pg.Id] = frozenWeight.Value;
                continue;
            }

            // 在制检不扣自身损耗，仅非在制检累加损耗道次
            if (!string.Equals(pg.ProcessName, ProcessKeys.InProcessRepair, StringComparison.OrdinalIgnoreCase))
                lossCount++;

            var factor = 1.0m - lossCount * discountRate;
            if (factor < 0) factor = 0;
            var weight = (int)Math.Round(baseWeight * factor, 0, MidpointRounding.AwayFromZero);
            result[pg.Id] = weight;

            // 附加成检计入递减道次，其做完后的值即后续冻结值
            if (string.Equals(pg.ProcessName, ProcessKeys.AdditionalFinalInspection, StringComparison.OrdinalIgnoreCase))
                frozenWeight = weight;
        }

        return result;
    }

    /// <summary>最终理论重量 = 最后一个有效道次的理论重量（无有效道次时 null）</summary>
    public static int? GetFinalWeight(IReadOnlyList<Step> steps)
        => steps.Count > 0 ? steps[^1].TheoreticalWeight : null;
}
