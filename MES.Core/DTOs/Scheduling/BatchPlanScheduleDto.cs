namespace MES.Core.DTOs.Scheduling;

/// <summary>
/// 批次计划薄表 DTO — 对应 BatchPlanSchedule 实体
/// </summary>
public class BatchPlanScheduleDto
{
    public int Id { get; set; }
    public int BatchId { get; set; }
    /// <summary>暂停（控制开关）：=是 时读时覆盖为非流转（保存时保留原流转字段），切回"否"自动恢复</summary>
    public bool IsPaused { get; set; }
    public bool IsFlow { get; set; }
    /// <summary>等级（1=优先急 2=顺位急 3=待料急 4=一般 5=略）</summary>
    public int FlowLevel { get; set; }
    /// <summary>工段（由目标序反套）</summary>
    public string? FlowSection { get; set; }
    /// <summary>目标生产模式（由目标序反套；列名沿用 FlowCRType）</summary>
    public string? FlowCRType { get; set; }
    public string? PlanOuterDiameterSpan { get; set; }
    public string? FlowExecSpec { get; set; }
    public decimal? TargetSequence { get; set; }
    public decimal? ExecutionSequence { get; set; }
    /// <summary>完工目标：true=完工 / false=生产中 / null=不流转</summary>
    public bool? CompletionGoal { get; set; }
    public bool IsGrabOrder { get; set; }
    public string? PlanRemark { get; set; }
    /// <summary>手工调整标记</summary>
    public bool IsManualAdjusted { get; set; }
}
