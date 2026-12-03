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

    // ========== G15: 工单计划薄表覆盖值（null = 使用系统值）==========
    /// <summary>工单状态覆盖</summary>
    public int? PlanScheduleStage { get; set; }

    /// <summary>紧急性覆盖</summary>
    public string? PlanUrgencyLevel { get; set; }

    /// <summary>生产关注生产模式覆盖</summary>
    public string? PlanProductionAttentionProcess { get; set; }

    /// <summary>生产流转性覆盖</summary>
    public string? PlanProductionFlowProperty { get; set; }

    // ========== 实时一致性 ==========
    /// <summary>
    /// 实时一致性（由 Service 在查询后设置）：
    /// - "一致"：4 个 Plan 字段均匹配系统值
    /// - "进度调整"：仅 ProductionAttentionProcess 不一致（人为调进度，合理）
    /// - "错误"：工单状态/紧急性/流转性 任一不一致（计划值异常，需核查修正）
    /// </summary>
    public string? ConsistencyStatus { get; set; }

    // ========== 显示文本 ==========
    public string DelayPenaltyText => DelayPenalty ? "是" : "否";
    public string ScheduleStageText => IntStatusDisplayHelper.GetScheduleStageText(ScheduleStage);
    public string UrgingText => IsUrging ? "是" : "否";
}
