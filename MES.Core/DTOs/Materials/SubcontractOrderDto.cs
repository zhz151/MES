using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.Materials;

public class SubcontractOrderDto
{
    public int Id { get; set; }
    public string OrderNo { get; set; } = null!;
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = null!;
    public DateTime OrderDate { get; set; }
    public string ProcessType { get; set; } = "Piercing";
    public SubcontractOrderStatus Status { get; set; }
    public bool IsForceCompleted { get; set; }
    public MaterialForm OutMaterialCategory { get; set; }
    /// <summary>标准牌号（只读计算字段，不落库；一律按 OutPlantGrade 查对照表）</summary>
    public string? StandardGrade { get; set; }
    public string OutPlantGrade { get; set; } = null!;
    public string OutSpecification { get; set; } = null!;
    public int OutQuantity { get; set; }
    public decimal OutWeight { get; set; }
    /// <summary>实发支数（仓库实际出库汇总）</summary>
    public int? ActualOutboundQuantity { get; set; }
    /// <summary>实发重量（仓库实际出库汇总）</summary>
    public decimal? ActualOutboundWeight { get; set; }
    public DateTime? ReturnDeadline { get; set; }
    /// <summary>要求回收率（百分比，1 位小数，如 96.5 表示 96.5%）</summary>
    public decimal RequiredRecoveryRate { get; set; }
    public int? InQuantity { get; set; }
    public decimal? InWeight { get; set; }
    /// <summary>退货量（支）：退货出库归集到委外单号级</summary>
    public int ReturnQuantity { get; set; }
    /// <summary>退货重量（kg）：退货出库归集到委外单号级</summary>
    public decimal ReturnWeight { get; set; }
    /// <summary>圆棒未加工（支）：该单回收批中形态 = 发出形态的部分（未加工原料退回，不涉及子项）</summary>
    public int UnprocessedQuantity { get; set; }
    /// <summary>圆棒未加工（kg）：同上</summary>
    public decimal UnprocessedWeight { get; set; }
    /// <summary>荒管已回收（支）：总回收 − 圆棒未加工</summary>
    public int MachinedQuantity { get; set; }
    /// <summary>荒管已回收（kg）：总回收 − 圆棒未加工</summary>
    public decimal MachinedWeight { get; set; }
    public string? Remark { get; set; }
    /// <summary>计划金额合计（元）= Σ 明细 ProcessTotalAmount（按需求重量估出的落库值，仅作估算基数）</summary>
    public decimal? TotalAmount { get; set; }

    /// <summary>
    /// 实发比例（实发重量 ÷ 计划发出重量）；未实发或计划重量 ≤ 0 时按计划估算（= 1）。
    /// 2026-11-24：估算金额按实发重量折算，口径由此属性统一。
    /// </summary>
    public decimal EstimatedRatio =>
        ActualOutboundWeight is decimal w && w > 0m && OutWeight > 0m
            ? w / OutWeight
            : 1m;

    /// <summary>
    /// 估算金额（元）= 计划金额合计 × 实发比例（按实发重量折算；尚未出库时按计划重量估算）。
    /// </summary>
    public decimal? EstimatedAmount =>
        TotalAmount is decimal t
            ? decimal.Round(t * EstimatedRatio, 2, MidpointRounding.AwayFromZero)
            : null;
    public List<SubcontractReturnItemDto> ReturnItems { get; set; } = new();
    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }

    // ========== 工单来源字段（从 ReturnItems 首个 SourceWorkOrderNo 关联 WorkOrder 查询） ==========
    public string? SourceWorkOrderNo { get; set; }
    public string? WoSalesOrderNo { get; set; }
    public DateTime? WoSignDate { get; set; }
    public string? WoSalesman { get; set; }
    public string? CustomerShortName { get; set; }
    public DateTime? WoDeliveryDate { get; set; }
    public bool WoDelayPenalty { get; set; }
    public SettlementMethod? WoSettlementMethod { get; set; }
    public string? WoPlantGrade { get; set; }
    public string? WoSpecification { get; set; }
    public LengthStatus? WoLengthStatus { get; set; }
    public decimal? WoMaxLength { get; set; }
    public int? WoTotalQuantity { get; set; }
    public decimal? WoTotalWeight { get; set; }
    public DeliveryState? WoDeliveryState { get; set; }
    public string? WoDeliveryStateAppendix { get; set; }
    public int? WoTotalItemCount { get; set; }
}

public class SubcontractReturnItemDto
{
    public int Id { get; set; }
    public int SubcontractOrderId { get; set; }
    public int Sequence { get; set; }
    public MaterialForm MaterialCategory { get; set; }
    /// <summary>标准牌号（只读计算字段，不落库；按 PlantGrade 查对照表）</summary>
    public string? StandardGrade { get; set; }
    public string? PlantGrade { get; set; }
    public string ProcessSpecification { get; set; } = null!;
    public decimal? UnitWeight { get; set; }
    public int? RequiredQuantity { get; set; }
    public decimal? RequiredWeight { get; set; }
    public int? InputMultiple { get; set; }
    /// <summary>成材率(%)（非定尺族必填；定尺族不参与用料成品比）</summary>
    public decimal? YieldRate { get; set; }
    /// <summary>用料成品比(%)（不落库实时计算；无来源工单 → null 显示「-」）</summary>
    public decimal? MaterialPlanRate => PurchasePlanRatioHelper.ComputeMaterialPlanRate(
        RequiredQuantity, RequiredWeight, InputMultiple, YieldRate, WoLengthStatus, WoTotalQuantity, WoTotalWeight);
    public string? Remark { get; set; }
    public PricingUnit? PricingUnit { get; set; }
    public decimal? ProcessUnitPrice { get; set; }
    public decimal? ProcessTotalAmount { get; set; }
    public string? SourceWorkOrderNo { get; set; }

    // ========== 回收执行数据 ==========
    public int ReturnedQuantity { get; set; }
    public decimal ReturnedWeight { get; set; }
    /// <summary>退货量（支）：退货出库归集到序号级</summary>
    public int ReturnQuantity { get; set; }
    /// <summary>退货重量（kg）：退货出库归集到序号级</summary>
    public decimal ReturnWeight { get; set; }
    public SubcontractOrderStatus ProcessStatus { get; set; }
    public bool IsForceCompleted { get; set; }

    // ========== 工单来源字段（按每个SourceWorkOrderNo各自关联） ==========
    public string? WoSalesOrderNo { get; set; }
    public DateTime? WoSignDate { get; set; }
    public string? WoSalesman { get; set; }
    public string? CustomerShortName { get; set; }
    public DateTime? WoDeliveryDate { get; set; }
    public bool WoDelayPenalty { get; set; }
    public SettlementMethod? WoSettlementMethod { get; set; }
    public string? WoPlantGrade { get; set; }
    public string? WoSpecification { get; set; }
    public LengthStatus? WoLengthStatus { get; set; }
    public decimal? WoMaxLength { get; set; }
    public int? WoTotalQuantity { get; set; }
    public decimal? WoTotalWeight { get; set; }
    public DeliveryState? WoDeliveryState { get; set; }
    public string? WoDeliveryStateAppendix { get; set; }
    public int? WoTotalItemCount { get; set; }
}

public class CreateSubcontractOrderRequest
{
    public int SupplierId { get; set; }
    public DateTime OrderDate { get; set; }
    public string ProcessType { get; set; } = "Piercing";
    public MaterialForm OutMaterialCategory { get; set; }
    public string OutPlantGrade { get; set; } = null!;
    public string OutSpecification { get; set; } = null!;
    public int OutQuantity { get; set; }
    public decimal OutWeight { get; set; }
    public DateTime? ReturnDeadline { get; set; }
    /// <summary>要求回收率（百分比，1 位小数）</summary>
    public decimal RequiredRecoveryRate { get; set; }
    public string? Remark { get; set; }
    public List<CreateReturnItemRequest> ReturnItems { get; set; } = new();
}

public class CreateReturnItemRequest
{
    public MaterialForm MaterialCategory { get; set; }
    public string? PlantGrade { get; set; }
    public string ProcessSpecification { get; set; } = null!;
    public decimal? UnitWeight { get; set; }
    public int? RequiredQuantity { get; set; }
    public decimal? RequiredWeight { get; set; }
    public int? InputMultiple { get; set; }
    public decimal? YieldRate { get; set; }
    public string? Remark { get; set; }
    public PricingUnit? PricingUnit { get; set; }
    public decimal? ProcessUnitPrice { get; set; }
    public decimal? ProcessTotalAmount { get; set; }
    public string? SourceWorkOrderNo { get; set; }
    public bool IsForceCompleted { get; set; }
}

public class UpdateSubcontractOrderRequest
{
    public int SupplierId { get; set; }
    public string ProcessType { get; set; } = "Piercing";
    public MaterialForm OutMaterialCategory { get; set; }
    public string OutPlantGrade { get; set; } = null!;
    public string OutSpecification { get; set; } = null!;
    public int OutQuantity { get; set; }
    public decimal OutWeight { get; set; }
    public DateTime? ReturnDeadline { get; set; }
    /// <summary>要求回收率（百分比，1 位小数）</summary>
    public decimal RequiredRecoveryRate { get; set; }
    public string? Remark { get; set; }
    public List<CreateReturnItemRequest> ReturnItems { get; set; } = new();
}
