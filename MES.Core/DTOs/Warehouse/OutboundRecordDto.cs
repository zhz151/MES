using MES.Core.Enums;
namespace MES.Core.DTOs.Warehouse;

/// <summary>
/// 出库记录 DTO
/// </summary>
public class OutboundRecordDto
{
    public long Id { get; set; }
    public int InventoryBatchId { get; set; }
    public string? InventoryBatchNo { get; set; }
    public OutboundType OutboundType { get; set; }
    public string? WorkOrderNo { get; set; }
    public OutboundUsageDestination? UsageDestination { get; set; }
    public string? ReturnSourceInventoryBatchNo { get; set; }
    /// <summary>退货-原采购(委外)号（按原入库号反查，只读展示用，不落库）</summary>
    public string? ReturnSourceOrderNo { get; set; }
    public string? SourceOrderNo { get; set; }
    public string? TargetCompany { get; set; }
    public int OutboundQuantity { get; set; }
    public decimal OutboundWeight { get; set; }
    public decimal? OutboundMeters { get; set; }
    public DateTime OutboundDate { get; set; }
    public string? Remark { get; set; }
    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }
}
