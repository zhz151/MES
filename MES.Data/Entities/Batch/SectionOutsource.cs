using MES.Core.Enums;

namespace MES.Data.Entities.Batch;

/// <summary>
/// 工段委外 — 工段委外发出记录
/// </summary>
public class SectionOutsource : BaseEntity
{
    /// <summary>
    /// 关联生产批次ID
    /// </summary>
    public int ProductionBatchId { get; set; }

    /// <summary>
    /// 关联生产模式ID（= 起始加工生产模式；多工段区间时见 EndProcessGroupId）
    /// </summary>
    public int ProcessGroupId { get; set; }

    /// <summary>
    /// 生产批号（从 ProductionBatch 冗余，用于数据导入覆盖匹配与列表筛选/排序）
    /// </summary>
    public string? ProductionBatchNo { get; set; }

    // ========== 生产模式冗余字段 ==========

    /// <summary>
    /// 生产模式名称（写入时快照，取值以生产模式配置为准；= 起始加工生产模式，历史数据不随主数据改名漂移）
    /// </summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>
    /// 制造规格（写入时快照，按「产出规格」口径：单工段 = 起始生产模式规格，多工段 = 截止生产模式规格；
    /// 由前端带出且允许人工修改，服务端原样保存；历史数据不随主数据改规格漂移）
    /// </summary>
    public string? ManufacturingSpec { get; set; }

    // ========== 委外信息 ==========

    /// <summary>
    /// 起始加工工段名称（英文 Key；单工段时与 EndSectionName 相同）
    /// </summary>
    public string SectionName { get; set; } = null!;

    /// <summary>
    /// 起始加工工段执行序号（来自生产模式中该工段的顺序值）
    /// </summary>
    public int SequenceNumber { get; set; }

    // ========== 截止加工位置（多工段区间；单工段时四项与上方起始值相同）==========

    /// <summary>
    /// 截止加工生产模式ID（单工段时 = ProcessGroupId）
    /// </summary>
    public int EndProcessGroupId { get; set; }

    /// <summary>
    /// 截止加工生产模式名称（写入时快照，取值以生产模式配置为准；单工段时 = ProcessName，历史数据不随主数据改名漂移）
    /// </summary>
    public string EndProcessName { get; set; } = null!;

    /// <summary>
    /// 截止加工工段名称（英文 Key；回收、统计归行、扫码回收均以此为准；单工段时 = SectionName）
    /// </summary>
    public string EndSectionName { get; set; } = null!;

    /// <summary>
    /// 截止加工工段执行序号（单工段时 = SequenceNumber）
    /// </summary>
    public int EndSequenceNumber { get; set; }

    /// <summary>
    /// 是否厂内（虚拟发外）。true=厂内（可挂任意工段，车间名称存 OutsourceVendor，无需回收记录，状态=免回收），false=真正委外
    /// </summary>
    public bool IsInternal { get; set; }

    /// <summary>
    /// 委外单位（厂内时为车间名称）
    /// </summary>
    public string OutsourceVendor { get; set; } = null!;

    /// <summary>
    /// 发出日期
    /// </summary>
    public DateTime SendOutDate { get; set; }

    /// <summary>
    /// 发出人（手工页默认当前登录用户、可修改；扫码发出自动带登录人）
    /// </summary>
    public string? OperatorName { get; set; }

    /// <summary>
    /// 发出数量（支数）
    /// </summary>
    public int? SendQuantity { get; set; }

    /// <summary>
    /// 发出重量(kg)
    /// </summary>
    public decimal? SendWeight { get; set; }

    // ========== 计价信息（厂内 IsInternal=true 时无价，三字段均为 null）==========

    /// <summary>
    /// 计价单位（PerKg/PerPiece/PerMeter，DB 存英文 Key）
    /// </summary>
    public PricingUnit? PricingUnit { get; set; }

    /// <summary>
    /// 单价（元/Kg、元/支或元/米，厂内无价）
    /// </summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>
    /// 总价（元，可手改；缺省自动 = 单价×取量，保留 2 位）
    /// </summary>
    public decimal? TotalAmount { get; set; }

    /// <summary>
    /// 状态
    /// </summary>
    public SectionOutsourceStatus Status { get; set; } = SectionOutsourceStatus.PendingRecovery;

    // ========== 批次冗余字段 ==========

    /// <summary>
    /// 挂牌号
    /// </summary>
    public string? TagNo { get; set; }

    /// <summary>
    /// 工厂牌号
    /// </summary>
    public string? PlantGrade { get; set; }

    /// <summary>
    /// 委外规格
    /// </summary>
    public string? OutsourceSpec { get; set; }

    /// <summary>
    /// 要求收回日期
    /// </summary>
    public DateTime? ExpectedReturnDate { get; set; }

    /// <summary>
    /// 是否紧急
    /// </summary>
    public bool IsUrgent { get; set; }

    /// <summary>
    /// 产类（荒管/在制/成品）
    /// </summary>
    public string? ProductStatus { get; set; }

    /// <summary>
    /// 备注
    /// </summary>
    public string? Remark { get; set; }

    /// <summary>
    /// 数据来源（SCAN=扫码报工，MANUAL=手动录入），默认 MANUAL
    /// </summary>
    public string? DataSource { get; set; }

    // ========== 导航属性 ==========

    /// <summary>
    /// 所属生产批次
    /// </summary>
    public ProductionBatch ProductionBatch { get; set; } = null!;

    /// <summary>
    /// 所属生产模式
    /// </summary>
    public ProcessGroup ProcessGroup { get; set; } = null!;

    /// <summary>
    /// 委外回收记录列表
    /// </summary>
    public List<OutsourceRecovery> OutsourceRecoveries { get; set; } = new();
}
