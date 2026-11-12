using MES.Core.Helpers;

namespace MES.Services.Helpers;

/// <summary>
/// 「待投原料 / 成购」按量分解计算器（**报表矩阵口径**唯一实现，2026-09-17 抽为共享）。
/// 两处消费严格同源，故「现订单负荷总量」页三行与「原料需求」报表矩阵格数值恒等：
/// · <c>RawMaterialLockPlanAndExecutionService</c>（报表 Tab3 待投原料矩阵 + 下钻弹窗）；
/// · <c>ProductionOverviewService</c>（订单负荷总量页「原料锁定」三行）。
/// ⚠️ 与工单列表页 <c>WorkOrderExecutionSummaryDto.InTransitWeight</c>（get-only 残差 <c>Max(0, 原料未至 − 未购量)</c>，
///    **未扣成品在途量**）**有意不一致**，两者勿互改。
/// 四分解不变式：原料侧未购量 + 在途量 + 成品未购量 + 成品在途量 ≡ 原料未至（两矩阵所有格之和守恒）。
/// </summary>
public static class RawMaterialPendingHelper
{
    /// <summary>
    /// 未购量（kg）= 三档「计划 − 已委外/已采购」缺口之和 —— 圆棒穿孔 + 荒管采购 + 成品采购；
    /// 每档仅在缺口显著时取值（缺口 &gt; 该档计划量×3% <b>或</b> &gt; 200kg），否则该档计 0（小缺口降噪），
    /// 详见 <c>MaterialPlanToleranceProvider.IsSignificantGap</c>。
    /// 口径 = <c>WorkOrderExecutionSummaryDto.UnpurchasedWeight</c> 计算属性（此处为内存版，报表 Tab3 执行档拆行用）。
    /// ⚠️ 未购 = 下单口径（委外量/采购量），与「现可投料总重」的到货口径不同。
    /// ⚠️ 本值**含成品档**；「原料侧未购量」= 本值 − <see cref="CalcFinishUnpurchasedWeight"/>（两者成品档同源同值，相减恒等，
    /// 2026-09-17 用户拍板：原料表未购侧剔除成品采购，避免与成购矩阵重复计量）。
    /// </summary>
    public static decimal CalcUnpurchasedWeight(
        decimal piercingPlanWeight, decimal piercingSubOutWeight,
        decimal semiPlanWeight, decimal semiOrderWeight,
        decimal finishPlanWeight, decimal finishOrderWeight)
    {
        var piercing = piercingPlanWeight - piercingSubOutWeight;
        var semi = semiPlanWeight - semiOrderWeight;
        var finish = finishPlanWeight - finishOrderWeight;
        return (MaterialPlanToleranceProvider.IsSignificantGap(piercing, piercingPlanWeight) ? piercing : 0m)
             + (MaterialPlanToleranceProvider.IsSignificantGap(semi, semiPlanWeight) ? semi : 0m)
             + (MaterialPlanToleranceProvider.IsSignificantGap(finish, finishPlanWeight) ? finish : 0m);
    }

    /// <summary>
    /// 原料未至（kg）= 计划投料总重 − 现可投料总重（到货口径）；仅在缺口显著时取值
    /// （缺口 &gt; 计划投料总重×3% <b>或</b> &gt; 200kg），否则为 0（小缺口降噪）。
    /// 口径 = <c>WorkOrderExecutionSummaryDto.TotalMissingWeight</c> 计算属性（此处为内存版）。
    /// 在途量 = 本值 − 未购量 − 成品在途量 的残差（<c>Max(0, …)</c>，见 <see cref="CalcInTransitWeight"/>），
    /// 故「未购量 + 在途量 + 成品在途量 ≡ 原料未至」（成品未购量已含在未购量内，不再单列）；
    /// 又因「未购量 = 原料侧未购量 + 成品未购量」，等价于四分解正交式
    /// 「原料侧未购量 + 在途量 + 成品未购量 + 成品在途量 ≡ 原料未至」——即**两矩阵所有格之和守恒**（2026-09-17 修正后成立）。
    /// ⚠️ 报表 Tab3「执行用料计划·在途」行的在途量**排除外购（成品在途量）**，与工单列表页 InTransitWeight（不排除）口径有意不同。
    /// </summary>
    public static decimal CalcMissingWeight(decimal planWeight, decimal availableWeight)
    {
        var gap = planWeight - availableWeight;
        return MaterialPlanToleranceProvider.IsSignificantGap(gap, planWeight) ? gap : 0m;
    }

    /// <summary>
    /// 计划投料总重（kg）= 三类计划量之和（圆棒穿孔 / 荒管 / 成品）。
    /// </summary>
    public static decimal CalcPlanWeight(
        decimal piercingPlanWeight, decimal semiPlanWeight, decimal finishPlanWeight)
        => piercingPlanWeight + semiPlanWeight + finishPlanWeight;

    /// <summary>
    /// 现可投料总重（kg）= 三类到位量之和（穿孔委外到 / 荒管到 / 成品到）。
    /// </summary>
    public static decimal CalcAvailableWeight(
        decimal piercingSubInWeight, decimal semiInWeight, decimal finishInWeight)
        => piercingSubInWeight + semiInWeight + finishInWeight;

    /// <summary>
    /// 成品未购量（kg）= 成品计划量 − 成品已采购量；仅在缺口显著时取值（同三档门控），否则 0。
    /// 挂「执行用料计划·未购」行（成购矩阵），与 <see cref="CalcUnpurchasedWeight"/> 的成品档**同源同值**（同门控同公式）
    /// → 故「原料侧未购量 = 未购量 − 本值」为精确相减，不会引入残差。
    /// </summary>
    public static decimal CalcFinishUnpurchasedWeight(decimal finishPlanWeight, decimal finishOrderWeight)
    {
        var gap = finishPlanWeight - finishOrderWeight;
        return MaterialPlanToleranceProvider.IsSignificantGap(gap, finishPlanWeight) ? gap : 0m;
    }

    /// <summary>
    /// 成品在途量（kg）= Max(0, 成品已采购量 − 成品已到货量)（已下达采购单但未到货）。
    /// 挂「执行用料计划·在途」行（成购矩阵）；<b>不设显著门槛</b>（到货差异属实时数据，不做降噪）。
    /// </summary>
    public static decimal CalcFinishInTransitWeight(decimal finishOrderWeight, decimal finishInWeight)
    {
        var diff = finishOrderWeight - finishInWeight;
        return diff > 0m ? diff : 0m;
    }

    /// <summary>
    /// 在途量（kg）= Max(0, 原料未至 − 未购量 − 成品在途量) —— **排除外购**（成品的「已下单未到货」由成购矩阵单独表达）。
    /// ⚠️ 2026-09-17 修正：原式减的是「成品采购缺口（计划 − 到货）」，会把「成品未下单」多扣一次
    /// （该值已含在未购量内）→ 改为减「成品在途量（已采购 − 已到货）」。
    /// </summary>
    public static decimal CalcInTransitWeight(
        decimal planWeight, decimal availableWeight, decimal unpurchasedWeight, decimal finishInTransitWeight)
    {
        var residual = CalcMissingWeight(planWeight, availableWeight) - unpurchasedWeight - finishInTransitWeight;
        return residual > 0m ? residual : 0m;
    }

    /// <summary>
    /// 是否「单一成品采购」工单：成品采购计划量 &gt; 0，且其余 2 类计划量（穿孔/荒管）全部 ≤ 0。
    /// 待投料口径（方案 B）扣除这类工单的单数与重量；成购口径按「包含」（FinishPlanWeight &gt; 0）统计单数。
    /// </summary>
    public static bool IsSingleFinishPurchase(
        decimal finishPlanWeight,
        decimal piercingPlanWeight,
        decimal semiPlanWeight)
        => finishPlanWeight > 0
            && piercingPlanWeight <= 0
            && semiPlanWeight <= 0;
}
