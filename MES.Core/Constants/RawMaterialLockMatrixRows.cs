using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.Constants;

/// <summary>
/// 「原料需求」矩阵行定义（2026-09-17 用户决策）：
/// 拆行模式下，**完善用料计划**档按「现用料计划」拆三行、**执行用料计划**档按「原料未至」分解拆两行 ——
/// · **完善用料计划**（按「现用料计划」分 未完整（未计划+部分）/ 已计划（满足+超量））：
///   · <see cref="ImprovePlanIncomplete"/> 未完整 —— 原料格取待投料量（<c>CalcPending</c>），成购格恒 0；
///   · <see cref="ImprovePlanPlanned"/> 已计划 —— **单行**：原料格 = 未购量 + 在途量、成购格 = 成品未购量 + 成品在途量；
///   · <see cref="ImprovePlanPartialPurchase"/> 部分采购 —— **仅成购矩阵**的展示位：「未完整」含 未计划 + 部分 两子档，
///     其中只有「部分」子档可能已发生外购，故其成购格与「已计划」行**同口径**（成品未购量 + 成品在途量）；
///     待投料矩阵**不渲染**该行（其格值恒 0）。
/// · **执行用料计划**（按「原料未至」分解）：未购 = 三档「计划 − 已委外/已采购」缺口之和，
///   在途 = Max(0, 原料未至 − 未购量 − 成品在途量)（**已排除外购**）；成购矩阵同键两行。
/// 使用方：报表总览 Tab3「原料需求」+ 工单用料计划总览页（<c>/material-plan-overview</c>）卡片；
/// 原锁计划页（<c>/raw-material-lock</c>）仍用基础 4 行（<see cref="Basic"/>）。
/// ⚠️ 不得改 <see cref="RawMaterialLockRemarkKeys.All"/>：那是原锁备注四值**状态机**常量
///    （<c>IsKey</c>/<c>ToKey</c>/<c>KeySet</c> 与读模型写入均依赖它），矩阵行序只是它的一个消费视角，
///    拆行键属「伪行键」，**不得**进入状态机集合。
/// </summary>
public static class RawMaterialLockMatrixRows
{
    /// <summary>完善用料计划 · 未完整（现用料计划 = 未计划 + 部分）</summary>
    public const string ImprovePlanIncomplete = "ImprovePlan_Incomplete";

    /// <summary>
    /// 完善用料计划 · 已计划（现用料计划 = 满足 + 超量）—— **单行，取值 = 两量之和**：
    /// 待投料格 = 未购量 + 在途量；成购格 = 成品未购量 + 成品在途量（与执行档两行**同源同门控**）。
    /// </summary>
    public const string ImprovePlanPlanned = "ImprovePlan_Planned";

    /// <summary>
    /// 完善用料计划 · 部分采购（现用料计划 = **部分**）—— **仅成购矩阵**的展示位。
    /// 「未完整」= 未计划 + 部分，其中未计划档无任何采购（成购格恒 0），只有**部分**子档已发生部分外购，
    /// 故其成购格 = 成品未购量 + 成品在途量（与「已计划」行同口径）；待投料矩阵不渲染该行。
    /// </summary>
    public const string ImprovePlanPartialPurchase = "ImprovePlan_PartialPurchase";

    /// <summary>
    /// 执行用料计划 · 未购 —— 待投料格取该工单「未购量 &gt; 0」（三档「计划 − 已委外/已采购」缺口之和，逐档 3% 或 200kg 门槛）；
    /// 成购矩阵同键行的格取「成品未购量 &gt; 0」（成品计划 − 成品已采购，同门控）。
    /// </summary>
    public const string ExecutePlanUnpurchased = "ExecutePlan_Unpurchased";

    /// <summary>
    /// 执行用料计划 · 在途 —— 待投料格取该工单「在途量 &gt; 0」（Max(0, 原料未至 − 未购量 − 成品在途量)，**已排除外购**）；
    /// 成购矩阵同键行的格取「成品在途量 &gt; 0」（成品已采购 − 成品已到货）。
    /// </summary>
    public const string ExecutePlanInTransit = "ExecutePlan_InTransit";

    /// <summary>拆行标签后缀（拼在备注中文之后）</summary>
    public const string IncompleteSuffix = "·未完整";
    public const string PlannedSuffix = "·已计划";
    public const string PartialPurchaseSuffix = "·部分采购";
    public const string UnpurchasedSuffix = "·未购";
    public const string InTransitSuffix = "·在途";

    /// <summary>基础 4 行（行键 = 原锁备注 Key，行序 = <see cref="RawMaterialLockRemarkKeys.All"/>）</summary>
    public static readonly string[] Basic = RawMaterialLockRemarkKeys.All;

    /// <summary>
    /// 拆行模式**全行集 7 行**（= <c>GetPendingSummaryAsync</c> 的矩阵 DTO 行序），行序：
    /// 完善·未完整 → 完善·已计划 → 完善·部分采购 → 执行·未购 → 执行·在途 → 质量补料 → 生产返整补足。
    /// ⚠️ 两个矩阵各自按行键**子集**渲染：待投料 = <see cref="PendingRows"/>（6 行，无「部分采购」）、
    ///    成购 = <see cref="PurchaseRows"/>（4 行）；行号一律由前端按行键 <c>IndexOf</c> 求出，**不得硬编码下标**。
    /// </summary>
    public static readonly string[] SplitRows =
    [
        ImprovePlanIncomplete,
        ImprovePlanPlanned,
        ImprovePlanPartialPurchase,
        ExecutePlanUnpurchased,
        ExecutePlanInTransit,
        RawMaterialLockRemarkKeys.QualityReplenish,
        RawMaterialLockRemarkKeys.ExecuteRework,
    ];

    /// <summary>
    /// 待投料矩阵渲染行（6 行 = <see cref="SplitRows"/> 去掉「部分采购」——该行只表达外购成品，待投料格恒 0）。
    /// </summary>
    public static readonly string[] PendingRows =
    [
        ImprovePlanIncomplete,
        ImprovePlanPlanned,
        ExecutePlanUnpurchased,
        ExecutePlanInTransit,
        RawMaterialLockRemarkKeys.QualityReplenish,
        RawMaterialLockRemarkKeys.ExecuteRework,
    ];

    /// <summary>
    /// 成购（外购成品）矩阵渲染行（4 行），行序由用户指定：「部分采购」居首（完善档已发生的外购先展示），
    /// 其后 已计划 → 执行·未购 → 执行·在途（后两行与待投料矩阵同键）。
    /// </summary>
    public static readonly string[] PurchaseRows =
    [
        ImprovePlanPartialPurchase,
        ImprovePlanPlanned,
        ExecutePlanUnpurchased,
        ExecutePlanInTransit,
    ];

    /// <summary>矩阵行序（split = true 取 7 行拆行版，否则基础 4 行）</summary>
    public static string[] Sequence(bool split) => split ? SplitRows : Basic;

    /// <summary>行键 → 归属原锁备注 Key（拆行伪键回落到所属档位备注 Key）</summary>
    public static string ToRemarkKey(string rowKey) => rowKey switch
    {
        ImprovePlanIncomplete or ImprovePlanPlanned or ImprovePlanPartialPurchase
            => RawMaterialLockRemarkKeys.ImprovePlan,
        ExecutePlanUnpurchased or ExecutePlanInTransit => RawMaterialLockRemarkKeys.ExecutePlan,
        _ => rowKey,
    };

    /// <summary>
    /// 行键 → 「现用料计划」限定档（null = 不限，即该行全部工单）。
    /// ⚠️ 基础行键 <see cref="RawMaterialLockRemarkKeys.ImprovePlan"/> 也返回「未计划 + 部分」——保持拆行前的下钻行为
    ///    （完善用料计划的柜务语义 = 去补编计划，故只列计划未编好的工单）。
    /// ⚠️ 已计划行返回「满足 + 超量」而**不是**「不过滤」：拆行后三行工单集必须互斥且并集 = 该档全量。
    /// ⚠️「部分采购」行返回 <see cref="MaterialPlanStatus.Partial"/> 单档（它是「未完整」的子档之一）；
    ///    执行档拆行伪键（未购 / 在途）返回 null：该两行含义已从「待投料量」变为「原料未至分解」，
    ///    不再适用「现用料计划」过滤（与执行档基础行键 <see cref="RawMaterialLockRemarkKeys.ExecutePlan"/> 同口径）。
    /// </summary>
    public static MaterialPlanStatus[]? ToPlanStatuses(string rowKey) => rowKey switch
    {
        ImprovePlanIncomplete or RawMaterialLockRemarkKeys.ImprovePlan =>
            [MaterialPlanStatus.NotPlanned, MaterialPlanStatus.Partial],
        ImprovePlanPlanned => [MaterialPlanStatus.Satisfied, MaterialPlanStatus.Excess],
        ImprovePlanPartialPurchase => [MaterialPlanStatus.Partial],
        _ => null,
    };

    /// <summary>行标签（备注中文走显示字典，可被配置覆盖）</summary>
    public static string ToLabel(string rowKey) => rowKey switch
    {
        ImprovePlanIncomplete => RemarkLabel(RawMaterialLockRemarkKeys.ImprovePlan) + IncompleteSuffix,
        ImprovePlanPlanned => RemarkLabel(RawMaterialLockRemarkKeys.ImprovePlan) + PlannedSuffix,
        ImprovePlanPartialPurchase =>
            RemarkLabel(RawMaterialLockRemarkKeys.ImprovePlan) + PartialPurchaseSuffix,
        ExecutePlanUnpurchased => RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan) + UnpurchasedSuffix,
        ExecutePlanInTransit => RemarkLabel(RawMaterialLockRemarkKeys.ExecutePlan) + InTransitSuffix,
        _ => RemarkLabel(rowKey),
    };

    /// <summary>备注明文（<c>DictValueDisplayHelper</c> 出口，与既有 MatrixRowLabels 同源）</summary>
    public static string RemarkLabel(string remarkKey)
        => DictValueDisplayHelper.GetText(DictValueDefaults.RawMaterialLockRemarkKey, remarkKey) ?? remarkKey;

    /// <summary>
    /// 工单 → 矩阵行键（**只承担 1:1 映射的行**）。拆行模式下完善档工单（未计划 / 部分）落
    /// <see cref="ImprovePlanIncomplete"/>（缺读模型行的工单按「未计划」落此行，与下钻端点缺省口径一致）。
    /// 非原锁备注（未知值）返回 null。
    /// ⚠️ 按量分流的行（完善档「已计划」「部分采购」+ 执行档两行）由服务层按量分流（同一工单可落多行），**不走本方法**；
    ///    「部分采购」行只在**成购**侧按量累加，其待投料侧仍落在 <see cref="ImprovePlanIncomplete"/>。
    /// </summary>
    public static string? ResolveRowKey(string? rawMaterialLockRemark, bool splitRows)
    {
        var remarkKey = RawMaterialLockRemarkKeys.ToKey(rawMaterialLockRemark);
        if (remarkKey == null) return null;
        if (!splitRows || remarkKey != RawMaterialLockRemarkKeys.ImprovePlan) return remarkKey;
        return ImprovePlanIncomplete;
    }
}
