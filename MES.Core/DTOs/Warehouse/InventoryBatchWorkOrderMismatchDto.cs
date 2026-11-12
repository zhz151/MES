namespace MES.Core.DTOs.Warehouse;

/// <summary>
/// 入库批次工单号不匹配信息（仓库侧，标识为入库号）
/// </summary>
public class InventoryBatchWorkOrderMismatchDto
{
    /// <summary>入库批次ID</summary>
    public int InventoryBatchId { get; set; }

    /// <summary>入库号</summary>
    public string InventoryBatchNo { get; set; } = null!;

    /// <summary>不存在的工单号</summary>
    public string WorkOrderNo { get; set; } = null!;
}
