namespace MES.Core.Helpers;

/// <summary>
/// G4「估算用料」三率收口（计划外投料率 / 被挪用投料率 / 估算投料总比）。
///
/// 口径约定：
/// - 计划外投料率 / 被挪用投料率 与「用料计划满足率」同基数（定尺族按支数、非定尺按重量），两者可互相参照；
/// - ⚠️ 2026-11-13 起满足率改为「<b>成品侧</b> ÷ 工单需求」，故计划外投料率也同步乘
///   「计划成品率」（定尺族按支 ROUND 到整支、非定尺按重），否则两套口径无法比较；
/// - ⚠️ 2026-11-13 第二轮：「估算投料总比」改为「<b>已投料比 + 未投料比</b>」，不再由上述两率加减得出
///   （两率保留为独立展示列）。当前分解 = F + S + R + U + E：
///     F 工单流转比（实际产出 ÷ 工单需求，取 <c>WorkOrderExecutionSummary.FlowOutputRatio</c>，
///       已剔除投料来源为委外制成品的批次，见 WES）；
///     S 订单成品免检转入工单比（订单成品-免检转入重量 ÷ 工单需求）；
///     R 未投料·计划内 = 定尺族 (1 − 工单流转比/100) × 满足率（2026-12-07 起，支数口径，修正来料单支偏重导致的失真）；
///                        非定尺 = 剩余计划重量 ÷ 计划总重量 × 满足率（比例法，自动继承各档成品率差异）；
///     U 未投料·计划外 = 库料未开卡重量 × 0.9 ÷ 工单总重量 × 100；
///     E 有效委外制成比 = 生产侧 <c>SubProdMadeRatio</c> ?? 检验侧 <c>SubInspMadeRatio</c>（单值，2026-12-08 起）。
///   已投料流转比 = F + (E + S)，待投料流转比 = R + U，估算 = 已投 + 待投（仅对总数钳制）。
///   被挪用量已从 R 的剩余计划中扣减；剩余计划只扣「非生产领用出库」（委外已发原料是其中分支，不重复扣）；
/// - 「库料未开卡」按 <see cref="UnopenedConfidenceFactor"/> 折算（未上计划、可信度低，业务口径魔数，勿配置化）。
///
/// ⚠️ DTO 展示、服务端落库状态（WorkOrderExecutionService）、排序/筛选表达式必须保持同一口径，
/// 修改本类公式时须同步 MES.Services/WorkOrder/WorkOrderExecutionService.cs 中的 G4 表达式。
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
    /// 定尺族计划成品率默认值(%)（配置键 <c>MaterialPlanStatus.FixedYieldRate</c>）。
    /// 同时作为 DTO 计算属性 / EF 表达式树的兜底常量（表达式树无法读配置）。
    /// </summary>
    public const decimal DefaultFixedYieldRate = 98m;

    /// <summary>
    /// 非定尺族计划成品率默认值(%)（配置键 <c>MaterialPlanStatus.NonFixedYieldRate</c>）。
    /// 同时作为 DTO 计算属性 / EF 表达式树的兜底常量（表达式树无法读配置）。
    /// </summary>
    public const decimal DefaultNonFixedYieldRate = 94m;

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
    /// 计划外投料率(%)——成品侧口径（与「用料计划满足率」同基数）。
    /// 定尺族（支数口径）= ROUND((库料开卡支数 + 批次拆分支数 + 0.9 × 库料未开卡支数) × 投料倍率 × 计划成品率, 0) ÷ 总支数 × 100；
    /// 非定尺（重量口径）= (库料开卡重量 + 批次拆分重量 + 0.9 × 库料未开卡重量) × 计划成品率 ÷ 总重量 × 100。
    /// </summary>
    public static decimal ComputeUnplannedInputRate(
        bool isFixedFamily,
        decimal totalQuantity, int inputMultiple,
        int selfUsedQuantity, int splitQuantity, int unopenedQuantity,
        decimal totalWeight, decimal selfUsedWeight, decimal splitInputWeight, decimal unopenedWeight,
        decimal fixedYieldRate = DefaultFixedYieldRate, decimal nonFixedYieldRate = DefaultNonFixedYieldRate)
    {
        if (isFixedFamily)
        {
            if (totalQuantity <= 0m) return 0m;
            var multiple = inputMultiple > 0 ? inputMultiple : 1;
            var pieces = (decimal)selfUsedQuantity + splitQuantity + UnopenedConfidenceFactor * unopenedQuantity;
            var yieldRatio = fixedYieldRate > 0m ? fixedYieldRate / 100m : 1m;
            var delivered = Math.Round(pieces * multiple * yieldRatio, 0, MidpointRounding.AwayFromZero);
            return delivered / totalQuantity * 100m;
        }

        if (totalWeight <= 0m) return 0m;
        var nonFixedYield = nonFixedYieldRate > 0m ? nonFixedYieldRate / 100m : 1m;
        return (selfUsedWeight + splitInputWeight + UnopenedConfidenceFactor * unopenedWeight)
               * nonFixedYield / totalWeight * 100m;
    }

    /// <summary>被挪用投料率(%) = 生产侧挪用率 + 外购侧挪用率（各自计划重量为分母、各自计划率为乘数）。</summary>
    public static decimal ComputeDivertedInputRate(
        decimal productionPlanRate, decimal purchasePlanRate,
        decimal productionPlanWeight, decimal purchasePlanWeight,
        decimal productionDivertedWeight, decimal purchaseDivertedWeight)
        => ComputeDivertedRate(productionPlanRate, productionPlanWeight, productionDivertedWeight)
         + ComputeDivertedRate(purchasePlanRate, purchasePlanWeight, purchaseDivertedWeight);

    /// <summary>
    /// 估算投料总比拆分。
    /// 生产侧 = 生产侧计划率 − 生产侧挪用 + 计划外投料；外购侧 = 外购侧计划率 − 外购侧挪用。
    /// 拆分结果用于按各自损耗下限折算「有效覆盖」，与用料计划状态判定同口径。
    /// </summary>
    public static (decimal Production, decimal Purchase) ComputeEstimatedSplit(
        decimal productionPlanRate, decimal purchasePlanRate,
        decimal productionPlanWeight, decimal purchasePlanWeight,
        decimal productionDivertedWeight, decimal purchaseDivertedWeight,
        decimal unplannedInputRate)
        => (productionPlanRate - ComputeDivertedRate(productionPlanRate, productionPlanWeight, productionDivertedWeight)
                + unplannedInputRate,
            purchasePlanRate - ComputeDivertedRate(purchasePlanRate, purchasePlanWeight, purchaseDivertedWeight));

    /// <summary>
    /// 未投料·计划内剩余重量(kg) = Σ 三档 Max(0, 计划重量 − 本工单已开卡重量 − 挪用未开卡重量 − 挪用已开卡重量 − 非生产领用出库)。
    /// 三档 = 穿孔委外 / 荒管采购 / 成品采购。
    /// ⚠️ 2026-12-05：只扣「非生产领用出库」（三档 XxxNonPickOutWeight 全部量）。
    /// 「委外已发原料」(<c>SubcontractManufacturingOut</c>) 属非生产领用出库分支，再扣 SubMfgRaw 会重复扣减，故不扣。
    /// SubMfgRaw 仍参与「已投料」侧（按链去重后计入）。
    /// </summary>
    public static decimal ComputeRemainingPlanWeight(
        decimal piercingPlan, decimal piercingSelfUsed, decimal piercingDiverted,
        decimal semiPlan, decimal semiSelfUsed, decimal semiDiverted,
        decimal finishPlan, decimal finishSelfUsed, decimal finishDiverted,
        decimal piercingNonPickOut, decimal semiNonPickOut, decimal finishNonPickOut)
        => Max0(piercingPlan - piercingSelfUsed - piercingDiverted - piercingNonPickOut)
         + Max0(semiPlan - semiSelfUsed - semiDiverted - semiNonPickOut)
         + Max0(finishPlan - finishSelfUsed - finishDiverted - finishNonPickOut);

    /// <summary>
    /// 未投料·计划内折算率(%)。
    /// <para>非定尺（重量口径）= 剩余计划重量 ÷ 计划总重量 × 用料计划满足率。
    /// 比例法：满足率已含各档成品率差异（定尺 98 / 非定尺 94 / 成品采购 100），
    /// 按剩余占计划的比例线性分摊即可，无需再判成品率。计划总重量 ≤ 0 → 0。</para>
    /// <para>定尺族（支数口径，2026-12-07 起）= (1 − 工单流转比 / 100) × 用料计划满足率。
    /// 原因：定尺按「成品支数份额」计进度，而现实来料单支常偏重（如计划 20kg/支、实际 20.2kg/支），
    /// 若仍用剩余「计划重量份额」，已投重量份额被放大 → R 系统性偏低。改用剩余支数份额后与
    /// <c>FlowOutputRatio</c> 同基数，且与满足率（成品侧口径）单位一致。</para>
    /// <para>⚠️ 保留门槛：剩余计划重量 ≤ 0（已投完 / 被挪用 / 非生产领用出库）或 F ≥ 100 → 0，
    /// 防止计划未排足/超投的工单被外推虚高。</para>
    /// </summary>
    public static decimal ComputeRemainingPlanRate(
        bool isFixedFamily, decimal flowOutputRatio,
        decimal planTotalWeight, decimal remainingPlanWeight, decimal materialPlanRate)
    {
        if (isFixedFamily)
        {
            if (remainingPlanWeight <= 0m || flowOutputRatio >= 100m) return 0m;
            return (1m - flowOutputRatio / 100m) * materialPlanRate;
        }

        return planTotalWeight > 0m ? remainingPlanWeight / planTotalWeight * materialPlanRate : 0m;
    }

    /// <summary>
    /// 未投料·计划外折算率(%) = 库料未开卡重量 × 0.9 ÷ 工单总重量 × 100（定尺/非定尺同用重量口径）。
    /// 工单总重量 ≤ 0 → 0。
    /// </summary>
    public static decimal ComputeUnopenedPendingRate(decimal totalWeight, decimal unopenedWeight)
        => totalWeight > 0m ? unopenedWeight * UnopenedConfidenceFactor / totalWeight * 100m : 0m;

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

    private static decimal ComputeDivertedRate(decimal planRate, decimal planWeight, decimal divertedWeight)
        => planWeight > 0m ? divertedWeight / planWeight * planRate : 0m;

    private static decimal Max0(decimal value) => value > 0m ? value : 0m;
}
