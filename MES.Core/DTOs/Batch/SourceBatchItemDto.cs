using MES.Core.Enums;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 投料来源明细显示 DTO（仓库投料 / 原批次拆分）
/// </summary>
public class SourceBatchItemDto
{
    /// <summary>
    /// 行来源类型：Warehouse=仓库投料 / SplitFromNumber=原批次拆分 / EntrustedProcessing=对外加工投料
    /// </summary>
    public BatchInputType SourceType { get; set; } = BatchInputType.Warehouse;

    /// <summary>
    /// 关联库存批次ID（仓库投料行有值；拆分行/对外加工行 = null）
    /// </summary>
    public int? InventoryBatchId { get; set; }

    /// <summary>
    /// 源生产批次ID（原批次拆分行有值；仓库投料行/对外加工行 = null）
    /// </summary>
    public int? SourceProductionBatchId { get; set; }

    /// <summary>
    /// 关联受托加工库台账批次ID（对外加工投料行有值；其它类型 = null）
    /// </summary>
    public int? EntrustedInventoryBatchId { get; set; }

    /// <summary>
    /// 关联对外加工出库记录ID（对外加工投料行有值：领用的「对外料投产」出库记录）
    /// </summary>
    public int? EntrustedOutboundRecordId { get; set; }

    /// <summary>
    /// 关联出库记录ID
    /// </summary>
    public long? OutboundRecordId { get; set; }

    /// <summary>
    /// 来源批号（仓库投料 = 入库号；原批次拆分 = 源生产批号）
    /// </summary>
    public string InventoryBatchNo { get; set; } = null!;

    /// <summary>
    /// 炉号
    /// </summary>
    public string? HeatNo { get; set; }

    /// <summary>
    /// 工厂牌号
    /// </summary>
    public string? PlantGrade { get; set; }

    /// <summary>
    /// 规格
    /// </summary>
    public string? Specification { get; set; }

    /// <summary>
    /// 原料类型
    /// </summary>
    public MaterialForm? MaterialType { get; set; }

    /// <summary>
    /// 来料单位
    /// </summary>
    public string? SourceName { get; set; }

    /// <summary>
    /// 仓库名称（拆分行 = null）
    /// </summary>
    public string? WarehouseName { get; set; }

    /// <summary>
    /// 领料支数
    /// </summary>
    public int InputQuantity { get; set; }

    /// <summary>
    /// 领料重量(kg)
    /// </summary>
    public decimal InputWeight { get; set; }
}
