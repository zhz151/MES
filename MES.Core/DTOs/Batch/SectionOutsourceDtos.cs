using System.ComponentModel.DataAnnotations;

using MES.Core.DTOs.Shared;
using MES.Core.Enums;
namespace MES.Core.DTOs.Batch;

// ========== 工段委外（SectionOutsource）==========

/// <summary>
/// 工段委外DTO（用于列表展示）
/// </summary>
public class SectionOutsourceDto
{
    /// <summary>记录ID</summary>
    public int Id { get; set; }
    /// <summary>关联生产批次ID</summary>
    public int ProductionBatchId { get; set; }
    /// <summary>关联生产模式ID</summary>
    public int ProcessGroupId { get; set; }

    /// <summary>生产批号（冗余）</summary>
    public string ProductionBatchNo { get; set; } = null!;
    /// <summary>工单号（从批次导航属性投影）</summary>
    public string? WorkOrderNo { get; set; }
    /// <summary>订单号（从批次导航属性投影）</summary>
    public string? SalesOrderNo { get; set; }
    /// <summary>生产模式名称（从ProcessGroup冗余）</summary>
    public string ProcessName { get; set; } = null!;
    /// <summary>制造规格（从ProcessGroup冗余）</summary>
    public string? ManufacturingSpec { get; set; }
    /// <summary>起始加工工段名称（英文 Key；单工段时与 EndSectionName 相同）</summary>
    public string SectionName { get; set; } = null!;
    /// <summary>起始加工工段执行序号（来自生产模式中该工段的顺序值）</summary>
    public int SequenceNumber { get; set; }
    /// <summary>截止加工生产模式ID（单工段时 = ProcessGroupId）</summary>
    public int EndProcessGroupId { get; set; }
    /// <summary>截止加工生产模式名称（单工段时 = ProcessName）</summary>
    public string EndProcessName { get; set; } = null!;
    /// <summary>截止加工工段名称（英文 Key；回收/统计/扫码回收以此为准；单工段时 = SectionName）</summary>
    public string EndSectionName { get; set; } = null!;
    /// <summary>截止加工工段执行序号（单工段时 = SequenceNumber）</summary>
    public int EndSequenceNumber { get; set; }
    /// <summary>是否多工段（起始与截止不同；显示层据此决定是否拼接区间文本）</summary>
    public bool IsMultiSection =>
        ProcessGroupId != EndProcessGroupId
        || !string.Equals(SectionName, EndSectionName, StringComparison.OrdinalIgnoreCase);
    /// <summary>委外单位</summary>
    public string OutsourceVendor { get; set; } = null!;
    /// <summary>发出日期</summary>
    public DateTime SendOutDate { get; set; }
    /// <summary>发出人</summary>
    public string? OperatorName { get; set; }
    /// <summary>发出数量（支数）</summary>
    public int? SendQuantity { get; set; }
    /// <summary>发出重量(kg)</summary>
    public decimal? SendWeight { get; set; }
    /// <summary>计价单位（PerKg/PerPiece/PerMeter，DB 存英文 Key）</summary>
    public PricingUnit? PricingUnit { get; set; }
    /// <summary>单价（元/Kg、元/支或元/米；厂内无价）</summary>
    public decimal? UnitPrice { get; set; }
    /// <summary>总价（元，可手改；缺省自动=单价×取量）</summary>
    public decimal? TotalAmount { get; set; }
    /// <summary>是否厂内（虚拟发外，可挂任意工段，允许登记回收，未回收时状态=厂内委外）</summary>
    public bool IsInternal { get; set; }
    /// <summary>状态（PendingRecovery=待回收, Recovered=已回收, PartialRecovery=部分回收, Virtual=厂内委外）</summary>
    public SectionOutsourceStatus Status { get; set; }
    /// <summary>挂牌号</summary>
    public string? TagNo { get; set; }
    /// <summary>标准牌号（只读计算字段，不落库）</summary>
    public string? StandardGrade { get; set; }
    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }
    /// <summary>委外规格</summary>
    public string? OutsourceSpec { get; set; }
    /// <summary>要求收回日期</summary>
    public DateTime? ExpectedReturnDate { get; set; }
    /// <summary>是否紧急</summary>
    public bool IsUrgent { get; set; }
    /// <summary>备注</summary>
    public string? Remark { get; set; }
    /// <summary>创建时间</summary>
    public DateTimeOffset CreatedTime { get; set; }
    /// <summary>更新时间</summary>
    public DateTimeOffset UpdatedTime { get; set; }

    // ========== 回收汇总 ==========
    /// <summary>正常回收总支数</summary>
    public int? TotalRecoveredQuantity { get; set; }
    /// <summary>正常回收总重量</summary>
    public decimal? TotalRecoveredWeight { get; set; }
    /// <summary>非正常回收总支数</summary>
    public int? TotalUnprocessedQuantity { get; set; }
    /// <summary>非正常回收总重量</summary>
    public decimal? TotalUnprocessedWeight { get; set; }

    /// <summary>实际回收日期（回收记录中最大的日期）</summary>
    public DateTime? ActualRecoveryDate { get; set; }

    /// <summary>数据来源（SCAN=扫码报工，MANUAL=手动录入）</summary>
    public string? DataSource { get; set; }

    /// <summary>产类（荒管/在制/成品）</summary>
    public string? ProductStatus { get; set; }

    /// <summary>回收备注（最近一次回收记录的备注）</summary>
    public string? RecoveryRemark { get; set; }
}

/// <summary>
/// 创建工段委外请求（使用 ProductionBatchNo 替代 ProductionBatchId）
/// </summary>
public class CreateSectionOutsourceRequest
{
    [Required(ErrorMessage = "生产批号不能为空")]
    [MaxLength(50)]
    public string ProductionBatchNo { get; set; } = string.Empty;

    public int? ProcessGroupId { get; set; }

    [Required(ErrorMessage = "生产模式名称不能为空")]
    [MaxLength(50)]
    public string ProcessName { get; set; } = null!;

    [Required(ErrorMessage = "制造规格不能为空")]
    [MaxLength(100)]
    public string ManufacturingSpec { get; set; } = null!;

    [Required(ErrorMessage = "工段名称不能为空")]
    [MaxLength(50)]
    public string SectionName { get; set; } = null!;

    /// <summary>执行序号（0=由系统自动从生产模式解析）</summary>
    public int SequenceNumber { get; set; }

    // ===== 截止加工位置（多工段必填；单工段留空，服务端填 = 起始值）=====
    // EndSequenceNumber 不由客户端传入，服务端按截止工段在生产模式中的位置推导

    /// <summary>截止加工生产模式ID（单工段留空）</summary>
    public int? EndProcessGroupId { get; set; }

    /// <summary>截止加工生产模式名称（单工段留空）</summary>
    [MaxLength(50)]
    public string? EndProcessName { get; set; }

    /// <summary>截止加工工段名称（单工段留空）</summary>
    [MaxLength(50)]
    public string? EndSectionName { get; set; }

    /// <summary>
    /// 是否厂内（虚拟发外）。true=可挂任意工段，默认厂内委外状态，允许登记回收，OutsourceVendor 填车间名称；false=真正委外
    /// </summary>
    public bool IsInternal { get; set; }

    [Required(ErrorMessage = "委外单位不能为空")]
    [MaxLength(100)]
    public string OutsourceVendor { get; set; } = null!;

    [Required(ErrorMessage = "发出日期不能为空")]
    public DateTime SendOutDate { get; set; }

    /// <summary>发出人（留空 = 当前登录用户；扫码发出自动带登录人）</summary>
    [MaxLength(50)]
    public string? OperatorName { get; set; }

    public int? SendQuantity { get; set; }
    public decimal? SendWeight { get; set; }

    /// <summary>计价单位（空→PerKg）</summary>
    public PricingUnit? PricingUnit { get; set; }

    /// <summary>单价（人工填写，无工段默认值；厂内无价）</summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>总价（手填优先；空→服务端自动=单价×取量）</summary>
    public decimal? TotalAmount { get; set; }

    [MaxLength(50)]
    public string? TagNo { get; set; }

    [MaxLength(50)]
    public string? PlantGrade { get; set; }

    [MaxLength(100)]
    public string? OutsourceSpec { get; set; }

    public DateTime? ExpectedReturnDate { get; set; }
    public bool IsUrgent { get; set; }

    [MaxLength(500)]
    public string? Remark { get; set; }

    /// <summary>
    /// 数据来源（SCAN=扫码报工，MANUAL=手动录入）
    /// </summary>
    [MaxLength(10)]
    public string? DataSource { get; set; }
}

/// <summary>
/// 更新工段委外请求（内联编辑）
/// </summary>
public class UpdateSectionOutsourceRequest
{
    public int? SendQuantity { get; set; }
    public decimal? SendWeight { get; set; }

    /// <summary>发出日期（留空 = 保持原值；不得晚于该记录最早的回收日期）</summary>
    public DateTime? SendOutDate { get; set; }

    // ===== 截止加工位置（留空 = 保持原值；EndSequenceNumber 由服务端推导）=====

    /// <summary>截止加工生产模式ID（留空 = 保持原值）</summary>
    public int? EndProcessGroupId { get; set; }

    /// <summary>截止加工生产模式名称（留空 = 保持原值）</summary>
    [MaxLength(50)]
    public string? EndProcessName { get; set; }

    /// <summary>截止加工工段名称（留空 = 保持原值）</summary>
    [MaxLength(50)]
    public string? EndSectionName { get; set; }

    /// <summary>计价单位（空→保持原值/厂外默认 PerKg）</summary>
    public PricingUnit? PricingUnit { get; set; }

    /// <summary>单价（空→保持原值；厂内清空）</summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>总价（手填优先；空→自动=单价×取量）</summary>
    public decimal? TotalAmount { get; set; }

    [MaxLength(100)]
    public string? OutsourceVendor { get; set; }

    /// <summary>发出人（null = 不修改）</summary>
    [MaxLength(50)]
    public string? OperatorName { get; set; }

    // ⚠️ 不提供 OutsourceSpec：委外规格随发出物料确定，编辑时不可修改

    public DateTime? ExpectedReturnDate { get; set; }
    public bool? IsUrgent { get; set; }

    // ⚠️ 不提供 IsInternal：厂内一律由「委外单位档案 IsWorkshop（按单位名 + 工段匹配）」派生，
    // 客户端传值会被服务端忽略（2026-11-06 删除无用字段 IsInternal）

    [MaxLength(500)]
    public string? Remark { get; set; }
}

// ========== 委外回收（OutsourceRecovery）==========

/// <summary>
/// 委外回收DTO
/// </summary>
public class OutsourceRecoveryDto
{
    public int Id { get; set; }
    public int SectionOutsourceId { get; set; }
    public DateTime RecoveryDate { get; set; }

    /// <summary>正常回收支数</summary>
    public int? RecoveryQuantity { get; set; }
    /// <summary>正常回收重量</summary>
    public decimal? RecoveryWeight { get; set; }
    /// <summary>非正常回收支数</summary>
    public int? UnprocessedQuantity { get; set; }
    /// <summary>非正常回收重量</summary>
    public decimal? UnprocessedWeight { get; set; }
    /// <summary>回收人</summary>
    public string? OperatorName { get; set; }
    public string? Remark { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }

    // ========== 冗余字段 ==========
    /// <summary>生产批次 ID（用于跳转批次详情页）</summary>
    public int ProductionBatchId { get; set; }
    /// <summary>生产批号</summary>
    public string? ProductionBatchNo { get; set; }
    /// <summary>委外单位</summary>
    public string? OutsourceVendor { get; set; }
    /// <summary>生产模式名称（联表取 SectionOutsource：多工段时取截止生产模式）</summary>
    public string? ProcessName { get; set; }
    /// <summary>工段名称（联表取 SectionOutsource.EndSectionName，即截止加工工段）</summary>
    public string? SectionName { get; set; }
    /// <summary>起始加工生产模式名称（联表取 SectionOutsource.ProcessName；单工段时 = ProcessName）</summary>
    public string? StartProcessName { get; set; }
    /// <summary>起始加工工段名称（联表取 SectionOutsource.SectionName；单工段时 = SectionName）</summary>
    public string? StartSectionName { get; set; }

    /// <summary>委外规格</summary>
    public string? OutsourceSpec { get; set; }
    /// <summary>制造规格</summary>
    public string? ManufacturingSpec { get; set; }
    /// <summary>发出支数</summary>
    public int? SendQuantity { get; set; }
    /// <summary>发出重量</summary>
    public decimal? SendWeight { get; set; }
    /// <summary>挂牌号</summary>
    public string? TagNo { get; set; }
    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }

    /// <summary>数据来源（SCAN=扫码报工，MANUAL=手动录入）</summary>
    public string? DataSource { get; set; }
}

/// <summary>
/// 创建委外回收请求
/// </summary>
public class CreateOutsourceRecoveryRequest
{
    [Required(ErrorMessage = "关联委外记录ID不能为空")]
    public int SectionOutsourceId { get; set; }

    [Required(ErrorMessage = "回收日期不能为空")]
    public DateTime RecoveryDate { get; set; }

    /// <summary>正常回收支数</summary>
    public int? RecoveryQuantity { get; set; }
    /// <summary>正常回收重量</summary>
    public decimal? RecoveryWeight { get; set; }
    /// <summary>非正常回收支数</summary>
    public int? UnprocessedQuantity { get; set; }
    /// <summary>非正常回收重量</summary>
    public decimal? UnprocessedWeight { get; set; }

    /// <summary>回收人</summary>
    [MaxLength(50)]
    public string? OperatorName { get; set; }

    [MaxLength(500)]
    public string? Remark { get; set; }

    /// <summary>
    /// 数据来源（SCAN=扫码报工，MANUAL=手动录入）
    /// </summary>
    [MaxLength(10)]
    public string? DataSource { get; set; }
}

/// <summary>
/// 更新委外回收请求
/// </summary>
public class UpdateOutsourceRecoveryRequest
{
    public DateTime? RecoveryDate { get; set; }
    public int? RecoveryQuantity { get; set; }
    public decimal? RecoveryWeight { get; set; }
    public int? UnprocessedQuantity { get; set; }
    public decimal? UnprocessedWeight { get; set; }

    /// <summary>回收人（null=不修改）</summary>
    [MaxLength(50)]
    public string? OperatorName { get; set; }

    [MaxLength(500)]
    public string? Remark { get; set; }
}

// ========== 打印相关 ==========

/// <summary>
/// 工段委外打印已选请求
/// </summary>
public class SectionOutsourcePrintBatchRequest
{
    [Required(ErrorMessage = "请选择要打印的记录")]
    public int[] Ids { get; set; } = Array.Empty<int>();

    public List<PrintColumnDef> Columns { get; set; } = new();
}

/// <summary>
/// 委外回收打印已选请求
/// </summary>
public class RecoveryPrintBatchRequest
{
    [Required(ErrorMessage = "请选择要打印的记录")]
    public int[] Ids { get; set; } = Array.Empty<int>();

    public List<PrintColumnDef> Columns { get; set; } = new();
}

// ========== 部分回收 / 异常回收通知 ==========

/// <summary>
/// 部分回收批次通知（存在「部分回收」委外记录的生产批次，前端据此提示「部分回收，禁止流转」）
/// </summary>
public class PartialRecoveryAlertDto
{
    /// <summary>生产批次ID</summary>
    public int ProductionBatchId { get; set; }
    /// <summary>生产批号</summary>
    public string ProductionBatchNo { get; set; } = string.Empty;
}

/// <summary>
/// 异常回收批次通知（存在「已回收」但正常回收重量未达阈值、靠非正常回收补足的委外记录的生产批次，
/// 前端据此提示「异常回收，禁止流转」）
/// </summary>
public class AbnormalRecoveryAlertDto
{
    /// <summary>生产批次ID</summary>
    public int ProductionBatchId { get; set; }
    /// <summary>生产批号</summary>
    public string ProductionBatchNo { get; set; } = string.Empty;
}
