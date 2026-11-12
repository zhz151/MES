namespace MES.Core.DTOs.Batch;

/// <summary>
/// 生产批次工单号不匹配信息（生产侧，标识为生产批号）
/// </summary>
public class ProductionBatchWorkOrderMismatchDto
{
    /// <summary>批次ID</summary>
    public int BatchId { get; set; }

    /// <summary>生产批号</summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>不存在的工单号</summary>
    public string WorkOrderNo { get; set; } = null!;
}
