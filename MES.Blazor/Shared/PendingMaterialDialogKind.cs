using MES.Core.Constants;

namespace MES.Blazor.Shared;

/// <summary>
/// 「原料需求」矩阵下钻弹窗的列形态（2026-12 改版）—— 决定弹窗的关键量列与吨位口径。
/// 待投料侧：完善用料（单行）+ 执行用料 5 阶段（计划料未购 / 已购未至 / 已至在库 / 已出库未开卡 / 非计划料）+ 质量补料；
/// 成购侧：成品 4 阶段（未购 / 已购未至 / 已至在库 / 已出库未开卡）。
/// ⚠️ 由「矩阵行键」解析（见 <see cref="PendingMaterialDialogKindExtensions.Resolve"/>），页面**不得**自行硬编码判断，
///    否则行键改名时静默错列。
/// </summary>
public enum PendingMaterialDialogKind
{
    /// <summary>完善用料（单行，关键量 = 理论补料量 = 粗略补料量；另列「理论缺少量」），无「分类用料占比」列</summary>
    Improve,

    /// <summary>执行用料 · 计划料未购（关键量 = 计划料未购量）</summary>
    ExecutePlanUnpurchased,

    /// <summary>执行用料 · 计划料已购未至（关键量 = 计划料已购未至量）</summary>
    ExecutePlanOrderedPending,

    /// <summary>执行用料 · 计划料已至在库（关键量 = 计划料已至在库量）</summary>
    ExecutePlanArrivedPendingOut,

    /// <summary>执行用料 · 计划料已出库未开卡（关键量 = 计划料已出库未开卡量）</summary>
    ExecutePlanOutSelfUnopened,

    /// <summary>执行用料 · 非计划料（关键量 = 非计划料量）</summary>
    ExecuteUnplanned,

    /// <summary>成购（外购成品）· 未购（关键量 = 成品未购量）</summary>
    PurchaseUnpurchased,

    /// <summary>成购（外购成品）· 已购未至（关键量 = 采购单已下未到货）</summary>
    PurchaseOrderedPending,

    /// <summary>成购（外购成品）· 已至在库（关键量 = 到料批在库剩余）</summary>
    PurchaseArrivedPendingOut,

    /// <summary>成购（外购成品）· 已出库未开卡（关键量 = 本工单生产领用未开卡；已排除直接销售出库）</summary>
    PurchaseOutSelfUnopened,

    /// <summary>
    /// 质量补料（关键量 = **理论补料量** = 该行矩阵格同源的粗略补料量，2026-12 与完善用料同公式）。
    /// ⚠️ 该形态**不渲染「现用料计划」列**与「分类用料占比」列；成购矩阵不渲染该行。
    /// </summary>
    QualityReplenish,
}

/// <summary>行键 → 弹窗形态 的解析（单一出口）</summary>
public static class PendingMaterialDialogKindExtensions
{
    /// <summary>
    /// 解析弹窗形态（待投料 5 阶段键与成购 4 阶段键互不重叠，故 <paramref name="purchaseOnly"/> 不参与分派）：
    /// · 执行用料 5 阶段伪键 → 各自形态；
    /// · 成购 4 阶段伪键 → 成品口径形态；
    /// · 质量补料行键 → 质量补料；
    /// · 完善用料基础行键 / 未知行键 → 完善用料（防御性默认）。
    /// </summary>
    public static PendingMaterialDialogKind Resolve(string rowKey, bool purchaseOnly)
    {
        return rowKey switch
        {
            RawMaterialLockMatrixRows.ExecutePlanPlanUnpurchased => PendingMaterialDialogKind.ExecutePlanUnpurchased,
            RawMaterialLockMatrixRows.ExecutePlanPlanOrderedPending => PendingMaterialDialogKind.ExecutePlanOrderedPending,
            RawMaterialLockMatrixRows.ExecutePlanPlanArrivedPendingOut => PendingMaterialDialogKind.ExecutePlanArrivedPendingOut,
            RawMaterialLockMatrixRows.ExecutePlanPlanOutSelfUnopened => PendingMaterialDialogKind.ExecutePlanOutSelfUnopened,
            RawMaterialLockMatrixRows.ExecutePlanUnplanned => PendingMaterialDialogKind.ExecuteUnplanned,
            // 成购（外购成品）4 阶段（仅成购矩阵渲染）
            RawMaterialLockMatrixRows.ExecutePlanFinishUnpurchased => PendingMaterialDialogKind.PurchaseUnpurchased,
            RawMaterialLockMatrixRows.ExecutePlanFinishOrderedPending => PendingMaterialDialogKind.PurchaseOrderedPending,
            RawMaterialLockMatrixRows.ExecutePlanFinishArrivedPendingOut => PendingMaterialDialogKind.PurchaseArrivedPendingOut,
            RawMaterialLockMatrixRows.ExecutePlanFinishOutSelfUnopened => PendingMaterialDialogKind.PurchaseOutSelfUnopened,
            // 质量补料：真实备注键（非伪键），成购矩阵不渲染该行 → 与 purchaseOnly 无关
            RawMaterialLockRemarkKeys.QualityReplenish => PendingMaterialDialogKind.QualityReplenish,
            _ => PendingMaterialDialogKind.Improve,
        };
    }
}
