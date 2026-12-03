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

    // 物料三维（2026-11-16 阶段 6：唯一维度，原 MaterialType 已删除）
    /// <summary>物料形态</summary>
    public MaterialForm? MaterialForm { get; set; }
    public string? MaterialFormDisplay => MaterialForm.HasValue ? EnumHelper.GetDisplayName(MaterialForm.Value) : null;

    /// <summary>物料质量等级（合格/次品/报废）</summary>
    public QualityStatus? QualityStatus { get; set; }
    public string? QualityStatusDisplay => QualityStatus.HasValue ? EnumHelper.GetDisplayName(QualityStatus.Value) : null;

    /// <summary>成品归属（备料/订单成品/临界成品）。仅成品管有值，其余为 null（显示「-」）。</summary>
    public OrderMatch? OrderMatch { get; set; }
    public string? OrderMatchDisplay => OrderMatch.HasValue ? EnumHelper.GetDisplayName(OrderMatch.Value) : null;

    public string PlantGrade { get; set; } = string.Empty;

    /// <summary>标准牌号（仅按工单号取工单快照 WorkOrder.StandardGrade；纯 DTO、不落库、不参与排序/筛选）</summary>
    public string? StandardGrade { get; set; }

    public string Specification { get; set; } = string.Empty;

    // 来源（字典 InboundSourceKey，取值见 InboundSourceKeys）
    public string InboundSource { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;

    /// <summary>来源备注（自由文本）</summary>
    public string? SourceRemark { get; set; }

    /// <summary>生产类型（ProductionType 枚举名，用于区分外来/内部批次）</summary>
    public string? ProductionType { get; set; }

    public DateTime InboundDate { get; set; }

    // 炉号/批号/长度
    public string? HeatNo { get; set; }
    public string? ProductionBatchNo { get; set; }

    /// <summary>
    /// 附加生产批号明细（原始存储串，格式 ,批号:支数, ；前端展示时用 BatchEntryHelper.Parse 格式化）
    /// </summary>
    public string? AdditionalBatchEntries { get; set; }

    /// <summary>包装编号（成品包装记录快照，1 个包装编号可对应多条入库记录）</summary>
    public string? PackagingNo { get; set; }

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

    // 工单关联（订单号/项次由工单号实时派生，不落库）
    public string? WorkOrderNo { get; set; }
    public string? SalesOrderNo { get; set; }
    public string? OrderItemIds { get; set; }

    // 跨上下文关联
    public string? SourceOrderNo { get; set; }
    public int? SourceOrderSequence { get; set; }

    /// <summary>
    /// 来源工单号（纯 DTO，按来源单号实时从采购单 / 委外明细派生；不落库、不参与排序/筛选）。
    /// 与 <see cref="WorkOrderNo"/>（归属工单）区分：本字段反映来源单据当前挂的工单，供「关联工单」核对。
    /// </summary>
    public string? SourceWorkOrderNo { get; set; }

    // ========== 审计字段 ==========
    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }
}
