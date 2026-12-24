namespace MES.Data.Entities.Infrastructure;

/// <summary>
/// 统一操作日志 — 记录各业务模块关键操作（创建/变更/删除等）的审计信息；超级管理员 Admin 的操作不记录
/// </summary>
public class OperationLog : BaseEntity
{
    /// <summary>
    /// 模块名称（Batch / Order / WorkOrder / ProductionRecord / QualityInspectionRecord / InventoryBatch / OutboundRecord / SectionOutsource / OutsourceRecovery / Ncr / PurchaseOrder / SubcontractOrder / FinishedPackaging）
    /// </summary>
    public string Module { get; set; } = null!;

    /// <summary>
    /// 关联业务主键 ID（非 int 主键的模块按映射取整，明细看 EntityNo）
    /// </summary>
    public int EntityId { get; set; }

    /// <summary>
    /// 业务编号（生产批号/订单号/工单号/入库号等，便于查看与检索）
    /// </summary>
    public string? EntityNo { get; set; }

    /// <summary>
    /// 操作类型（创建 / 变更 / 删除 等）
    /// </summary>
    public string OperationType { get; set; } = null!;

    /// <summary>
    /// 操作人显示名（「用户名（姓名）」，无姓名时为用户名；旧数据为空回退 CreatedBy）
    /// </summary>
    public string? OperatorName { get; set; }

    /// <summary>
    /// 操作详情（文本格式，记录变更前后的具体差异）
    /// </summary>
    public string? Detail { get; set; }
}
