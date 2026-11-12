namespace MES.Data.Entities.Batch;

/// <summary>
/// 生产记录-定尺长度行 — 「定尺」工段一次执行下的多行成品切割长度明细
/// </summary>
/// <remarks>
/// 父记录 <see cref="ProductionRecord"/> 保存执行头信息（日期/设备/操作人/班次/总重量），
/// 本表保存该次执行切出的各长度及对应支数。
/// </remarks>
public class ProductionRecordCutLine : BaseEntity
{
    /// <summary>
    /// 所属生产记录ID
    /// </summary>
    public int ProductionRecordId { get; set; }

    /// <summary>
    /// 成品切割长度(mm)
    /// </summary>
    public decimal FinishedCutLength { get; set; }

    /// <summary>
    /// 切后支数
    /// </summary>
    public int? PostCutQuantity { get; set; }

    /// <summary>
    /// 是否预成切（逐长度行判断）
    /// </summary>
    public bool? IsPreCut { get; set; }

    /// <summary>
    /// 行序（组内录入顺序，从 1 开始）
    /// </summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// 行备注
    /// </summary>
    public string? Remark { get; set; }

    // ========== 查询冗余字段（写入时从父记录/生产批次快照取值，快照语义不随批次变更） ==========

    /// <summary>
    /// 生产模式ID（冗余自父记录，供按生产模式查询与检验记录匹配）
    /// </summary>
    public int ProcessGroupId { get; set; }

    /// <summary>
    /// 生产模式名称（冗余自父记录，快照语义）
    /// </summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>
    /// 制造规格（冗余自父记录，快照语义）
    /// </summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>
    /// 生产批号（冗余，便于定尺明细独立查询/导出）
    /// </summary>
    public string? ProductionBatchNo { get; set; }

    /// <summary>
    /// 工单号（冗余；合并批次时为代表工单号）
    /// </summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>
    /// 订单号（冗余；合并批次时为代表订单号）
    /// </summary>
    public string? SalesOrderNo { get; set; }

    // ========== 导航属性 ==========

    /// <summary>
    /// 所属生产记录
    /// </summary>
    public ProductionRecord ProductionRecord { get; set; } = null!;
}
