using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.WorkOrder;

/// <summary>
/// 工单列表项 DTO（精简版，仅含 WorkOrder 实体字段，不含用料计划聚合数据）
/// </summary>
public class WorkOrderListItemDto
{
    public int Id { get; set; }
    public string WorkOrderNo { get; set; } = null!;
    public string SalesOrderNo { get; set; } = null!;
    /// <summary>合项次（项次表达式，如 1~3 / 11,14~15）</summary>
    public string CombinedItemNos { get; set; } = string.Empty;
    public DateTime SignDate { get; set; }
    public string Salesman { get; set; } = null!;
    public string? CustomerShortName { get; set; }
    public DateTime DeliveryDate { get; set; }
    public bool DelayPenalty { get; set; }
    public SettlementMethod SettlementMethod { get; set; }
    public string? StandardGrade { get; set; }
    public string PlantGrade { get; set; } = null!;
    public PipeManufacturingType PipeManufacturingType { get; set; }
    public string Specification { get; set; } = null!;
    public LengthStatus LengthStatus { get; set; }
    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }
    public int TotalQuantity { get; set; }
    public decimal TotalWeight { get; set; }
    public DeliveryState DeliveryState { get; set; }
    public string? DeliveryStateAppendix { get; set; }
    public WallThicknessType WallThicknessType { get; set; }
    public int TotalItemCount { get; set; }
    public WorkOrderStatus Status { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedTime { get; set; }
    public string UpdatedBy { get; set; } = "";
    public DateTimeOffset UpdatedTime { get; set; }
}
