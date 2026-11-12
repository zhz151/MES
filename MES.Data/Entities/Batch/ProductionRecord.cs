namespace MES.Data.Entities.Batch;

/// <summary>
/// 内部生产记录 — 工段内部执行记录
/// </summary>
public class ProductionRecord : BaseEntity
{
    /// <summary>
    /// 关联生产批次ID
    /// </summary>
    public int ProductionBatchId { get; set; }

    /// <summary>
    /// 关联生产模式ID
    /// </summary>
    public int ProcessGroupId { get; set; }

    // ========== 生产模式冗余字段 ==========

    /// <summary>
    /// 生产模式名称（写入时快照，取值以生产模式的配置为准，不采信前端传值）
    /// </summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>
    /// 制造规格（写入时快照，取值以生产模式的配置为准，不采信前端传值）
    /// </summary>
    public string? ManufacturingSpec { get; set; }

    // ========== 执行信息 ==========

    /// <summary>
    /// 工段名称（如"冷轧拔""矫直"）
    /// </summary>
    public string SectionName { get; set; } = null!;

    /// <summary>
    /// 执行序号（来自生产模式中该工段的顺序值，前端计算传入）
    /// </summary>
    public int SequenceNumber { get; set; }

    /// <summary>
    /// 执行日期
    /// </summary>
    public DateTime ExecDate { get; set; }

    /// <summary>
    /// 设备名称
    /// </summary>
    public string? EquipmentName { get; set; }

    /// <summary>
    /// 操作人
    /// </summary>
    public string? Operator { get; set; }

    /// <summary>
    /// 班次（白班/中班/夜班）
    /// </summary>
    public string? Shift { get; set; }

    // ========== 数量/重量 ==========

    /// <summary>
    /// 加工数量（支数）
    /// </summary>
    public int? Quantity { get; set; }

    /// <summary>
    /// 加工重量(kg)
    /// </summary>
    public decimal? Weight { get; set; }

    /// <summary>
    /// 产类（荒管/在制/成品），由系统根据生产模式和批次信息自动计算
    /// </summary>
    public string? ProductStatus { get; set; }

    /// <summary>
    /// 余料未切量（2026-11-12 新增）：成品定尺数量已满足、多余坯料不再定尺时的近似文字说明
    /// （如「约 120kg 未切」）。
    /// ⚠️ 纯标识 / 备注性质，不用于任何判定 —— 定尺存疑、数量均衡等口径均不受影响。
    /// </summary>
    public string? UncutRemainderRemark { get; set; }

    // ========== 批次冗余字段 ==========

    /// <summary>
    /// 生产批号（从 ProductionBatch 冗余，用于数据导入覆盖匹配与列表筛选/排序）
    /// </summary>
    public string? ProductionBatchNo { get; set; }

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
    /// 数据来源（记录创建/入缸环节）：SCAN=扫码登记，MANUAL=手工登记
    /// </summary>
    public string? DataSource { get; set; }

    // ========== 完工信息（仅去油/酸洗入缸-出缸 1:1 使用） ==========

    /// <summary>
    /// 完工（出缸）日期；为空表示仍在浸泡中
    /// </summary>
    public DateTime? CompletedDate { get; set; }

    /// <summary>
    /// 完工（出缸）操作人
    /// </summary>
    public string? CompletedOperator { get; set; }

    /// <summary>
    /// 完工（出缸）班次
    /// </summary>
    public string? CompletedShift { get; set; }

    /// <summary>
    /// 完工（出缸）备注
    /// </summary>
    public string? CompletedRemark { get; set; }

    /// <summary>
    /// 完工（出缸）数据来源：SCAN=扫码登记，MANUAL=手工登记，未完工为 null
    /// </summary>
    public string? CompletedDataSource { get; set; }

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
    /// 定尺长度明细行（仅「定尺」工段使用）
    /// </summary>
    public ICollection<ProductionRecordCutLine> CutLines { get; set; } = new List<ProductionRecordCutLine>();

    /// <summary>
    /// 照片附件
    /// </summary>
    public ICollection<ProductionRecordAttachment> Attachments { get; set; } = new List<ProductionRecordAttachment>();
}
