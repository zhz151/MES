using MES.Core.Enums;

namespace MES.Core.Models;

/// <summary>
/// 库存查询参数
/// </summary>
public class InventoryQueryParams : QueryParams
{
    /// <summary>
    /// 仓库ID筛选
    /// </summary>
    public int? WarehouseId { get; set; }

    /// <summary>
    /// 物料形态筛选（MaterialForm 枚举名；2026-11-16 阶段 6 起取代原「物料名称」筛选）
    /// </summary>
    public string? MaterialForm { get; set; }

    /// <summary>
    /// 物料质量等级筛选（QualityStatus 枚举名）
    /// </summary>
    public string? QualityStatus { get; set; }

    /// <summary>
    /// 钢种筛选
    /// </summary>
    public string? PlantGrade { get; set; }

    /// <summary>
    /// 是否仅显示有库存的（剩余重量>0）
    /// </summary>
    public bool OnlyWithStock { get; set; } = true;

    /// <summary>
    /// 工单号筛选
    /// </summary>
    public string? WorkOrderNo { get; set; }

    // ========== 表头列筛选字段 ==========

    /// <summary>
    /// 批次号精确筛选
    /// </summary>
    public string? InventoryBatchNo { get; set; }

    /// <summary>
    /// 入库来源筛选（字典 InboundSourceKey）
    /// </summary>
    public string? InboundSource { get; set; }

    /// <summary>
    /// 来料单位筛选
    /// </summary>
    public string? SourceName { get; set; }

    /// <summary>
    /// 炉号筛选
    /// </summary>
    public string? HeatNo { get; set; }

    /// <summary>
    /// 名义规格筛选
    /// </summary>
    public string? Specification { get; set; }

    /// <summary>
    /// 长度状态筛选
    /// </summary>
    public string? LengthStatus { get; set; }

    /// <summary>
    /// 制造状态筛选
    /// </summary>
    public string? ManufacturingStatus { get; set; }

    /// <summary>
    /// 生产批号筛选
    /// </summary>
    public string? ProductionBatchNo { get; set; }

    /// <summary>
    /// 实际规格筛选
    /// </summary>
    public string? ActualSpecification { get; set; }
}

/// <summary>
/// 出库记录查询参数
/// </summary>
public class OutboundQueryParams : QueryParams
{
    public int? InventoryBatchId { get; set; }
    public int? WarehouseId { get; set; }
    public string? OutboundType { get; set; }
    /// <summary>目标仓库筛选（仅免检转出记录有值）</summary>
    public int? TargetWarehouseId { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
}
