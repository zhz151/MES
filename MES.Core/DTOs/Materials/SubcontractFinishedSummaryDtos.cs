using MES.Core.Enums;

namespace MES.Core.DTOs.Materials;

/// <summary>
/// 委外制成品未完成二维表单元格下钻行（报表总览「物料执行」Tab）—— 一行 = 一张委外制成品单（WZ 单号）。
/// 在外未回量 = Max(0, 实发重量 − 已回收重量)，仅未完成且 &gt; 0 的单据（与格值同源同口径 → 弹窗合计 ≡ 所点格值）。
/// </summary>
public class SubcontractFinishedInProgressOrderDto
{
    /// <summary>委外制成品单号（WZ+yyMMdd+3位流水）</summary>
    public string OrderNo { get; set; } = null!;

    /// <summary>关联工单号（空 → "-"；"非工单" 保留原值）</summary>
    public string WorkOrderNo { get; set; } = "-";

    /// <summary>关联工单所属订单号（按工单号反查 WorkOrder.SalesOrderNo，供进度树取数；无则 null）</summary>
    public string? SalesOrderNo { get; set; }

    /// <summary>委外单位（简称快照，空归一为「未填写单位」）</summary>
    public string SupplierName { get; set; } = "";

    /// <summary>业务员（工单冗余）</summary>
    public string Salesman { get; set; } = "";

    /// <summary>客户简称（工单冗余，可为空）</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>工单执行阶段（工单执行状况读模型 ScheduleStage，无记录 null）</summary>
    public int? ExecutionScheduleStage { get; set; }

    /// <summary>原锁执行备注（工单执行状况读模型 RawMaterialLockRemark Key，无记录 null）</summary>
    public string? ExecutionRawMaterialLockRemark { get; set; }

    /// <summary>工单紧急性 Key（工单执行状况读模型 UrgencyLevel，无记录 null）</summary>
    public string? ExecutionUrgencyLevel { get; set; }

    /// <summary>发出形态（MaterialForm 枚举名）</summary>
    public MaterialForm OutMaterialForm { get; set; }

    /// <summary>发出钢种（工厂牌号）</summary>
    public string? OutPlantGrade { get; set; }

    /// <summary>发出规格</summary>
    public string OutSpecification { get; set; } = "";

    /// <summary>计划发出重量(kg)</summary>
    public decimal OutWeight { get; set; }

    /// <summary>实发重量(kg)（出库记录汇总）</summary>
    public decimal ActualOutWeight { get; set; }

    /// <summary>已回收重量(kg)（入库批汇总）</summary>
    public decimal InWeight { get; set; }

    /// <summary>在外未回量(kg) = Max(0, 实发重量 − 已回收重量)</summary>
    public decimal PendingWeight { get; set; }

    /// <summary>下单日期</summary>
    public DateTime OrderDate { get; set; }

    /// <summary>要求回收日期</summary>
    public DateTime? RequireRecoveryDate { get; set; }
}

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
