using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.WorkOrder;

/// <summary>
/// 定尺工单定尺数据（联通视图，列表模式）
/// 每行 = 一个定尺工单的一个长度（工单号 + 长度 + 需求支数）
/// 「成品定尺」「成品表检数据」「成品入库」为「工单号 + 长度」级；
/// 「定尺工单盈亏预算」「工单批次定尺」为「工单号」级（同一工单的多个长度行数值一致）
/// </summary>
public class FixedLengthWorkOrderListDto
{
    // ===== G1 基础数据 =====
    public string WorkOrderNo { get; set; } = null!;

    /// <summary>定尺长度(mm)</summary>
    public decimal Length { get; set; }

    /// <summary>需求支数（该工单该长度计划支数）</summary>
    public int PlannedQuantity { get; set; }

    public string Salesman { get; set; } = null!;
    public string CustomerShortName { get; set; } = null!;
    public DateTime SignDate { get; set; }
    public DateTime DeliveryDate { get; set; }
    public string SalesOrderNo { get; set; } = null!;

    /// <summary>交货状态（读模型存字符串，投影时转为枚举）</summary>
    public DeliveryState DeliveryState { get; set; }
    public string DeliveryStateDisplay => EnumHelper.GetDisplayName(DeliveryState);

    /// <summary>交态附录（自源 WorkOrder 回查，源订单项次合并字段）</summary>
    public string? DeliveryStateAppendix { get; set; }

    /// <summary>标准牌号（自源 WorkOrder 回查，源订单项次合并字段）</summary>
    public string? StandardGrade { get; set; }

    public string PlantGrade { get; set; } = null!;
    public string Specification { get; set; } = null!;

    /// <summary>壁厚类型（自源 WorkOrder 回查，由壁厚上下偏差自动推导）</summary>
    public WallThicknessType WallThicknessType { get; set; }

    // ===== G2 实时关注（工单级） =====
    /// <summary>订单阶段（null=未排, 0=暂停 1=完成 2=原锁 3=在产 4=成检）</summary>
    public int? OrderScheduleStage { get; set; }

    /// <summary>订单阶段中文显示（未排/暂停/完成/原锁/在产/成检）</summary>
    public string OrderScheduleStageText => IntStatusDisplayHelper.GetOrderScheduleStageText(OrderScheduleStage);

    /// <summary>订单工单分布（如「2锁3产1检」，零值省略，无工单 → "-"）</summary>
    public string? OrderWorkOrderDistribution { get; set; }

    /// <summary>计划状态（0=工单暂停 1=工单完成 2=原料锁定 3=生产执行 4=成品检验）</summary>
    public int ScheduleStage { get; set; }

    /// <summary>执行阶段文本</summary>
    public string ScheduleStageText => IntStatusDisplayHelper.GetScheduleStageText(ScheduleStage);

    /// <summary>紧急性（A+急/A急/B顺/C缓/D缓）</summary>
    public string? UrgencyLevel { get; set; }

    // ===== G3 定尺工单盈亏预算（工单级） =====
    /// <summary>工单需求总支（该工单下所有定尺行需求支数之和）</summary>
    public int TotalRequirement { get; set; }

    /// <summary>工单实时成品支（该工单全部批次 RealtimeTheoreticalOutputQty 汇总）</summary>
    public int RealtimeOutputQty { get; set; }

    /// <summary>工单实时预损支（该工单全部批次 RealtimePreLossOutputQty 汇总）</summary>
    public int RealtimePreLossQty { get; set; }

    /// <summary>预算盈亏支数 = 工单实时成品支 − 工单实时预损支 − 工单需求总支</summary>
    public int BudgetSurplus => RealtimeOutputQty - RealtimePreLossQty - TotalRequirement;

    /// <summary>
    /// 预算盈亏状态：执行阶段=工单暂停/工单完成/原料锁定 → 略；否则 盈亏支数&lt;0 → 缺少，≥0 → 合理
    /// </summary>
    public string BudgetSurplusStatus => ScheduleStage is 0 or 1 or 2
        ? "略"
        : BudgetSurplus < 0 ? "缺少" : "合理";

    // ===== G4 工单批次定尺（工单级） =====
    /// <summary>待定尺批数（定尺需求=是 且 定尺执行≠是）</summary>
    public int PendingCutBatchCount { get; set; }

    /// <summary>待定尺批成支（待定尺批次「投料成品支 − 过程检次成支」汇总）</summary>
    public int PendingCutBatchQty { get; set; }

    /// <summary>已定尺批数（定尺需求=是 且 定尺执行=是）</summary>
    public int CutBatchCount { get; set; }

    /// <summary>已定尺批理论成支（已定尺批次「投料成品支 − 过程检次成支」汇总）</summary>
    public int CutBatchTheoreticalQty { get; set; }

    /// <summary>已定尺批实际成支（已定尺批次「定尺支数」汇总）</summary>
    public int CutBatchActualQty { get; set; }

    /// <summary>实切盈缺 = 已定尺批实际成支 − 已定尺批理论成支（正=多切，负=少切）</summary>
    public int CutBatchSurplus => CutBatchActualQty - CutBatchTheoreticalQty;

    // ===== G5 成品定尺（工单号 + 长度） =====
    /// <summary>切割截止日（该长度定尺明细行最大执行日，排除预成切）</summary>
    public DateTime? CutDeadline { get; set; }

    /// <summary>切后支数（该工单该长度定尺明细行 切后支数之和，排除预成切）</summary>
    public int CutQuantity { get; set; }

    /// <summary>切后盈缺 = 切后支数 − 需求支数（需求支数取基础数据组 PlannedQuantity）</summary>
    public int CutSurplus => CutQuantity - PlannedQuantity;

    // ===== G6 成品表检数据（工单号 + 长度） =====
    /// <summary>成表检截止日（该长度成品表检记录最大检验日）</summary>
    public DateTime? InspectionDeadline { get; set; }

    /// <summary>定尺到料支（该长度成品表检 检验支数之和）</summary>
    public int ArrivedQuantity { get; set; }

    /// <summary>次品支数（该长度成品表检 严重次品支之和）</summary>
    public int DefectQuantity { get; set; }

    /// <summary>合格支数（定尺到料支 − 次品支数）</summary>
    public int QualifiedQuantity => ArrivedQuantity - DefectQuantity;

    /// <summary>合格盈缺（合格支数 − 需求支数）</summary>
    public int QualifiedSurplus => QualifiedQuantity - PlannedQuantity;

    // ===== G7 成品入库 =====
    /// <summary>入库截止日（该工单该长度 匹配物料类型 入库记录最大入库日）</summary>
    public DateTime? InboundDeadline { get; set; }

    /// <summary>入库支数（该工单该长度 匹配物料类型 入库记录入库支数之和）</summary>
    public int InboundQuantity { get; set; }

    /// <summary>入库盈缺支数（入库支数−需求支数）</summary>
    public int InboundSurplus => InboundQuantity - PlannedQuantity;

    /// <summary>
    /// 入库存疑（工单完成 且 入库支数 &lt; 需求支数；或 入库支数−需求支数 &gt; 10支 且 入库/需求 &gt; 105% → 疑问；否则正常）
    /// </summary>
    public string InboundDoubt
    {
        get
        {
            if (ScheduleStage == 0 && InboundQuantity < PlannedQuantity) return "疑问";
            if (PlannedQuantity > 0 && InboundQuantity - PlannedQuantity > 10
                && (decimal)InboundQuantity / PlannedQuantity > 1.05m) return "疑问";
            return "正常";
        }
    }
}
