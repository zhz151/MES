namespace MES.Core.Helpers;

/// <summary>
/// G4「估算用料」三率收口（计划外投料率 / 被挪用投料率 / 估算投料总比）。
///
/// 口径约定：
/// - 计划外投料率 / 被挪用投料率 与「用料计划满足率」同基数（定尺族按支数、非定尺按重量），两者可互相参照；
/// - ⚠️ 2026-11-13 起满足率改为「<b>成品侧</b> ÷ 工单需求」，故计划外投料率也同步乘
///   「计划成品率」（定尺族按支 ROUND 到整支、非定尺按重），否则两套口径无法比较；
/// - ⚠️ 2026-11-13 第二轮：「估算投料总比」改为「<b>已投料比 + 未投料比</b>」，不再由上述两率加减得出
///   （两率保留为独立展示列）：
///     A 已投料 = 工单流转比（实际产出 ÷ 工单需求，取 <c>WorkOrderExecutionSummary.FlowOutputRatio</c>）；
///     B 未投料·计划内 = 剩余计划重量 ÷ 计划总重量 × 用料计划满足率（比例法，自动继承各档成品率差异）；
///     C 未投料·计划外 = 库料未开卡重量 × 0.9 ÷ 工单总重量 × 100。
///   三块互斥：已开卡料计入 A（其产出必计入流转），未开卡计划料计入 B，计划外库料计入 C；
///   被挪用量已从 B 的剩余计划中扣减；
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
    /// 未投料·计划内剩余重量(kg) = Σ 三档 Max(0, 计划重量 − 本工单已开卡重量 − 挪用未开卡重量 − 挪用已开卡重量 − 委外制成品已发原料)。
    /// 三档 = 穿孔委外 / 荒管采购 / 成品采购。
    /// ⚠️ 2026-11-26「B 排除委外制成品」：重新扣减「委外制成品已发原料」(SubMfgRaw)，
    ///   使「委外制成品」部分不计入 B。委外制成品改由独立项 <see cref="ComputeSubProdUnopenedMadeRatio"/>（未开卡委外制成比）
    ///   在估算投料总比中单独计入，既不双计进 A、也不混进 B。
    /// </summary>
    public static decimal ComputeRemainingPlanWeight(
        decimal piercingPlan, decimal piercingSelfUsed, decimal piercingDiverted,
        decimal semiPlan, decimal semiSelfUsed, decimal semiDiverted,
        decimal finishPlan, decimal finishSelfUsed, decimal finishDiverted,
        decimal piercingSubMfgRaw, decimal semiSubMfgRaw, decimal finishSubMfgRaw)
        => Max0(piercingPlan - piercingSelfUsed - piercingDiverted - piercingSubMfgRaw)
         + Max0(semiPlan - semiSelfUsed - semiDiverted - semiSubMfgRaw)
         + Max0(finishPlan - finishSelfUsed - finishDiverted - finishSubMfgRaw);

    /// <summary>
    /// 未投料·计划内折算率(%) = 剩余计划重量 ÷ 计划总重量 × 用料计划满足率。
    /// 比例法：满足率已含各档成品率差异（定尺 98 / 非定尺 94 / 成品采购 100），
    /// 按剩余占计划的比例线性分摊即可，无需再判成品率。计划总重量 ≤ 0 → 0。
    /// </summary>
    public static decimal ComputeRemainingPlanRate(
        decimal planTotalWeight, decimal remainingPlanWeight, decimal materialPlanRate)
        => planTotalWeight > 0m ? remainingPlanWeight / planTotalWeight * materialPlanRate : 0m;

    /// <summary>
    /// 未投料·计划外折算率(%) = 库料未开卡重量 × 0.9 ÷ 工单总重量 × 100（定尺/非定尺同用重量口径）。
    /// 工单总重量 ≤ 0 → 0。
    /// </summary>
    public static decimal ComputeUnopenedPendingRate(decimal totalWeight, decimal unopenedWeight)
        => totalWeight > 0m ? unopenedWeight * UnopenedConfidenceFactor / totalWeight * 100m : 0m;

    /// <summary>
    /// 未开卡委外制成比(%) = 「有效委外制成比」− 开卡委外制成比，钳制 ≥ 0；无委外制成品单 → 0。
    /// 含义 = 委外制成品中「尚未开卡」的部分（未回收 + 回收未开卡）占工单需求的比值。
    /// <para>有效委外制成比按回收状态二分：</para>
    /// <list type="bullet">
    /// <item>回收未结束：用计划 <paramref name="subProdMadeRatio"/>（目标成量 ÷ 工单需求）。</item>
    /// <item>回收已结束（已完成/超量回收）：用实际回收量 ÷ 工单需求替换
    ///   （定尺族按回收成支 ÷ 工单支数；非定尺按回收成重 ÷ 工单总重）。</item>
    /// </list>
    /// <para>⚠️ 被减数是 <paramref name="openedMadeRatio"/>（仅委外成检批次的开卡产出比），
    /// 而非整个工单流转比——后者含纯自产产出，用它减会把自产一并减掉、混合工单低估。
    /// 也不减备料出库比（仓库销售出库，与开卡无关）。</para>
    /// </summary>
    public static decimal ComputeSubProdUnopenedMadeRatio(
        bool isFixedFamily, decimal? subProdMadeRatio, bool recoveryFinished,
        int? recoveredQty, int totalQuantity, decimal? recoveredWeight, decimal totalWeight,
        decimal openedMadeRatio)
    {
        if (!subProdMadeRatio.HasValue) return 0m;

        var effectiveMadeRatio = subProdMadeRatio.Value;
        if (recoveryFinished)
        {
            if (isFixedFamily)
                effectiveMadeRatio = totalQuantity > 0 && recoveredQty.HasValue
                    ? recoveredQty.Value * 100m / totalQuantity
                    : 0m;
            else
                effectiveMadeRatio = totalWeight > 0m && recoveredWeight.HasValue
                    ? recoveredWeight.Value / totalWeight * 100m
                    : 0m;
        }

        var value = effectiveMadeRatio - openedMadeRatio;
        return value > 0m ? value : 0m;
    }

    /// <summary>
    /// 估算投料总比(%) = 已投料比 + 未投料计划内折算率 + 未投料计划外折算率 + 未开卡委外制成比，钳制到 [0, 999]。
    /// 已投料比 = 工单流转比（批次侧实际产出 ÷ 工单需求）
    ///          + 备料出库工单比（仅备料成品区销售出库 ÷ 工单需求）。
    ///
    /// <para>
    /// ⚠️ 2026-11-26（四块口径）：委外制成品<b>不再整块排除，而是拆分到 B、D 两项各计一次</b>。
    /// ① B 未投料·计划内折算率：剩余计划重量重新扣减 <c>SubMfgRaw</c>（委外已发原料），使委外制成品部分不混进 B；
    /// ② D 未开卡委外制成比：委外制成品中尚未开卡的部分（有效制成比 − 工单流转比）单独计入；
    /// ③ A 已投料比仍不含「委外制成比」——回收后开卡计入工单流转比，避免与「委外制成比」重复计量。
    /// 数学上 A + D = 工单流转比 + 备料出库比 + (有效制成比 − 工单流转比) = 有效制成比 + 备料出库比
    /// （有效制成比 ≥ 工单流转比时），委外只计一次；工单流转比 &gt; 有效制成比时 D 钳制为 0。
    /// </para>
    /// </summary>
    public static decimal ComputeEstimatedInputRatio(
        decimal flowOutputRatio, decimal stockOutRatio,
        decimal remainingPlanRate, decimal unopenedPendingRate,
        decimal subProdUnopenedMadeRatio)
    {
        var value = flowOutputRatio + stockOutRatio + remainingPlanRate + unopenedPendingRate
                    + subProdUnopenedMadeRatio;
        if (value < 0m) return 0m;
        return value > 999m ? 999m : value;
    }

    private static decimal ComputeDivertedRate(decimal planRate, decimal planWeight, decimal divertedWeight)
        => planWeight > 0m ? divertedWeight / planWeight * planRate : 0m;

    private static decimal Max0(decimal value) => value > 0m ? value : 0m;
}
