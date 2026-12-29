using MES.Core.Helpers;

namespace MES.Core.Constants;

/// <summary>
/// 「原料需求」矩阵行定义（2026-12 用户决策改版）：
/// 拆行模式下，**完善用料**档收敛为 **1 行**、**质量补料**档 **1 行**（两者取「粗略补料量」），
/// **执行用料**档按原料侧「待投料流转五阶段」拆 **5 行**：
/// · **完善用料**（<see cref="RawMaterialLockRemarkKeys.ImprovePlan"/> 直接作行键）：
///   重量 = 工单总重 × 投料倍率 × Max(0, 1.05 − 估算投料总比/100)（<c>CalcRoughPending</c>，不门控）。
/// · **质量补料**（<see cref="RawMaterialLockRemarkKeys.QualityReplenish"/>）：同完善用料公式。
/// · **执行用料**（原料侧 = 穿孔 + 荒管两档，**剔除成品采购档**避免与成购块重复；
///   5 行 = 计划料未购 → 计划料已购未至 → 计划料已至在库 → 计划料已出库未开卡 → 非计划料）：
///   · <see cref="ExecutePlanPlanUnpurchased"/> 计划料未购（穿孔/荒管 Max(0, 计划 − 已下单)）；
///   · <see cref="ExecutePlanPlanOrderedPending"/> 计划料已购未至（穿孔委外待回收 + 荒管采购未到货）；
///   · <see cref="ExecutePlanPlanArrivedPendingOut"/> 计划料已至在库（穿孔/荒管到料未出库）；
///   · <see cref="ExecutePlanPlanOutSelfUnopened"/> 计划料已出库未开卡（本工单）；
///   · <see cref="ExecutePlanUnplanned"/> 非计划料（库料未开卡 + 库料本工单使用）。
/// · **成购（外购成品）块拆 4 行**（2026-12 用户决策，对齐原料侧四档流转：
///   未购 → 已购未至 → 已至在库 → 已出库未开卡；**仅统计执行用料档**工单）：
///   · <see cref="ExecutePlanFinishUnpurchased"/> 未购（成品计划 − 成品已采购，3%+200kg 门控）；
///   · <see cref="ExecutePlanFinishOrderedPending"/> 已购未至（采购单已下未到货）；
///   · <see cref="ExecutePlanFinishArrivedPendingOut"/> 已至在库（到料批已入库未领用）；
///   · <see cref="ExecutePlanFinishOutSelfUnopened"/> 已出库未开卡（本工单生产领用未开卡）；
///      ⚠️ 只计生产领用（<c>OutboundType.ProductionPick</c>），**销售/退货/委外/其它出库一律不计**，
///      故「直接销售出库」天然被排除，无需额外判断。
/// 使用方：报表总览 Tab3「原料需求」+ 工单用料计划总览页（<c>/material-plan-overview</c>）卡片；
/// 原锁计划页（<c>/raw-material-lock</c>）仍用基础 3 行（<see cref="Basic"/>）。
/// ⚠️ 不得改 <see cref="RawMaterialLockRemarkKeys.All"/>：那是原锁类型三值**状态机**常量
///    （<c>IsKey</c>/<c>ToKey</c>/<c>KeySet</c> 与读模型写入均依赖它），矩阵行序只是它的一个消费视角，
///    拆行键属「伪行键」，**不得**进入状态机集合。
/// </summary>
public static class RawMaterialLockMatrixRows
{
    // ===== 执行用料 · 原料侧待投料五阶段（2026-12 用户决策）=====

    /// <summary>执行用料 · 计划料未购（穿孔/荒管 Max(0, 计划 − 已下单)）</summary>
    public const string ExecutePlanPlanUnpurchased = "ExecutePlan_PlanUnpurchased";

    /// <summary>执行用料 · 计划料已购未至（穿孔委外待回收 + 荒管采购未到货）</summary>
    public const string ExecutePlanPlanOrderedPending = "ExecutePlan_PlanOrderedPending";

    /// <summary>执行用料 · 计划料已至在库（穿孔/荒管到料未出库）</summary>
    public const string ExecutePlanPlanArrivedPendingOut = "ExecutePlan_PlanArrivedPendingOut";

    /// <summary>执行用料 · 计划料已出库未开卡（本工单）</summary>
    public const string ExecutePlanPlanOutSelfUnopened = "ExecutePlan_PlanOutSelfUnopened";

    /// <summary>执行用料 · 非计划料（库料未开卡 + 库料本工单使用）</summary>
    public const string ExecutePlanUnplanned = "ExecutePlan_Unplanned";

    // ===== 成购（外购成品）块四阶段行键（2026-12 用户决策：对齐原料侧四档流转）=====

    /// <summary>成购（外购成品）· 未购（成品计划 − 成品已采购，3%+200kg 门控）—— **仅成购矩阵**</summary>
    public const string ExecutePlanFinishUnpurchased = "ExecutePlan_FinishUnpurchased";

    /// <summary>成购（外购成品）· 已购未至（采购单已下未到货）—— **仅成购矩阵**</summary>
    public const string ExecutePlanFinishOrderedPending = "ExecutePlan_FinishOrderedPending";

    /// <summary>成购（外购成品）· 已至在库（到料批已入库未领用）—— **仅成购矩阵**</summary>
    public const string ExecutePlanFinishArrivedPendingOut = "ExecutePlan_FinishArrivedPendingOut";

    /// <summary>
    /// 成购（外购成品）· 已出库未开卡（本工单生产领用未开卡）—— **仅成购矩阵**。
    /// ⚠️ 只计生产领用出库（<c>OutboundType.ProductionPick</c>），销售/退货/委外/其它出库不计 → 「直接销售出库」天然排除。
    /// </summary>
    public const string ExecutePlanFinishOutSelfUnopened = "ExecutePlan_FinishOutSelfUnopened";

    /// <summary>拆行标签后缀（拼在备注中文之后）</summary>
    public const string PlanUnpurchasedSuffix = "·计划料未购";
    public const string PlanOrderedPendingSuffix = "·计划料已购未至";
    public const string PlanArrivedPendingOutSuffix = "·计划料已至在库";
    public const string PlanOutSelfUnopenedSuffix = "·计划料已出库未开卡";
    public const string UnplannedSuffix = "·非计划料";
    public const string FinishUnpurchasedSuffix = "·未购";
    public const string FinishOrderedPendingSuffix = "·已购未至";
    public const string FinishArrivedPendingOutSuffix = "·已至在库";
    public const string FinishOutSelfUnopenedSuffix = "·已出库未开卡";

    /// <summary>基础 3 行（行键 = 原锁类型 Key，行序 = <see cref="RawMaterialLockRemarkKeys.All"/>）</summary>
    public static readonly string[] Basic = RawMaterialLockRemarkKeys.All;

    /// <summary>
    /// 拆行模式**全行集 11 行**（= 待投料 7 行 + 成购 4 行，两组行键互不重叠）。
    /// ⚠️ 两个矩阵各自按行键**子集**渲染：待投料 = <see cref="PendingRows"/>（7 行）、
    ///    成购 = <see cref="PurchaseRows"/>（4 行）；行号一律由前端按行键 <c>IndexOf</c> 求出，**不得硬编码下标**。
    /// </summary>
    public static readonly string[] SplitRows =
    [
        // 待投料（7 行）
        RawMaterialLockRemarkKeys.ImprovePlan,
        ExecutePlanPlanUnpurchased,
        ExecutePlanPlanOrderedPending,
        ExecutePlanPlanArrivedPendingOut,
        ExecutePlanPlanOutSelfUnopened,
        ExecutePlanUnplanned,
        RawMaterialLockRemarkKeys.QualityReplenish,
        // 成购（4 行，对齐原料侧未购 → 已购未至 → 已至在库 → 已出库未开卡）
        ExecutePlanFinishUnpurchased,
        ExecutePlanFinishOrderedPending,
        ExecutePlanFinishArrivedPendingOut,
        ExecutePlanFinishOutSelfUnopened,
    ];

    /// <summary>
    /// 待投料矩阵渲染行（7 行）：完善用料 → 执行用料 5 阶段 → 质量补料。
    /// </summary>
    public static readonly string[] PendingRows =
    [
        RawMaterialLockRemarkKeys.ImprovePlan,
        ExecutePlanPlanUnpurchased,
        ExecutePlanPlanOrderedPending,
        ExecutePlanPlanArrivedPendingOut,
        ExecutePlanPlanOutSelfUnopened,
        ExecutePlanUnplanned,
        RawMaterialLockRemarkKeys.QualityReplenish,
    ];

    /// <summary>
    /// 成购（外购成品）矩阵渲染行（4 行），行序：未购 → 已购未至 → 已至在库 → 已出库未开卡。
    /// </summary>
    public static readonly string[] PurchaseRows =
    [
        ExecutePlanFinishUnpurchased,
        ExecutePlanFinishOrderedPending,
        ExecutePlanFinishArrivedPendingOut,
        ExecutePlanFinishOutSelfUnopened,
    ];

    /// <summary>矩阵行序（split = true 取 11 行拆行版，否则基础 3 行）</summary>
    public static string[] Sequence(bool split) => split ? SplitRows : Basic;

    /// <summary>是否执行用料原料侧五阶段伪键（用于服务层/联动按 5 阶段分流）</summary>
    public static bool IsExecuteStageKey(string? rowKey) => rowKey is
        ExecutePlanPlanUnpurchased or ExecutePlanPlanOrderedPending or
        ExecutePlanPlanArrivedPendingOut or ExecutePlanPlanOutSelfUnopened or ExecutePlanUnplanned;

    /// <summary>是否成购（外购成品）四阶段伪键（用于服务层/联动按 4 阶段分流）</summary>
    public static bool IsFinishStageKey(string? rowKey) => rowKey is
        ExecutePlanFinishUnpurchased or ExecutePlanFinishOrderedPending or
        ExecutePlanFinishArrivedPendingOut or ExecutePlanFinishOutSelfUnopened;

    /// <summary>行键 → 归属原锁类型 Key（拆行伪键回落到所属档位备注 Key）</summary>
    public static string ToRemarkKey(string rowKey) => rowKey switch
    {
        ExecutePlanFinishUnpurchased or ExecutePlanFinishOrderedPending or
        ExecutePlanFinishArrivedPendingOut or ExecutePlanFinishOutSelfUnopened => RawMaterialLockRemarkKeys.ExecutePlan,
        ExecutePlanPlanUnpurchased or ExecutePlanPlanOrderedPending or
        ExecutePlanPlanArrivedPendingOut or ExecutePlanPlanOutSelfUnopened or
        ExecutePlanUnplanned => RawMaterialLockRemarkKeys.ExecutePlan,
        _ => rowKey,
    };

    /// <summary>行标签（备注中文走显示字典，可被配置覆盖）</summary>
    public static string ToLabel(string rowKey) => rowKey switch
    {
        ExecutePlanPlanUnpurchased => RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan) + PlanUnpurchasedSuffix,
        ExecutePlanPlanOrderedPending => RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan) + PlanOrderedPendingSuffix,
        ExecutePlanPlanArrivedPendingOut => RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan) + PlanArrivedPendingOutSuffix,
        ExecutePlanPlanOutSelfUnopened => RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan) + PlanOutSelfUnopenedSuffix,
        ExecutePlanUnplanned => RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan) + UnplannedSuffix,
        ExecutePlanFinishUnpurchased => RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan) + FinishUnpurchasedSuffix,
        ExecutePlanFinishOrderedPending => RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan) + FinishOrderedPendingSuffix,
        ExecutePlanFinishArrivedPendingOut => RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan) + FinishArrivedPendingOutSuffix,
        ExecutePlanFinishOutSelfUnopened => RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan) + FinishOutSelfUnopenedSuffix,
        _ => RemarkLabel(rowKey),
    };

    /// <summary>备注明文（<c>DictValueDisplayHelper</c> 出口，与既有 MatrixRowLabels 同源）</summary>
    public static string RemarkLabel(string remarkKey)
        => DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, remarkKey) ?? remarkKey;
}
