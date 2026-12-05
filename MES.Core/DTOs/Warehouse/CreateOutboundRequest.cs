using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Core.DTOs.Warehouse;

/// <summary>
/// 出库请求
/// </summary>
public class CreateOutboundRequest
{
    [Required(ErrorMessage = "批次不能为空")]
    public int InventoryBatchId { get; set; }

    [Required(ErrorMessage = "出库类型不能为空")]
    public OutboundType OutboundType { get; set; }

    public string? WorkOrderNo { get; set; }

    /// <summary>
    /// 领用去向（仅生产领料出库使用）
    /// </summary>
    public OutboundUsageDestination? UsageDestination { get; set; }

    public string? ReturnSourceInventoryBatchNo { get; set; }
    public string? SourceOrderNo { get; set; }
    public string? TargetCompany { get; set; }

    /// <summary>
    /// 目标仓库（仅免检转出使用：订单成品区 / 备料成品区；其它出库类型留空）
    /// </summary>
    public int? TargetWarehouseId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "出库支数必须大于0")]
    public int OutboundQuantity { get; set; }

    [Range(0, double.MaxValue, ErrorMessage = "出库重量必须大于等于0")]
    public decimal OutboundWeight { get; set; }

    /// <summary>
    /// 出库米数（仅成品库使用）
    /// </summary>
    public decimal? OutboundMeters { get; set; }

    [Required(ErrorMessage = "出库日期不能为空")]
    public DateTime OutboundDate { get; set; }

    public string? Remark { get; set; }
}
