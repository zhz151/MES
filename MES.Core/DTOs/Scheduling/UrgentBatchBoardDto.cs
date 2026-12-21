namespace MES.Core.DTOs.Scheduling;

/// <summary>
/// 急批跟踪看板行 DTO —— 生产执行计划中「抢单=是」且未完成的批次（按全局工段序号排序）。
/// 字段对应看板 15 列：G1 批次基础信息 / G3 状态跟踪 / G13 生产计划 / G12 执行反馈。
/// </summary>
public class UrgentBatchBoardDto
{
    // ===== G1：批次基础信息 =====
    public string ProductionBatchNo { get; set; } = string.Empty;
    public string WorkOrderNo { get; set; } = string.Empty;

    // ===== G3：状态跟踪 =====
    public DateTime? CurrentExecDate { get; set; }
    public string? CurrentGroupName { get; set; }
    public string? CurrentSpec { get; set; }
    public string? CurrentSectionName { get; set; }
    public bool? CurrentSectionCompleted { get; set; }
    public string? CurrentOutsource { get; set; }
    public string? CurrentEquipmentName { get; set; }
    public string? NextSectionName { get; set; }

    // ===== G13：生产计划 =====
    public string? PlanFlowCRType { get; set; }
    public string? PlanFlowSection { get; set; }
    public bool? PlanCompletionGoal { get; set; }

    // ===== G12：执行反馈 =====
    /// <summary>序位差（目标序 − 执行序，与列表页 G12 同源）</summary>
    public decimal? SequenceDiff { get; set; }
    /// <summary>延迟时间基准（4 表相关记录最大时间；无记录为 null）</summary>
    public DateTime? LastRecordTime { get; set; }
}
