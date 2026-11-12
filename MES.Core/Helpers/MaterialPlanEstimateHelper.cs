namespace MES.Core.Helpers;

/// <summary>
/// G4「估算用料」三率收口（计划外投料率 / 被挪用投料率 / 估算投料总比）。
///
/// 口径约定：
/// - 分母与「用料计划满足率」同基数（定尺族按支数、非定尺按重量），故三率可与满足率直接加减；
/// - 计划外投料只发生在原材料侧（库料开卡 / 批次拆分 / 库料未开卡），因此只加在生产侧；
/// - 被挪用同样只发生在原材料「到料出库」侧，但成品采购到料也可能被其它工单领用，
///   故按「生产侧 / 外购侧」各自的计划重量分别折算，再乘各自计划率；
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
    /// 计划外投料率(%)。
    /// 定尺族（支数口径）= (库料开卡支数 + 批次拆分支数 + 0.9 × 库料未开卡支数) × 投料倍率 ÷ 总支数 × 100；
    /// 非定尺（重量口径）= (库料开卡重量 + 批次拆分重量 + 0.9 × 库料未开卡重量) ÷ 总重量 × 100。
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
            return pieces * multiple / totalQuantity * 100m;
        }

        if (totalWeight <= 0m) return 0m;
        return (selfUsedWeight + splitInputWeight + UnopenedConfidenceFactor * unopenedWeight)
               / totalWeight * 100m;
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

    /// <summary>估算投料总比(%) = 满足率 + 计划外投料率 − 被挪用投料率，钳制到 [0, 999]。</summary>
    public static decimal ComputeEstimatedInputRatio(
        decimal materialPlanRate, decimal unplannedInputRate, decimal divertedInputRate)
    {
        var value = materialPlanRate + unplannedInputRate - divertedInputRate;
        if (value < 0m) return 0m;
        return value > 999m ? 999m : value;
    }

    private static decimal ComputeDivertedRate(decimal planRate, decimal planWeight, decimal divertedWeight)
        => planWeight > 0m ? divertedWeight / planWeight * planRate : 0m;
}
