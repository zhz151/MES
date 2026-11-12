using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 投料来源明细请求项（仓库投料 / 原批次拆分）
/// </summary>
public class SourceBatchItemRequest
{
    /// <summary>
    /// 行来源类型：Warehouse=仓库投料（库存批次）/ SplitFromNumber=原批次拆分（源生产批次）
    /// </summary>
    public BatchInputType SourceType { get; set; } = BatchInputType.Warehouse;

    /// <summary>
    /// 关联库存批次ID（仓库投料行必填；拆分行须留空）
    /// </summary>
    public int? InventoryBatchId { get; set; }

    /// <summary>
    /// 源生产批次ID（原批次拆分行必填；仓库投料行须留空）
    /// </summary>
    public int? SourceProductionBatchId { get; set; }

    /// <summary>
    /// 关联出库记录ID（按出库记录粒度跟踪消耗；可空=向后兼容）
    /// </summary>
    public long? OutboundRecordId { get; set; }

    /// <summary>
    /// 领料支数
    /// </summary>
    [Range(1, int.MaxValue, ErrorMessage = "领料支数必须大于0")]
    public int InputQuantity { get; set; }

    /// <summary>
    /// 领料重量(kg)
    /// </summary>
    [Range(0.001, double.MaxValue, ErrorMessage = "领料重量必须大于0")]
    public decimal InputWeight { get; set; }
}
