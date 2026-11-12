using MES.Core.Constants;

namespace MES.Blazor.Shared;

/// <summary>
/// 「原料需求」矩阵下钻弹窗的列形态（2026-09-17 用户指定）—— 决定弹窗的关键量列与吨位口径。
/// 六个形态 = 拆行模式下「完善·未完整 / 完善·已计划 / 执行未购 / 执行在途」× 成购两档。
/// ⚠️ 由「矩阵行键 + purchaseOnly」解析（见 <see cref="Resolve"/>），页面**不得**自行硬编码判断，
///    否则行键改名时静默错列。
/// </summary>
public enum PendingMaterialDialogKind
{
    /// <summary>完善用料计划 · 未完整（关键量 = 理论缺少量），无「分类用料占比」列</summary>
    ImproveIncomplete,

    /// <summary>
    /// 完善用料计划 · 已计划 / 部分采购（关键量 = 理论缺少量，另列 未购量 / 在途量），无「分类用料占比」列。
    /// ⚠️ 该形态由**四个**行键共用（完善·已计划 + 完善·部分采购 × 待投料 / 成购）——2026-09-17 用户拍板
    ///    「成购矩阵中这两行的弹窗与『原料需求 · 完善用料计划』本质是一样的」，故**不另设形态**。
    /// </summary>
    ImprovePlanned,

    /// <summary>执行用料计划 · 未购（关键量 = 未购量）</summary>
    ExecuteUnpurchased,

    /// <summary>执行用料计划 · 在途（关键量 = 在途量，可点开在途明细）</summary>
    ExecuteInTransit,

    /// <summary>成购（外购成品）· 未购（关键量 = 成品未购量）</summary>
    PurchaseUnpurchased,

    /// <summary>成购（外购成品）· 在途（关键量 = 成品在途量，可点开在途明细）</summary>
    PurchaseInTransit,

    /// <summary>
    /// 质量补料（关键量 = **理论补料量** = 该行矩阵格同源的 <c>CalcPending</c>，2026-09-17 用户指定）。
    /// ⚠️ 该形态**不渲染「现用料计划」列**（用户指定 11 列字段集不含它）与「分类用料占比」列；
    ///    行键恰为真实备注键 <c>QualityReplenish</c>（非伪键），成购矩阵不渲染该行。
    /// </summary>
    QualityReplenish,
}

/// <summary>行键 × 成购 → 弹窗形态 的解析（单一出口）</summary>
public static class PendingMaterialDialogKindExtensions
{
    /// <summary>
    /// 解析弹窗形态：
    /// · 完善档「已计划」/「部分采购」两行键 → **两档矩阵同形态**「完善·已计划」（用户拍板，成购不另设形态）；
    /// · 执行档两伪键 → 待投料矩阵取 未购 / 在途，成购矩阵取 成品未购 / 成品在途；
    /// · 质量补料行键 → 质量补料（十一列固定字段集，末列「理论补料量」）；
    /// · 完善档「未完整」伪键 / 基础行键 → 完善·未完整。
    /// 未知行键回落到「完善·未完整」（防御性默认，不应发生；「生产返整补足」行未开放下钻也走此兜底）。
    /// </summary>
    public static PendingMaterialDialogKind Resolve(string rowKey, bool purchaseOnly)
    {
        return rowKey switch
        {
            // 完善·已计划 / 部分采购两行：待投料 / 成购同形态（关键量仍取 未购量 / 在途量，成购不改成品口径列）
            RawMaterialLockMatrixRows.ImprovePlanPlanned or
            RawMaterialLockMatrixRows.ImprovePlanPartialPurchase => PendingMaterialDialogKind.ImprovePlanned,
            RawMaterialLockMatrixRows.ExecutePlanUnpurchased => purchaseOnly
                ? PendingMaterialDialogKind.PurchaseUnpurchased
                : PendingMaterialDialogKind.ExecuteUnpurchased,
            RawMaterialLockMatrixRows.ExecutePlanInTransit => purchaseOnly
                ? PendingMaterialDialogKind.PurchaseInTransit
                : PendingMaterialDialogKind.ExecuteInTransit,
            // 质量补料：真实备注键（非伪键），成购矩阵不渲染该行 → 与 purchaseOnly 无关
            RawMaterialLockRemarkKeys.QualityReplenish => PendingMaterialDialogKind.QualityReplenish,
            _ => PendingMaterialDialogKind.ImproveIncomplete,
        };
    }
}
