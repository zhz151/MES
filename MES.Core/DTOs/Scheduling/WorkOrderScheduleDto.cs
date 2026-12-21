using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.Scheduling;

/// <summary>
/// 工单排程 DTO
/// </summary>
public class WorkOrderScheduleDto
{
    public int Id { get; set; }
    public int WorkOrderId { get; set; }

    // ========== G1: 工单基础数据 ==========
    public string WorkOrderNo { get; set; } = null!;
    public string Salesman { get; set; } = null!;

    /// <summary>客户简称（从 SalesOrder.CustomerShortName 快照）</summary>
    public string CustomerShortName { get; set; } = null!;
    public DateTime SignDate { get; set; }
    public DateTime DeliveryDate { get; set; }
    public bool DelayPenalty { get; set; }
    public SettlementMethod SettlementMethod { get; set; }
    public string SalesOrderNo { get; set; } = null!;
    public string MaterialName { get; set; } = null!;
    public DeliveryState DeliveryState { get; set; }
    public string PlantGrade { get; set; } = null!;
    public string Specification { get; set; } = null!;
    public LengthStatus LengthStatus { get; set; }
    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }
    public int TotalItemCount { get; set; }
    public int TotalQuantity { get; set; }
    public decimal TotalMeters { get; set; }
    public decimal TotalWeight { get; set; }

    // ========== G7: 有效流转 ==========
    public decimal FlowOutputRatio { get; set; }
    public int FlowStatus { get; set; }
    public int FlowTotalBatchCount { get; set; }
    public int FlowIncompleteBatchCount { get; set; }
    public int FlowMaxRemainingWorkDays { get; set; }

    // ========== G12: 实时关注 ==========
    public int ScheduleStage { get; set; }
    public int? TotalRemainingWorkDays { get; set; }
    public int? CapacityWorkDays { get; set; }
    public string? UrgencyLevel { get; set; }
    public DateTime? EstimatedProcessCompletionDate { get; set; }
    public int? DaysDiffFromDelivery { get; set; }
    public string? RawMaterialLockRemark { get; set; }

    // ========== G13: 工单需求调整 ==========
    public bool IsUrging { get; set; }
    public bool IsBatchDelivery { get; set; }
    public bool IsPaused { get; set; }
    public string? AdjustmentRemark { get; set; }

    // ========== G18: 在产节点待量（16 个生产模式，属性名 = 生产模式英文 Key，与工单执行页一致） ==========
    public decimal? RoughTubeProcessing { get; set; }
    public decimal? InProcessRepair { get; set; }
    public decimal? ColdRoll110 { get; set; }
    public decimal? ColdRoll90 { get; set; }
    public decimal? ColdRoll60 { get; set; }
    public decimal? ColdRoll50 { get; set; }
    public decimal? ColdRoll30 { get; set; }
    public decimal? ColdRoll20 { get; set; }
    public decimal? LD50 { get; set; }
    public decimal? ThreeRollColdRoll { get; set; }
    public decimal? LD15 { get; set; }
    public decimal? ColdDraw { get; set; }
    public decimal? AdditionalFinalInspection { get; set; }
    public decimal? PipeBending { get; set; }
    public decimal? PipeCorrugating { get; set; }
    public decimal? PipeFinning { get; set; }

    /// <summary>现生产模式（英文 Key）</summary>
    public string? CurrentProcess { get; set; }

    /// <summary>后生产模式（英文 Key）</summary>
    public string? NextProcess { get; set; }

    /// <summary>关注生产模式</summary>
    public string? ProductionAttentionProcess { get; set; }

    /// <summary>生产流转性</summary>
    public string? ProductionFlowProperty { get; set; }

    /// <summary>最大剩余工量（天）：此工单号下所有批次中 RemainingWorkDays 的最大值</summary>
    public int? MaxBatchRemainingWorkDays { get; set; }

    // ========== G15: 工单计划（工单状态只读 = 系统值 4 档映射；其余 3 项为薄表覆盖值，null = 未设置）==========
    /// <summary>工单状态（只读，恒为系统值映射后的 4 档）</summary>
    public int? PlanScheduleStage { get; set; }

    /// <summary>紧急性覆盖</summary>
    public string? PlanUrgencyLevel { get; set; }

    /// <summary>生产关注生产模式覆盖</summary>
    public string? PlanProductionAttentionProcess { get; set; }

    /// <summary>生产流转性覆盖</summary>
    public string? PlanProductionFlowProperty { get; set; }

    // ========== 实时一致性 ==========
    /// <summary>
    /// 实时一致性（由 Service 在查询后设置，两值；工单状态不参与判定）：
    /// - "一致"：紧急性/生产关注/流转性 3 项均与系统值一致
    /// - "进度调整"：3 项中任一与系统值不同
    /// </summary>
    public string? ConsistencyStatus { get; set; }

    // ========== 显示文本 ==========
    public string DelayPenaltyText => DelayPenalty ? "是" : "否";
    public string ScheduleStageText => IntStatusDisplayHelper.GetScheduleStageText(ScheduleStage);
    public string UrgingText => IsUrging ? "是" : "否";
}
