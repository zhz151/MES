namespace MES.Data.Entities.Scheduling;

/// <summary>
/// 批次计划薄表 — 计划员手工编辑
/// 用于记录批次的流转计划、目标序、执行序、抢单标记和备注
/// </summary>
public class BatchPlanSchedule : BaseEntity
{
    /// <summary>批次ID（唯一，一个批次一条记录）</summary>
    public int BatchId { get; set; }

    /// <summary>暂停（控制开关）：=是 时读时覆盖为"非流转"（流转/等级/流转位等字段按非流转显示），DB 保留原流转数据，切回"否"自动恢复</summary>
    public bool IsPaused { get; set; }

    /// <summary>流转</summary>
    public bool IsFlow { get; set; }

    /// <summary>等级（V5.28 五档：1=优先急 2=顺位急 3=待料急 4=一般 5=略，由冷轧排程/工单计划重算生成，特急A/B 手工档已删除）</summary>
    public int FlowLevel { get; set; }

    /// <summary>工段（由目标序反套，2026-12-03 整组统一；原「流转目标」列已退役）</summary>
    public string? FlowSection { get; set; }

    /// <summary>目标生产模式（由目标序反套；列名保留 FlowCRType，原展示名「冷轧类型」已退役）</summary>
    public string? FlowCRType { get; set; }

    /// <summary>外径跨度（持久化，可手动优化）</summary>
    public string? PlanOuterDiameterSpan { get; set; }

    /// <summary>执行规格</summary>
    public string? FlowExecSpec { get; set; }

    /// <summary>目标序（计划安排的快照值；半档：完工目标=完工→N，=生产中→N-0.5）</summary>
    public decimal? TargetSequence { get; set; }

    /// <summary>执行序（计划安排的快照值；半档：工段完工=是→N，=否→N-0.5）</summary>
    public decimal? ExecutionSequence { get; set; }

    /// <summary>完工目标（计划快照，2026-12-03 新增）：true=完工目标 / false=生产中目标 / null=不流转（与批次「工段完工」同型 bool?）</summary>
    public bool? CompletionGoal { get; set; }

    /// <summary>抢单</summary>
    public bool IsGrabOrder { get; set; }

    /// <summary>计划备注</summary>
    public string? PlanRemark { get; set; }

    /// <summary>手工调整标记：5 个手工字段（目标道次/目标工段/完工目标/暂停/抢单）与系统自动值比对得出；
    /// 「进度调整保留计划」据此保留手工调整行；备注不计入</summary>
    public bool IsManualAdjusted { get; set; }
}
