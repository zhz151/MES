namespace MES.Core.DTOs.Warehouse;

/// <summary>
/// 库存批次 → 用料计划所属工单号（仓库出库页「出库工单号」自动填充用）
/// 仅返回「该批次只命中一个有效计划工单」的记录；
/// 该批次命中多个工单、无有效计划、计划已取消时不返回，由人工填写。
/// </summary>
public class InventoryPlanWorkOrderDto
{
    /// <summary>
    /// 入库号
    /// </summary>
    public string InventoryBatchNo { get; set; } = null!;

    /// <summary>
    /// 用料计划所属工单号（即出库工单号）
    /// </summary>
    public string WorkOrderNo { get; set; } = null!;
}
