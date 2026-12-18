using MES.Core.Enums;

namespace MES.Core.DTOs.Materials;

/// <summary>
/// 采购汇总：待购（荒管/成品）单行
/// </summary>
public class PurchasePendingDto
{
    /// <summary>工单号</summary>
    public string WorkOrderNo { get; set; } = null!;

    /// <summary>物料分类（MaterialForm 枚举名）</summary>
    public MaterialForm? MaterialCategory { get; set; }

    /// <summary>厂内钢种（组内多值合并）</summary>
    public string PlantGrade { get; set; } = "";

    /// <summary>规格（组内多值合并）</summary>
    public string Specification { get; set; } = "";

    /// <summary>待购量(kg) = Max(0, 计划总量 - 已采购量)</summary>
    public decimal PendingWeight { get; set; }

    // ========== 订单关联（工单冗余字段；2026-09-17 用户指定：展示位置在「工单关注」列之前） ==========

    /// <summary>业务员（工单冗余）</summary>
    public string Salesman { get; set; } = "";

    /// <summary>最终客户（工单冗余，可为空）</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>关联工单所属订单号（工单冗余，供工单号点击跳订单进度树；无则 null）</summary>
    public string? SalesOrderNo { get; set; }

    // ========== 工单实时关注（按工单号关联工单执行状况读模型，无记录 null） ==========

    /// <summary>工单关注（ScheduleStage：0工单暂停/1工单完成/2原料锁定/3生产执行/4成品检验）</summary>
    public int? ExecutionScheduleStage { get; set; }

    /// <summary>原锁执行备注（RawMaterialLockRemark Key）</summary>
    public string? ExecutionRawMaterialLockRemark { get; set; }

    /// <summary>工单计划性（UrgencyLevel Key）</summary>
    public string? ExecutionUrgencyLevel { get; set; }
}

/// <summary>
/// 采购汇总：在购（荒管/成品）单元格（供应商×厂内钢种）
/// </summary>
public class PurchaseInProgressCellDto
{
    /// <summary>在购总量(kg) = 采购重量 + 退货量 - 已到货量</summary>
    public decimal TotalWeight { get; set; }

    /// <summary>急量(kg) = 计划性 A+急/A急 的在购总量</summary>
    public decimal UrgentWeight { get; set; }
}

/// <summary>
/// 采购汇总：在购（荒管/成品）行（供应商）
/// </summary>
public class PurchaseInProgressRowDto
{
    /// <summary>供应商名称（"合计"为合计行）</summary>
    public string SupplierName { get; set; } = null!;

    /// <summary>厂内钢种 → 单元格值</summary>
    public Dictionary<string, PurchaseInProgressCellDto> Cells { get; set; } = new();

    /// <summary>合计列</summary>
    public PurchaseInProgressCellDto Total { get; set; } = new();

    /// <summary>
    /// 紧急性 Key → 在购量(kg)（2026-12-09 采购订单页「供应商×紧急性」视图用）。
    /// 键 = <see cref="MES.Core.Constants.UrgencyLevelKeys"/> 六档之一；空字符串 = 未分级
    /// （无来源工单，或工单无执行记录）。各键之和 = <see cref="Total"/>.TotalWeight。
    /// </summary>
    public Dictionary<string, decimal> UrgencyCells { get; set; } = new();
}

/// <summary>
/// 采购汇总：在购（荒管/成品）结果
/// </summary>
public class PurchaseInProgressResultDto
{
    /// <summary>厂内钢种动态列（按字典序）</summary>
    public List<string> SteelGrades { get; set; } = new();

    /// <summary>
    /// 紧急性动态列：固定六档（A+急/A急/B顺/C缓/D缓/E停），
    /// 仅当存在未分级在购量时末尾追加空字符串（前端显示「未分级」）。2026-12-09 采购订单页用
    /// </summary>
    public List<string> UrgencyLevels { get; set; } = new();

    /// <summary>行（含末行"合计"）</summary>
    public List<PurchaseInProgressRowDto> Rows { get; set; } = new();
}

/// <summary>
/// 「在购 / 在穿孔」二维汇总表的单元格下钻行（2026-09-17 用户指定）—— 一行 = 一个（工单 × 物料分类）。
/// 三张表共用（报表总览「物料执行」Tab）：荒管在购、成品在购（供应商×厂内钢种）、圆钢在穿孔（委外单位×加工规格）。
/// ⚠️ 弹窗列序（用户指定）：工单号 / 业务员 / 最终客户 / 工单关注 / 原锁执行 / 工单计划性 / 物料分类 / 厂内钢种 / 规格 / 在途量(kg)。
/// </summary>
public class InProgressOrderDto
{
    /// <summary>工单号</summary>
    public string WorkOrderNo { get; set; } = null!;

    /// <summary>业务员（工单冗余）</summary>
    public string Salesman { get; set; } = "";

    /// <summary>最终客户（工单冗余，可为空）</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>物料分类（MaterialForm 枚举名）</summary>
    public MaterialForm? MaterialCategory { get; set; }

    /// <summary>厂内钢种（组内多值合并）</summary>
    public string PlantGrade { get; set; } = "";

    /// <summary>规格（采购=名义规格 / 在穿孔=加工规格；组内多值合并）</summary>
    public string Specification { get; set; } = "";

    /// <summary>
    /// 在途量(kg) —— 与所点单元格**同源同口径**（故弹窗合计 ≡ 格值）：
    /// · 在购 = Σ(采购重量 + 退货量 − 已到货量)（逐单 &gt; 0 才计）；
    /// · 在穿孔 = Σ Max(0, 需求重量 − 净回收)（未完成子项 &gt; 0 才计）。
    /// </summary>
    public decimal InTransitWeight { get; set; }

    // ========== 工单实时关注（按工单号关联工单执行状况读模型，无记录 null → 前端 "-"） ==========

    /// <summary>工单关注（ScheduleStage：0工单暂停/1工单完成/2原料锁定/3生产执行/4成品检验）</summary>
    public int? ExecutionScheduleStage { get; set; }

    /// <summary>原锁执行备注（RawMaterialLockRemark Key）</summary>
    public string? ExecutionRawMaterialLockRemark { get; set; }

    /// <summary>工单计划性（UrgencyLevel Key）</summary>
    public string? ExecutionUrgencyLevel { get; set; }

    /// <summary>关联工单所属订单号（按工单号反查 WorkOrder.SalesOrderNo，供进度树取数；无则 null）</summary>
    public string? SalesOrderNo { get; set; }
}

/// <summary>
/// 采购汇总：月度（荒管/成品）单月值（购/回）
/// </summary>
public class PurchaseMonthlyValueDto
{
    /// <summary>购(kg) = 该月下单的采购重量</summary>
    public decimal BuyWeight { get; set; }

    /// <summary>回(kg) = 已到货量 - 退货量</summary>
    public decimal ReturnWeight { get; set; }
}

/// <summary>
/// 采购汇总：月度（荒管/成品）行（供应商）
/// </summary>
public class PurchaseMonthlyRowDto
{
    /// <summary>供应商名称（"合计"为合计行）</summary>
    public string SupplierName { get; set; } = null!;

    /// <summary>1月~12月（下标 0-11 对应 MonthLabels）</summary>
    public List<PurchaseMonthlyValueDto> Months { get; set; } = new();

    /// <summary>合计列（12月购/回各自求和）</summary>
    public PurchaseMonthlyValueDto Total { get; set; } = new();

    /// <summary>现在购(t) = 状态已下单+部分到货 的 采购重量+退货量-已到货量（不分厂内钢种）</summary>
    public decimal NowInProgress { get; set; }
}

/// <summary>
/// 采购汇总：月度（荒管/成品）结果
/// </summary>
public class PurchaseMonthlyResultDto
{
    /// <summary>月份标签（yyyy-MM，1月~12月）</summary>
    public List<string> MonthLabels { get; set; } = new();

    /// <summary>行（含末行"合计"）</summary>
    public List<PurchaseMonthlyRowDto> Rows { get; set; } = new();
}
