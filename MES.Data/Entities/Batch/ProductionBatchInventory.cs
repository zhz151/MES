using MES.Core.Enums;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Warehouse;

namespace MES.Data.Entities.Batch;

/// <summary>
/// 生产批次的投料来源明细（每行 = 一笔来源；仓库投料 / 原批次拆分）
/// </summary>
public class ProductionBatchInventory : BaseEntity
{
    /// <summary>
    /// 关联生产批次ID
    /// </summary>
    public int ProductionBatchId { get; set; }

    /// <summary>
    /// 行来源类型：Warehouse=仓库投料（库存批次）/ SplitFromNumber=原批次拆分（源生产批次）
    /// </summary>
    public BatchInputType SourceType { get; set; } = BatchInputType.Warehouse;

    /// <summary>
    /// 关联库存批次ID（仓库投料行必填；拆分行 = null）
    /// </summary>
    public int? InventoryBatchId { get; set; }

    /// <summary>
    /// 源生产批次ID（原批次拆分行必填；仓库投料行 = null）
    /// </summary>
    public int? SourceProductionBatchId { get; set; }

    /// <summary>
    /// 关联对外加工台账批次ID（对外加工投料行必填：来料取自对外加工台账原料区；其它类型 = null）
    /// </summary>
    public int? EntrustedInventoryBatchId { get; set; }

    /// <summary>
    /// 关联对外加工出库记录ID（对外加工投料行必填：领来料时生成的「对外原料生产出库」记录；其它类型 = null）
    /// </summary>
    public int? EntrustedOutboundRecordId { get; set; }

    /// <summary>
    /// 关联出库记录ID（bigint），按出库记录粒度跟踪消耗
    /// 可空：向后兼容已有的关联数据
    /// </summary>
    public long? OutboundRecordId { get; set; }

    /// <summary>
    /// 领料支数
    /// </summary>
    public int InputQuantity { get; set; }

    /// <summary>
    /// 领料重量(kg)
    /// </summary>
    public decimal InputWeight { get; set; }

    // ========== 来源批次快照（创建/编辑时从关联库存批次复制，用于合并投料明细追溯展示，不实时 JOIN 仓库） ==========

    /// <summary>
    /// 来源批号快照（仓库投料 = 入库号；原批次拆分 = 源生产批号）
    /// </summary>
    public string? SnapshotInventoryBatchNo { get; set; }

    /// <summary>
    /// 炉号快照
    /// </summary>
    public string? SnapshotHeatNo { get; set; }

    /// <summary>
    /// 工厂牌号快照
    /// </summary>
    public string? SnapshotPlantGrade { get; set; }

    /// <summary>
    /// 规格快照
    /// </summary>
    public string? SnapshotSpecification { get; set; }

    /// <summary>
    /// 原料形态快照（MaterialForm 枚举字符串）
    /// </summary>
    public string? SnapshotMaterialForm { get; set; }

    /// <summary>
    /// 原料质量等级快照（QualityStatus 枚举字符串）
    /// </summary>
    public string? SnapshotQualityStatus { get; set; }

    /// <summary>
    /// 来料单位快照
    /// </summary>
    public string? SnapshotSourceName { get; set; }

    /// <summary>
    /// 仓库名称快照
    /// </summary>
    public string? SnapshotWarehouseName { get; set; }

    // ========== 导航属性 ==========

    public ProductionBatch ProductionBatch { get; set; } = null!;

    /// <summary>
    /// 库存批次导航（仓库投料行有值，拆分行 = null）
    /// </summary>
    public InventoryBatch? InventoryBatch { get; set; }

    /// <summary>
    /// 出库记录导航属性
    /// </summary>
    public OutboundRecord? OutboundRecord { get; set; }

    /// <summary>
    /// 对外加工台账批次导航（对外加工投料行有值）
    /// </summary>
    public EntrustedInventoryBatch? EntrustedInventoryBatch { get; set; }

    /// <summary>
    /// 对外加工出库记录导航（对外加工投料行有值）
    /// </summary>
    public EntrustedOutboundRecord? EntrustedOutboundRecord { get; set; }
}
