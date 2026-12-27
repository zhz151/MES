namespace MES.Core.Models;

/// <summary>
/// 流转判定「虚拟补账」结果（一次性维护端点返回）。
/// 针对流转判定规则2（跳生产模式）与规则3（变形类无主工段）自动补插内部生产记录
/// （Remark="虚拟补账"，不补工段委外；规则1 日期错位不处理，由人工调整记录日期）。
/// </summary>
public class FlowJudgmentBackfillResult
{
    /// <summary>是否预演（true=只返回候选不写库）</summary>
    public bool DryRun { get; set; }

    /// <summary>实际写入的生产记录数（预演时为 0）</summary>
    public int InsertedCount { get; set; }

    /// <summary>补账明细候选（预演与执行均为本次推导出的全部候选）</summary>
    public List<FlowJudgmentBackfillItem> Items { get; set; } = new();

    /// <summary>跳过/告警说明（无法自动补账的批次）</summary>
    public List<string> Warnings { get; set; } = new();
}

/// <summary>单条虚拟补账候选</summary>
public class FlowJudgmentBackfillItem
{
    /// <summary>批次 Id</summary>
    public int ProductionBatchId { get; set; }

    /// <summary>生产批号</summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>生产模式 Id</summary>
    public int ProcessGroupId { get; set; }

    /// <summary>生产模式序号（批次内第 N 道）</summary>
    public int ModeSequence { get; set; }

    /// <summary>生产模式显示名</summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>补账原因类型：缺生产模式 / 缺主工段</summary>
    public string ReasonType { get; set; } = null!;

    /// <summary>补账工段 Key（落库值）</summary>
    public string SectionName { get; set; } = null!;

    /// <summary>补账工段显示名</summary>
    public string SectionNameDisplay { get; set; } = null!;

    /// <summary>工段序号（生产模式内序号）</summary>
    public int SequenceNumber { get; set; }

    /// <summary>执行日期（当天 00:00）</summary>
    public DateTime ExecDate { get; set; }

    /// <summary>补账支数（= 批次有效投料支数 ?? 领料支数）</summary>
    public int? Quantity { get; set; }

    /// <summary>补账重量（= 批次有效投料重量 ?? 领料重量）</summary>
    public decimal? Weight { get; set; }
}
