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

    // ===== 以下 4 个字段为清单展示增强（JOIN 库存批取，不落库） =====
    public MaterialForm? MaterialForm { get; set; }
    public string? PlantGrade { get; set; }
    public string? Specification { get; set; }
    public string? HeatNo { get; set; }

    public OutboundType OutboundType { get; set; }
    public string? WorkOrderNo { get; set; }
    public OutboundUsageDestination? UsageDestination { get; set; }
    public string? ReturnSourceInventoryBatchNo { get; set; }
    /// <summary>退货-原采购/委外号（按原入库号反查，只读展示用，不落库）</summary>
    public string? ReturnSourceOrderNo { get; set; }
    public string? SourceOrderNo { get; set; }
    public string? TargetCompany { get; set; }

    /// <summary>目标仓库（仅免检转出使用）</summary>
    public int? TargetWarehouseId { get; set; }
    public string? TargetWarehouseName { get; set; }

    /// <summary>转入批次（免检转出确认后回写的目标入库批）</summary>
    public int? TargetInboundBatchId { get; set; }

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
