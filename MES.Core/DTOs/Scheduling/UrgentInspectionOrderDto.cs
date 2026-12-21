using MES.Core.Helpers;

namespace MES.Core.DTOs.Scheduling;

/// <summary>
/// 产检急单（工单排程页「产检急单」卡片 / 「产检急单看板」共用）。
/// 筛选口径：ScheduleStage ∈ {3 生产执行, 4 成品检验} AND (UrgencyLevel ∈ {A+急, A急} OR IsUrging)。
/// </summary>
public class UrgentInspectionOrderDto
{
    // ========== 工单信息侧（横向 12 字段）==========
    public string WorkOrderNo { get; set; } = string.Empty;
    public string Salesman { get; set; } = string.Empty;
    public string CustomerShortName { get; set; } = string.Empty;
    public DateTime DeliveryDate { get; set; }
    public string PlantGrade { get; set; } = string.Empty;
    public string Specification { get; set; } = string.Empty;
    /// <summary>长度状态枚举名（Fixed / MultiFixed / NonFixed / Range，空为 null）</summary>
    public string? LengthStatus { get; set; }
    public int TotalQuantity { get; set; }
    public decimal TotalWeight { get; set; }
    public int ScheduleStage { get; set; }
    public DateTime? EstimatedProcessCompletionDate { get; set; }

    // ========== 产检执行 + 包装入库（横向）==========
    /// <summary>在产生产模式（仅含有在产批次者）：未产置首 → 配置 DisplayOrder（成检除外）→ 未配置 Key → 成检置末</summary>
    public List<UrgentInspectionModeDto> ProductionModes { get; set; } = new();

    /// <summary>包装入库重量（kg）：该工单成品库方向的成品包装记录 Weight 合计</summary>
    public decimal PackagingWeight { get; set; }

    /// <summary>包装入库日期：该工单成品库方向成品包装记录 PackagingDate 最大值（无记录为 null）</summary>
    public DateTime? PackagingDate { get; set; }

    /// <summary>工单执行阶段显示文本</summary>
    public string ScheduleStageText => IntStatusDisplayHelper.GetScheduleStageText(ScheduleStage);
}

/// <summary>产检急单 · 生产模式在产汇总（批次数 + 投料重量）</summary>
public class UrgentInspectionModeDto
{
    public string ProcessKey { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    /// <summary>未完结批次数</summary>
    public int BatchCount { get; set; }
    /// <summary>在产批次现有效原料重量合计（CurrentValidWeight）</summary>
    public decimal WeightKg { get; set; }
    /// <summary>在产生产批号（按批号升序）</summary>
    public List<string> BatchNos { get; set; } = new();
    /// <summary>最滞后工段的显示名（中文）：同模式多批次取工段工序号最小者；未产/批次无当前工段时为 null</summary>
    public string? CurrentSectionName { get; set; }
    /// <summary>工段完工状态：false=生产中（任一未完工）、true=完工（全部完工）；无工段批次时为 null</summary>
    public bool? CurrentSectionCompleted { get; set; }
    /// <summary>时间点：已产模式 = 最滞后工段批次 CurrentExecDate 最大值（无工段批次兜底为该模式全部批次最大值）；未产 = 批次 UpdatedTime 最大值（本地时间）</summary>
    public DateTime? ExecTime { get; set; }
}
