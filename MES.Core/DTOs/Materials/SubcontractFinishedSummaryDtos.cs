namespace MES.Core.DTOs.Materials;

/// <summary>
/// 委外制成品未完成 行（委外单位）。
/// 未完成量 = Max(0, 实发重量 - 已回收重量)（在外未回），仅统计未完成单据。
/// </summary>
public class SubcontractFinishedInProgressRowDto
{
    /// <summary>委外单位（"合计"为合计行，空单位归一为「未填写单位」）</summary>
    public string SupplierName { get; set; } = null!;

    /// <summary>工单紧急性 Key → 在外未回量(kg)。键 = UrgencyLevelKeys 六档之一；空字符串 = 未分级。各键之和 = TotalWeight</summary>
    public Dictionary<string, decimal> UrgencyCells { get; set; } = new();

    /// <summary>合计列（该单位在外未回量 kg）</summary>
    public decimal TotalWeight { get; set; }
}

/// <summary>
/// 委外制成品未完成 结果（二维：委外单位×工单紧急性 + 合计行）
/// </summary>
public class SubcontractFinishedInProgressResultDto
{
    /// <summary>紧急性动态列：固定六档，仅当存在未分级在外未回量时末尾追加空字符串（前端显示「未分级」）</summary>
    public List<string> UrgencyLevels { get; set; } = new();

    /// <summary>行（含末行"合计"）</summary>
    public List<SubcontractFinishedInProgressRowDto> Rows { get; set; } = new();
}

/// <summary>
/// 委外制成品月度 单月值（发/回）
/// </summary>
public class SubcontractFinishedMonthlyValueDto
{
    /// <summary>发(kg) = 该月真实出库重量（OutboundRecord.OutboundDate 分月）</summary>
    public decimal SendWeight { get; set; }

    /// <summary>回(kg) = 该月真实入库重量（InventoryBatch.InboundDate 分月）</summary>
    public decimal RecoverWeight { get; set; }
}

/// <summary>
/// 委外制成品月度 行（委外单位）
/// </summary>
public class SubcontractFinishedMonthlyRowDto
{
    /// <summary>委外单位（"合计"为合计行）</summary>
    public string SupplierName { get; set; } = null!;

    /// <summary>1月~12月（下标 0-11 对应 MonthLabels）</summary>
    public List<SubcontractFinishedMonthlyValueDto> Months { get; set; } = new();

    /// <summary>合计列（12 个月发/回各自求和）</summary>
    public SubcontractFinishedMonthlyValueDto Total { get; set; } = new();

    /// <summary>在外未回(kg) = 未完成单据的 Max(0, 实发 - 已回收)，不分月份</summary>
    public decimal NowInProgress { get; set; }
}

/// <summary>
/// 委外制成品月度 结果
/// </summary>
public class SubcontractFinishedMonthlyResultDto
{
    /// <summary>月份标签（yyyy-MM，1月~12月）</summary>
    public List<string> MonthLabels { get; set; } = new();

    /// <summary>行（含末行"合计"）</summary>
    public List<SubcontractFinishedMonthlyRowDto> Rows { get; set; } = new();
}
