namespace MES.Data.Entities.Batch;

/// <summary>
/// 轧拉坯称重 — 变形工段前的轧拉坯称重记录
/// <para>
/// 物理含义：表检（过程检验）完成后、下个生产模式开始变形前，对坯料的一次人工点支数 + 整包称重。
/// 一条记录归属于「被称重坯料将要进入的下个生产模式」（ProcessGroupId）。
/// 同一批次同一生产模式「同一天」只允许一条；跨天允许多次（同一整批料在不同时点重复过磅，
/// 如酸洗前后重量不同，下游取值以最近一次为准；非分捆）。重量与支数均人工录入、不设限。
/// </para>
/// </summary>
public class BatchWeighing : BaseEntity
{
    /// <summary>
    /// 关联生产批次ID
    /// </summary>
    public int ProductionBatchId { get; set; }

    /// <summary>
    /// 关联生产模式ID（被称重坯料将要进入的下个生产模式）
    /// </summary>
    public int ProcessGroupId { get; set; }

    /// <summary>
    /// 生产批号（从 ProductionBatch 冗余，用于数据导入覆盖匹配与列表筛选/排序）
    /// </summary>
    public string? ProductionBatchNo { get; set; }

    // ========== 生产模式冗余字段 ==========

    /// <summary>
    /// 称重时的生产模式名称（新建时用户选定，如「荒管检」；快照，随批次推进不漂移）
    /// </summary>
    public string? WeighProcessName { get; set; }

    /// <summary>
    /// 称重时的生产规格（称重生产模式的制造规格，如「67*5」；快照）
    /// </summary>
    public string? WeighProcessSpec { get; set; }

    /// <summary>
    /// 下生产模式名称（坯料接下来要进入的变形生产模式，从ProcessGroup冗余）
    /// </summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>
    /// 下生产模式规格（从ProcessGroup冗余）
    /// </summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>
    /// 执行序号（来自生产模式中该模式的顺序值）
    /// </summary>
    public int SequenceNumber { get; set; }

    // ========== 称重信息（均人工录入）==========

    /// <summary>
    /// 坯料支数（人工点支数）
    /// </summary>
    public int Quantity { get; set; }

    /// <summary>
    /// 坯料重量(kg)
    /// </summary>
    public decimal Weight { get; set; }

    /// <summary>
    /// 称重日期
    /// </summary>
    public DateTime WeighDate { get; set; }

    /// <summary>
    /// 称重人
    /// </summary>
    public string? WeighMan { get; set; }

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
    /// 备注
    /// </summary>
    public string? Remark { get; set; }

    /// <summary>
    /// 数据来源（SCAN=扫码登记，MANUAL=手工登记），默认 MANUAL
    /// </summary>
    public string? DataSource { get; set; }

    // ========== 导航属性 ==========

    /// <summary>
    /// 所属生产批次
    /// </summary>
    public ProductionBatch ProductionBatch { get; set; } = null!;

    /// <summary>
    /// 所属生产模式（下个生产模式）
    /// </summary>
    public ProcessGroup ProcessGroup { get; set; } = null!;

    /// <summary>
    /// 称重照片附件
    /// </summary>
    public List<BatchWeighingAttachment> Attachments { get; set; } = new();
}
