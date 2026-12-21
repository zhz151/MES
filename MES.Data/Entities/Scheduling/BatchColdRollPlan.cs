namespace MES.Data.Entities.Scheduling;

/// <summary>
/// 批次关联冷轧排程薄表（G11「关联冷轧排程」快照） —
/// 与 BatchPlanSchedule（G13 生产计划）、WorkOrderPlan（G4 工单计划）统一为三张批次/工单级薄表。
/// 由计划安排（PlanCore）按实时计算口径同批 upsert；列表读取优先取本表快照，无行实时算兜底。
/// </summary>
public class BatchColdRollPlan : BaseEntity
{
    /// <summary>批次ID（唯一，一个批次一条记录）</summary>
    public int BatchId { get; set; }

    /// <summary>流转（G11 关联冷轧排程口径）</summary>
    public bool IsFlow { get; set; }

    /// <summary>排程档位（1=优先急 2=顺位急 3=待料急 4=顺 5=带 6=略）</summary>
    public int ScheduleTier { get; set; }

    /// <summary>目标生产模式（由目标序反套）</summary>
    public string? TargetProcessType { get; set; }

    /// <summary>目标工段（由目标序反套）</summary>
    public string? TargetSection { get; set; }

    /// <summary>执行规格（由目标序反套）</summary>
    public string? TargetExecSpec { get; set; }

    /// <summary>目标序（半档：完工目标=完工→N，=生产中→N-0.5）</summary>
    public decimal? TargetSequence { get; set; }

    /// <summary>完工目标：true=完工目标 / false=生产中目标 / null=不流转</summary>
    public bool? CompletionGoal { get; set; }

    /// <summary>外径跨度（坯料外径-轧制外径）</summary>
    public string? OuterDiameterSpan { get; set; }
}
