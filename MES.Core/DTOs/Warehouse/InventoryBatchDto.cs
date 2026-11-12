using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.Warehouse;

/// <summary>
/// 库存批次 DTO
/// </summary>
public class InventoryBatchDto
{
    public int Id { get; set; }
    public string InventoryBatchNo { get; set; } = string.Empty;

    // 仓库
    public int WarehouseId { get; set; }

    // 物料
    public MaterialType MaterialType { get; set; }
    public string PlantGrade { get; set; } = string.Empty;
    public string Specification { get; set; } = string.Empty;

    // 来源
    public InboundSource InboundSource { get; set; }
    public string SourceName { get; set; } = string.Empty;
    public DateTime InboundDate { get; set; }

    // 炉号/批号/长度
    public string? HeatNo { get; set; }
    public string? ProductionBatchNo { get; set; }

    /// <summary>
    /// 附加生产批号明细（原始存储串，格式 ,批号:支数, ；前端展示时用 BatchEntryHelper.Parse 格式化）
    /// </summary>
    public string? AdditionalBatchEntries { get; set; }

    public LengthStatus? LengthStatus { get; set; }
    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }
    public CutLengthMatchType? CutLengthMatchType { get; set; }
    public string? CutLengthMatchTypeDisplay => CutLengthMatchHelper.GetText(CutLengthMatchType);

    // 数量重量
    public int InitialQuantity { get; set; }
    public decimal InitialWeight { get; set; }
    public decimal? UnitWeight { get; set; }
    public decimal? Meters { get; set; }
    public decimal? RemainingMeters { get; set; }
    public int RemainingQuantity { get; set; }
    public decimal RemainingWeight { get; set; }

    // 实际规格
    public string? ActualSpecification { get; set; }

    // 位置状态
    public DeliveryState? ManufacturingStatus { get; set; }
    public string? ManufacturingStatusDisplay => ManufacturingStatus.HasValue ? EnumHelper.GetDisplayName(ManufacturingStatus.Value) : null;
    public string? ManufacturingStatusAppendix { get; set; }
    public string? LocationArea { get; set; }
    public string? LocationRack { get; set; }
    public string? Remark { get; set; }

    // 次品
    public string? DefectReason { get; set; }
    public string? LiabilityType { get; set; }
    public string? OriginalSupplier { get; set; }
    public string? TagNo { get; set; }
    public string? DefectRemark { get; set; }

    // 工单关联
    public bool IsLinkedToWorkOrder { get; set; }
    public string? WorkOrderNo { get; set; }
    public string? SalesOrderNo { get; set; }
    public string? OrderItemIds { get; set; }

    // 跨上下文关联
    public string? SourceOrderNo { get; set; }
    public int? SourceOrderSequence { get; set; }

    // ========== 审计字段 ==========
    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }
}
