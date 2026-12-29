namespace MES.Core.Helpers;

/// <summary>
/// G4「估算用料」三率收口（计划外投料率 / 被挪用投料率 / 估算投料总比）。
///
/// 口径约定：
/// - 计划外投料率 与「计划用料成品比」同基数（定尺族按支数、非定尺按重量），可互相参照；
/// - ⚠️ 2026-12-30：删除全局计划成品率（原 FixedYieldRate 98 / NonFixedYieldRate 94）→ 计划外投料率不再折算，
///   定尺族按支 ROUND 到整支、非定尺按重量，直接与工单需求比较；
/// - ⚠️ 2026-12-30 二轮：「被挪用投料率」改为 <b>被挪用重量 ÷ 实购量(kg) × 实购成品比</b>；
/// - ⚠️ 2026-12-30 三轮（兼容有没有用料计划的工单）：「未投料·计划内 R」改为按三档<b>采购单实购基数</b>
///   （实购量 + 实购成品比）反算，<b>不再依赖三张计划表</b>，R = 未购料成品比 + 已购未投料成品比：
///     F 工单流转比（实际产出 ÷ 工单需求，取 <c>WorkOrderExecutionSummary.FlowOutputRatio</c>，
///       已剔除投料来源为委外制成品的批次，见 WES）；
///     S 订单成品免检转入工单比（订单成品-免检转入重量 ÷ 工单需求）；
///     R 未投料·计划内 = 未购料成品比 + 已购未投料成品比（由服务端落库两列相加，见
///       <see cref="ComputeUnpurchasedMaterialPlanRate"/> / <see cref="ComputePurchasedPendingMaterialPlanRate"/>）；
///     U 未投料·计划外 = 库料未开卡重量 × 0.9 ÷ 工单总重量 × 100（统一重量口径）；
///     E 有效委外制成比 = 生产侧 <c>SubProdMadeRatio</c> ?? 检验侧 <c>SubInspMadeRatio</c>（单值，2026-12-08 起）。
///   已投料流转比 = F + (E + S)，待投料流转比 = R + U，估算 = 已投 + 待投（仅对总数钳制）。
/// - 「库料未开卡」按 <see cref="UnopenedConfidenceFactor"/> 折算（未上计划、可信度低，业务口径魔数，勿配置化）。
///
/// ⚠️ DTO 展示、服务端落库状态（WorkOrderExecutionService）、排序/筛选表达式必须保持同一口径，
/// 修改本类公式时须同步 MES.Services/Helpers/MaterialPlanExecutionExpressions.cs 与 WorkOrderExecutionService.cs 中的 G4 表达式。
/// </summary>
public static class MaterialPlanEstimateHelper
{
    /// <summary>「库料未开卡」固定折算系数（未上计划、可信度低；业务口径魔数，勿改、勿配置化）。</summary>
    public const decimal UnopenedConfidenceFactor = 0.9m;

    /// <summary>
    /// 「完善用料 / 质量补料」目标上限系数：估算投料总比达到 105% 即视为满足（2026-12 用户决策，业务口径常量，勿配置化）。
    /// 粗略补料量 = 工单总重 × 投料倍率 × Max(0, 本系数 − 估算投料总比/100)，见
    /// <see cref="ProductionSummaryHelper.CalcRoughPending"/>。
    /// </summary>
    public const decimal EstimatedInputUpperFactor = 1.05m;

    /// <summary>
    /// 三率的显示/筛选精度（位小数）：与前端 `F1` 显示、SQL `ROUND(x, 1)` 一致。
    /// ⚠️ 计算与状态判定仍用全精度，本方法只用于「筛选候选值」与「筛选比较」两侧对齐。
    /// </summary>
    public const int RateFilterDecimals = 1;

    /// <summary>
    /// 按显示精度收敛三率（远离零舍入，与 SQL Server `ROUND` 同向，避免半数中点两侧不一致）。
    /// </summary>
    public static decimal RoundRate(decimal value)
        => Math.Round(value, RateFilterDecimals, MidpointRounding.AwayFromZero);

    /// <summary>
    /// 计划外投料率(%)——与「计划用料成品比」同基数（定尺族支数、非定尺重量）。
    /// 定尺族（支数口径）= ROUND((库料开卡支数 + 批次拆分支数 + 0.9 × 库料未开卡支数) × 投料倍率, 0) ÷ 总支数 × 100；
    /// 非定尺（重量口径）= (库料开卡重量 + 批次拆分重量 + 0.9 × 库料未开卡重量) ÷ 总重量 × 100。
    /// （2026-12-30：全局计划成品率两键已删，不再折算）
    /// </summary>
    public static decimal ComputeUnplannedInputRate(
        bool isFixedFamily,
        decimal totalQuantity, int inputMultiple,
        int selfUsedQuantity, int splitQuantity, int unopenedQuantity,
        decimal totalWeight, decimal selfUsedWeight, decimal splitInputWeight, decimal unopenedWeight)
    {
        if (isFixedFamily)
        {
            if (totalQuantity <= 0m) return 0m;
            var multiple = inputMultiple > 0 ? inputMultiple : 1;
            var pieces = (decimal)selfUsedQuantity + splitQuantity + UnopenedConfidenceFactor * unopenedQuantity;
            var delivered = Math.Round(pieces * multiple, 0, MidpointRounding.AwayFromZero);
            return delivered / totalQuantity * 100m;
        }

        if (totalWeight <= 0m) return 0m;
        return (selfUsedWeight + splitInputWeight + UnopenedConfidenceFactor * unopenedWeight)
               / totalWeight * 100m;
    }

    /// <summary>
    /// 被挪用投料率(%) = 被挪用的重量 ÷ 实购量(kg) × 实购成品比（2026-12-30 起）。
    /// 实购量 ≤ 0 → 0。被挪用重量 = 三档「未开卡被挪用 + 已开卡被挪用」共六项之和。
    /// </summary>
    public static decimal ComputeDivertedInputRate(
        decimal actualOrderWeight, decimal actualMaterialPlanRate, decimal divertedWeight)
    {
        if (actualOrderWeight <= 0m) return 0m;
        return divertedWeight / actualOrderWeight * actualMaterialPlanRate;
    }

    /// <summary>
    /// 未投料·计划外折算率(%)（统一重量口径）。工单总重量 ≤ 0 → 0。
    /// 2026-12-30 起：无论有无用料计划，一律 = 库料未开卡重量 × 0.9 ÷ 工单总重量 × 100。
    /// </summary>
    public static decimal ComputeUnopenedPendingRate(decimal totalWeight, decimal unopenedWeight)
    {
        if (totalWeight <= 0m) return 0m;
        return unopenedWeight * UnopenedConfidenceFactor / totalWeight * 100m;
    }

    /// <summary>
    /// 未购量(kg)（2026-12-30 起，不依赖计划表）：由三档实购基数（未取整折成品量 <paramref name="effectiveDelivered"/> = E、
    /// 实购量 <paramref name="actualOrderWeight"/> = W、实购支数 <paramref name="actualOrderQuantity"/> = P）反算。
    /// <para>非定尺：W × Max(0, 工单总重 − E) ÷ E；定尺族：ceil(Max(0, 工单总支数 − E) × P ÷ E) × (W ÷ P)。
    /// <paramref name="effectiveDelivered"/> ≤ 0 无基数 → 由调用方兜底（此时调用方不应调用本方法）。</para>
    /// </summary>
    public static decimal ComputeUnpurchasedWeight(
        bool isFixedFamily, decimal totalQuantity, decimal totalWeight,
        decimal actualOrderWeight, decimal actualOrderQuantity, decimal effectiveDelivered)
    {
        if (effectiveDelivered <= 0m) return 0m;
        var demand = isFixedFamily ? totalQuantity : totalWeight;
        var gap = demand - effectiveDelivered;
        if (gap <= 0m) return 0m;
        if (isFixedFamily)
        {
            if (actualOrderQuantity <= 0m) return 0m;
            var unpurchasedPieces = Math.Ceiling(gap * actualOrderQuantity / effectiveDelivered);
            return unpurchasedPieces * (actualOrderWeight / actualOrderQuantity);
        }
        return actualOrderWeight * gap / effectiveDelivered;
    }

    /// <summary>
    /// 未购料成品比(%) = Max(0, (工单需求 − 实购折成品量) ÷ 工单需求 × 100)。
    /// 定尺族需求按支数（<paramref name="totalQuantity"/>）、非定尺按重量（<paramref name="totalWeight"/>）；需求 ≤ 0 → 0。
    /// </summary>
    public static decimal ComputeUnpurchasedMaterialPlanRate(
        bool isFixedFamily, decimal totalQuantity, decimal totalWeight, decimal effectiveDelivered)
    {
        var demand = isFixedFamily ? totalQuantity : totalWeight;
        if (demand <= 0m) return 0m;
        var rate = (demand - effectiveDelivered) / demand * 100m;
        return rate > 0m ? rate : 0m;
    }

    /// <summary>
    /// 已购未投料成品比(%) = Max(0, 实购折成品量 − 采购链已消耗折算) ÷ 工单需求 × 100。
    /// 采购链已消耗折算 = <paramref name="consumedWeight"/> × (E ÷ W)（<paramref name="consumedWeight"/> 取三档
    /// OutSelfUsed + OutOtherUnopened + OutOtherUsed + NonPickOut 共 12 项之和；批次拆分裂变投料无采购来源不计入）。
    /// 需求 ≤ 0 或 W ≤ 0 → 0。
    /// </summary>
    public static decimal ComputePurchasedPendingMaterialPlanRate(
        bool isFixedFamily, decimal totalQuantity, decimal totalWeight,
        decimal effectiveDelivered, decimal actualOrderWeight, decimal consumedWeight)
    {
        var demand = isFixedFamily ? totalQuantity : totalWeight;
        if (demand <= 0m || actualOrderWeight <= 0m) return 0m;
        var consumedEq = consumedWeight > 0m ? consumedWeight * (effectiveDelivered / actualOrderWeight) : 0m;
        var pending = effectiveDelivered - consumedEq;
        if (pending <= 0m) return 0m;
        return pending / demand * 100m;
    }

    /// <summary>未投料·计划内折算率(%) = 未购料成品比 + 已购未投料成品比（各自 Max0 后求和）。</summary>
    public static decimal ComputeEstimatedPendingRate(
        decimal unpurchasedMaterialPlanRate, decimal purchasedPendingMaterialPlanRate)
        => Max0(unpurchasedMaterialPlanRate) + Max0(purchasedPendingMaterialPlanRate);

    /// <summary>
    /// 估算投料总比(%) = 已投料比 + 未投料计划内折算率 + 未投料计划外折算率 + 委外制成比，钳制到 [0, 999]。
    /// 已投料比 = 工单流转比（批次侧实际产出 ÷ 工单需求）
    ///          + 订单成品免检转入工单比（免检转入成品 ÷ 工单需求）。
    ///
    /// <para>
    /// ⚠️ 2026-12-05：B 的剩余计划只扣「非生产领用出库」（委外已发原料是其中分支，不再重复扣 SubMfgRaw）。
    /// ⚠️ 2026-12-08（委外制成比单值化）：删除「开卡委外制成比」「未开卡委外制成比」，
    /// 委外制成比取单值 <c>SubProdMadeRatio</c>（生产侧优先，无生产侧取检验侧链源头单）：
    /// 未完成时取计划目标量、完成后取实际回收合格量；且批次侧「委外制成品为前端」的批次工单流转比整批跳过（=0），
    /// 故委外增值只经「委外制成比」计一次，不再出现「有效制成比 − 开卡比」的差额项。
    /// ① A 已投料比中的工单流转比已剔除委外前链批次产出；
    /// ② 委外制成比单独计入一次。
    /// </para>
    /// </summary>
    public static decimal ComputeEstimatedInputRatio(
        decimal flowOutputRatio, decimal exemptTransferRatio,
        decimal remainingPlanRate, decimal unopenedPendingRate,
        decimal subProdMadeRatio)
    {
        var value = flowOutputRatio + exemptTransferRatio + remainingPlanRate + unopenedPendingRate
                    + subProdMadeRatio;
        if (value < 0m) return 0m;
        return value > 999m ? 999m : value;
    }

    private static decimal Max0(decimal value) => value > 0m ? value : 0m;
}
