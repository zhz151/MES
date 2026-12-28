namespace MES.Core.DTOs.Scheduling;

/// <summary>
/// 产检负荷总览 DTO — 生产执行计划页顶部「产检负荷总览」卡片。
/// 行 = 生产模式配置表（ProcessDefinitions 启用项，按 DisplayOrder）；成检（附加成检）自然作为一行。
/// </summary>
public class ProductionInspectionLoadDto
{
    public List<InspectionLoadRowDto> Rows { get; set; } = new();
    public DateTime GeneratedTime { get; set; }
}

public class InspectionLoadRowDto
{
    /// <summary>行号（隐藏零行后重排）</summary>
    public int RowNo { get; set; }

    /// <summary>生产模式稳定 Key（ProcessKeys）</summary>
    public string ModeKey { get; set; } = null!;

    /// <summary>生产模式显示名</summary>
    public string ModeName { get; set; } = null!;

    /// <summary>当前快照批次数（当前实际执行该生产模式的未完成批次）</summary>
    public int CurrentBatchCount { get; set; }

    /// <summary>当前快照重量(kg)</summary>
    public decimal CurrentWeightKg { get; set; }

    /// <summary>当前快照命中生产批号（供卡片点击下钻列表；与 CurrentBatchCount 同口径，仅重量>0 的批次）</summary>
    public List<string> CurrentBatchNos { get; set; } = new();

    /// <summary>
    /// 紧急性分档（键 = UrgencyLevelKeys 六值，值 = 该档批次数/重量）。
    /// 按工单号回查 WorkOrderExecutionSummary.UrgencyLevel；无工单/无紧急性值的批次不进六档分档，另计入 NoUrgencyCount/NoUrgencyWeightKg（同时计入 CurrentBatchCount/CurrentWeightKg）。
    /// </summary>
    public Dictionary<string, InspectionLoadUrgencyCellDto> UrgencyCells { get; set; } = new();

    /// <summary>无紧急性批次数：工单未设置紧急性，或无对应工单（如「非工单」）</summary>
    public int NoUrgencyCount { get; set; }

    /// <summary>无紧急性重量(kg)</summary>
    public decimal NoUrgencyWeightKg { get; set; }

    /// <summary>无紧急性命中生产批号（供卡片点击下钻列表）</summary>
    public List<string> NoUrgencyBatchNos { get; set; } = new();

    /// <summary>主工段待在产批次数：批次「下一待执行工段」正好是该生产模式的主工段（含主工段之前工段待产、上一模式完成后进入下一模式首工段=主工段的情形）</summary>
    public int MainSectionPendingCount { get; set; }

    /// <summary>主工段待在产(kg)</summary>
    public decimal MainSectionPendingKg { get; set; }

    /// <summary>主工段待在产命中生产批号（供卡片点击下钻列表）</summary>
    public List<string> MainSectionPendingBatchNos { get; set; } = new();

    /// <summary>累加待在产批次数：流水线中该生产模式主工段尚未完成的批次（含尚未到达该模式的批次）</summary>
    public int CumulativePendingCount { get; set; }

    /// <summary>累加待在产(kg)</summary>
    public decimal CumulativePendingKg { get; set; }

    /// <summary>累加待在产命中生产批号（供卡片点击下钻列表）</summary>
    public List<string> CumulativePendingBatchNos { get; set; } = new();

    /// <summary>
    /// 预产天数 = ceil(累加待在产kg ÷ (日产×1000))。
    /// 50↔60、20↔30 按合并产能池计算，两行同值；无日产配置（0）时为 0。
    /// </summary>
    public int EstDays { get; set; }
}

/// <summary>紧急性分档单元格（批次数 + 重量）</summary>
public class InspectionLoadUrgencyCellDto
{
    public int Count { get; set; }
    public decimal WeightKg { get; set; }
    /// <summary>该档命中生产批号（供卡片点击下钻列表）</summary>
    public List<string> BatchNos { get; set; } = new();
}
