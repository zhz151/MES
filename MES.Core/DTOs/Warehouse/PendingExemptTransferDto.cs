using MES.Core.Enums;

namespace MES.Core.DTOs.Warehouse;

/// <summary>
/// 待确认的免检转入（= 已转出但目标仓库尚未确认入库的免检转出记录）。
/// <para>
/// 状态真源：<c>OutboundRecord.OutboundType = ExemptTransferOut &amp;&amp; TargetInboundBatchId IS NULL</c>。
/// 通知只作提醒，不作状态判据。
/// </para>
/// </summary>
public class PendingExemptTransferDto
{
    /// <summary>免检转出记录 Id（OutboundRecord.Id，bigint）</summary>
    public long OutboundRecordId { get; set; }

    /// <summary>源仓库</summary>
    public int SourceWarehouseId { get; set; }
    public string? SourceWarehouseCode { get; set; }
    public string? SourceWarehouseName { get; set; }

    /// <summary>目标仓库</summary>
    public int TargetWarehouseId { get; set; }
    public string? TargetWarehouseCode { get; set; }
    public string? TargetWarehouseName { get; set; }

    /// <summary>源库存批次</summary>
    public int InventoryBatchId { get; set; }
    public string? InventoryBatchNo { get; set; }

    /// <summary>转出支数 / 重量 / 米数（源库存扣减量）</summary>
    public int OutboundQuantity { get; set; }
    public decimal OutboundWeight { get; set; }
    public decimal? OutboundMeters { get; set; }

    /// <summary>转出日期 / 转出人 / 转出时间</summary>
    public DateTime OutboundDate { get; set; }
    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedTime { get; set; }

    /// <summary>转出备注</summary>
    public string? Remark { get; set; }

    // ===== 以下为入库预填字段（优先取源库存批次，批次已删则回退出库记录快照） =====

    /// <summary>源库存批的来料单位（确认转入时作新批来料单位；源为备料成品区时前端写「本厂」）。</summary>
    public string? SourceName { get; set; }

    public string? PlantGrade { get; set; }
    public string? Specification { get; set; }
    public string? ActualSpecification { get; set; }
    public MaterialForm? MaterialForm { get; set; }
    public QualityStatus? QualityStatus { get; set; }
    public string? HeatNo { get; set; }
    public string? ProductionBatchNo { get; set; }
    public string? PackagingNo { get; set; }
    public LengthStatus? LengthStatus { get; set; }
    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }
    public decimal? UnitWeight { get; set; }
    public DeliveryState? ManufacturingStatus { get; set; }
    public string? ManufacturingStatusAppendix { get; set; }
    public string? WorkOrderNo { get; set; }
    public string? LocationArea { get; set; }
    public string? LocationRack { get; set; }
}
