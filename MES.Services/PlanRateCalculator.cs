using MES.Core.Enums;
using MES.Core.Helpers;
using WoEntity = MES.Data.Entities.WorkOrder.WorkOrder;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Warehouse;

namespace MES.Services;

/// <summary>
/// 用料计划满足率/状态计算（静态工具类，供 WorkOrderExecutionService / WorkOrderService 共用）
/// </summary>
internal static class PlanRateCalculator
{
    /// <summary>
    /// 生产侧满足率（荒管采购 + 圆棒穿孔，经生产过程、测算量已含损耗）。
    /// 与 <see cref="ComputePurchasePlanRate"/> 之和即工单用料计划满足率。
    /// </summary>
    public static decimal ComputeProductionPlanRate(
        WoEntity wo,
        List<PurchaseSemiPlan> semiPlans,
        List<RoundBarPiercingPlan> piercingPlans)
    {
        var rate = 0m;
        if (semiPlans.Count > 0)
            rate += CalculatePlanRate(wo, semiPlans.Cast<object>().ToList(), isSemi: true, isPiercing: false);
        if (piercingPlans.Count > 0)
            rate += CalculatePlanRate(wo, piercingPlans.Cast<object>().ToList(), isSemi: false, isPiercing: true);
        return rate;
    }

    /// <summary>外购成品侧满足率（直采成品，不经生产、无损耗）。</summary>
    public static decimal ComputePurchasePlanRate(
        WoEntity wo,
        List<PurchaseFinishedPlan> finishPlans)
        => finishPlans.Count > 0
            ? CalculatePlanRate(wo, finishPlans.Cast<object>().ToList(), isSemi: false, isPiercing: false)
            : 0m;

    /// <summary>
    /// 统一状态判定：「用料计划状态」与「估算用料状态」共用，全部阈值取自配置表（MaterialPlanStatus 分类）。
    /// 满足下限按侧折算损耗（生产侧 定尺 102% / 非定尺 105% / 定尺小单改小批量满足率；外购成品 100%）。
    /// </summary>
    public static MaterialPlanStatus EvaluateStatus(
        decimal totalRate,
        decimal productionRate,
        decimal purchaseRate,
        bool isFixedFamily,
        decimal totalQuantity,
        decimal fixedSatisfied,
        decimal nonFixedSatisfied,
        decimal fixedPartial,
        decimal nonFixedPartial,
        decimal finishedPurchasePartial,
        decimal smallBatchMaxQty,
        decimal smallBatchSatisfiedRate)
    {
        var partial = isFixedFamily ? fixedPartial : nonFixedPartial;
        var satisfiedUpper = isFixedFamily ? fixedSatisfied : nonFixedSatisfied;

        // 小批量（仅定尺按支数）：支数不超过阈值的小单不套损耗折算，满足下限改用小批量满足率
        if (isFixedFamily && smallBatchSatisfiedRate > 0
            && totalQuantity > 0 && totalQuantity <= smallBatchMaxQty)
        {
            partial = smallBatchSatisfiedRate;
        }

        return CalculateOverallStatus(totalRate, productionRate, purchaseRate, partial, satisfiedUpper, finishedPurchasePartial);
    }

    /// <summary>
    /// 从 3 种用料计划数据（荒管采购/成品采购/圆棒穿孔）计算工单级满足率 + 状态
    /// </summary>
    public static (decimal rate, int status) ComputeWorkOrderRate(
        WoEntity wo,
        List<PurchaseSemiPlan> semiPlans,
        List<PurchaseFinishedPlan> finishPlans,
        List<RoundBarPiercingPlan> piercingPlans,
        decimal fixedSatisfied = 110m,
        decimal nonFixedSatisfied = 120m,
        decimal fixedPartial = 102m,
        decimal nonFixedPartial = 105m,
        decimal finishedPurchasePartial = 100m,
        decimal smallBatchMaxQty = 20m,
        decimal smallBatchSatisfiedRate = 100m)
    {
        if (semiPlans.Count + finishPlans.Count + piercingPlans.Count == 0)
            return (0, 0);

        // 生产侧（荒管采购 + 圆棒穿孔）经生产过程，测算量已含损耗；外购成品直采成品，不经生产、无损耗（下限默认 100%）
        var productionRate = ComputeProductionPlanRate(wo, semiPlans, piercingPlans);
        var purchaseRate = ComputePurchasePlanRate(wo, finishPlans);

        var totalRate = Math.Min(productionRate + purchaseRate, 999m);
        var status = EvaluateStatus(
            totalRate, productionRate, purchaseRate,
            wo.LengthStatus.IsFixedFamily(), wo.TotalQuantity,
            fixedSatisfied, nonFixedSatisfied,
            fixedPartial, nonFixedPartial, finishedPurchasePartial,
            smallBatchMaxQty, smallBatchSatisfiedRate);
        return (totalRate, (int)status);
    }

    private static decimal CalculatePlanRate(WoEntity wo, List<object> plans, bool isSemi, bool isPiercing)
    {
        if (wo.LengthStatus.IsFixedFamily())
        {
            int effectivePieces;
            if (isSemi || isPiercing)
            {
                // 原料采购 / 圆棒穿孔：原料支数 × 投料倍率
                effectivePieces = (int)plans.Sum(p =>
                {
                    if (isSemi && p is PurchaseSemiPlan sp)
                        return (sp.RequiredPieces ?? 0) * sp.InputMultiple;
                    if (isPiercing && p is RoundBarPiercingPlan rp)
                        return (rp.RequiredPieces ?? 0) * rp.InputMultiple;
                    return 0;
                });
            }
            else
            {
                // 成品采购：直接按实际采购支数
                effectivePieces = plans.Sum(p => p is PurchaseFinishedPlan fp ? fp.RequiredPiece ?? 0 : 0);
            }

            if (wo.TotalQuantity <= 0) return 0;
            return Math.Round((decimal)effectivePieces / wo.TotalQuantity * 100m, 0);
        }
        else
        {
            decimal effectiveWeight;
            if (isSemi || isPiercing)
            {
                effectiveWeight = plans.Sum(p =>
                {
                    if (isSemi && p is PurchaseSemiPlan sp)
                        return sp.RequiredWeight;
                    if (isPiercing && p is RoundBarPiercingPlan rp)
                        return rp.RequiredWeight;
                    return 0;
                });
            }
            else
            {
                effectiveWeight = plans.Sum(p => p is PurchaseFinishedPlan fp ? fp.RequiredWeight : 0);
            }

            if (wo.TotalWeight <= 0) return 0;
            return Math.Round(effectiveWeight / wo.TotalWeight * 100m, 0);
        }
    }

    private static MaterialPlanStatus CalculateOverallStatus(
        decimal totalRate, decimal productionRate, decimal purchaseRate,
        decimal partialLower, decimal satisfiedUpper, decimal finishedPurchaseLower)
    {
        if (totalRate <= 0) return MaterialPlanStatus.NotPlanned;
        if (totalRate > satisfiedUpper) return MaterialPlanStatus.Excess;

        // 满足下限 = 损耗折算线：各类计划量按 100/自身下限 折回不损口径
        // 生产侧（荒管/圆棒）= 定尺 102% / 非定尺 105%（定尺小单改用小批量满足率）；外购成品不经生产 = 默认 100%
        var effectiveCoverage = 0m;
        if (partialLower > 0)
            effectiveCoverage += productionRate * 100m / partialLower;
        else
            effectiveCoverage += productionRate;

        if (finishedPurchaseLower > 0)
            effectiveCoverage += purchaseRate * 100m / finishedPurchaseLower;
        else
            effectiveCoverage += purchaseRate;

        return effectiveCoverage < 100m ? MaterialPlanStatus.Partial : MaterialPlanStatus.Satisfied;
    }
}
