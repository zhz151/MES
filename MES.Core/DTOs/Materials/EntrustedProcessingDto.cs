using MES.Core.Enums;
using System.Text.Json.Serialization;

namespace MES.Core.DTOs.Materials;

/// <summary>
/// 对外加工列表 DTO（扁平单表，单号 + 项次）。
/// 本期仅登记与加工费计价；仓库联动/完成判定暂缓。
/// </summary>
public class EntrustedProcessingDto
{
    public int Id { get; set; }

    /// <summary>加工单号（JG+yyMMdd+2位流水；同一登记多行共享）</summary>
    public string OrderNo { get; set; } = null!;

    /// <summary>项次（同一单号下 1 起递增）</summary>
    public int Sequence { get; set; }

    /// <summary>对外加工单号（纯计算：单号-项次，如 JG26112701-01）</summary>
    public string FullOrderNo => $"{OrderNo}-{Sequence:D2}";

    public int CustomerId { get; set; }

    /// <summary>委托客户名称（客户简称快照）</summary>
    public string CustomerName { get; set; } = "";

    public DateTime RegisterDate { get; set; }

    public DateTime? RequireDeliveryDate { get; set; }

    // ========== 来料 ==========

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MaterialForm IncomingMaterialForm { get; set; }

    /// <summary>标准牌号（对外口径，必填）</summary>
    public string? IncomingStandardGrade { get; set; }

    /// <summary>工厂牌号（内部口径，留空时按标准牌号自动带出）</summary>
    public string? IncomingPlantGrade { get; set; }

    public string IncomingSpecification { get; set; } = null!;

    /// <summary>单据来料支数（对方送货单数量，仅登记参考）</summary>
    public int IncomingQuantity { get; set; }

    /// <summary>单据来料重量(kg)（对方送货单数量，仅登记参考）</summary>
    public decimal IncomingWeight { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeliveryState? IncomingManufacturingStatus { get; set; }

    public string? IncomingManufacturingStatusAppendix { get; set; }

    public string? ProcessContent { get; set; }

    // ========== 交付 ==========

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MaterialForm? DeliveryMaterialForm { get; set; }

    public string? DeliverySpecification { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeliveryState? DeliveryManufacturingStatus { get; set; }

    public string? DeliveryManufacturingStatusAppendix { get; set; }

    /// <summary>要求交付率（百分比，1 位小数）</summary>
    public decimal RequiredDeliveryRate { get; set; }

    // ========== 计价 ==========

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PricingUnit? PricingUnit { get; set; }

    public decimal? UnitPrice { get; set; }

    /// <summary>估算总价（纯计算：单价 × 来料量；元/米因无米数恒为空）</summary>
    public decimal? TotalAmount
    {
        get
        {
            if (!PricingUnit.HasValue || !UnitPrice.HasValue) return null;
            decimal? basis = PricingUnit.Value switch
            {
                MES.Core.Enums.PricingUnit.PerKg => (decimal?)IncomingWeight,
                MES.Core.Enums.PricingUnit.PerPiece => (decimal?)IncomingQuantity,
                _ => (decimal?)null
            };
            if (basis is not decimal b) return null;
            return decimal.Round(UnitPrice.Value * b, 2, MidpointRounding.AwayFromZero);
        }
    }

    // ========== 派生量（实时聚合，非存储字段） ==========

    /// <summary>入原料库截止日（来料区入库日期最近一笔）</summary>
    public DateTime? LastRawInboundDate { get; set; }

    /// <summary>实收来料支数（来料区初始入库支数累计，不扣减未加工退货）</summary>
    public int ReceivedIncomingQuantity { get; set; }

    /// <summary>实收来料重量(kg)（来料区初始入库重量累计，不扣减未加工退货；实时入库率分母）</summary>
    public decimal ReceivedIncomingWeight { get; set; }

    /// <summary>入成库截止日（成品区入库日期最近一笔，含未加工转入）</summary>
    public DateTime? LastFinishedInboundDate { get; set; }

    /// <summary>加工品支数（成品区入库中交付四要素匹配的支数）</summary>
    public int TargetFinishedQuantity { get; set; }

    /// <summary>加工品重量(kg)</summary>
    public decimal TargetFinishedWeight { get; set; }

    /// <summary>余次料支数（成品区入库中既不符合加工品也不符合来料四要素的支数）</summary>
    public int NonTargetFinishedQuantity { get; set; }

    /// <summary>余次料重量(kg)</summary>
    public decimal NonTargetFinishedWeight { get; set; }

    /// <summary>待退货料支数（未加工转入累计 + 本厂产检中来料四要素匹配的待退货原料）</summary>
    public int PendingReturnQuantity { get; set; }

    /// <summary>待退货料重量(kg)</summary>
    public decimal PendingReturnWeight { get; set; }

    /// <summary>实时入库率(%) =（加工品重量 + 余次料重量 + 待退货料重量）÷ 实收来料重量 × 100；无实收来料时为 null</summary>
    public decimal? RealtimeInboundRate { get; set; }

    /// <summary>出成库截止日（成品区出库日期最近一笔，含三种出库类型）</summary>
    public DateTime? LastFinishedOutboundDate { get; set; }

    /// <summary>交付加工品支数（成品区「交付加工品」出库累计）</summary>
    public int DeliveredFinishedQuantity { get; set; }

    /// <summary>交付加工品重量(kg)</summary>
    public decimal DeliveredFinishedWeight { get; set; }

    /// <summary>余次料出库支数（成品区「余次料出库」累计）</summary>
    public int RemainderOutboundQuantity { get; set; }

    /// <summary>余次料出库重量(kg)</summary>
    public decimal RemainderOutboundWeight { get; set; }

    /// <summary>未加工退货支数（「未加工退货」出库累计）</summary>
    public int UnprocessedReturnQuantity { get; set; }

    /// <summary>未加工退货重量(kg)</summary>
    public decimal UnprocessedReturnWeight { get; set; }

    // ========== 状态 ==========

    /// <summary>状态（派生四档：已登记/加工中/完成存疑/已完成，不读库存储值）</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EntrustedProcessingStatus Status { get; set; }

    public bool IsForceCompleted { get; set; }

    public string? Remark { get; set; }

    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }
}

/// <summary>
/// 对外加工列表 批量新建请求：同一次登记 = 一个单号 + 多项次。
/// 表头字段（委托客户/登记日期）写入每一行；要求交付日期/备注为项次级。
/// </summary>
public class CreateEntrustedProcessingBatchRequest
{
    public int CustomerId { get; set; }
    public DateTime RegisterDate { get; set; }

    /// <summary>明细行（项次按列表顺序自动编号 1..N）</summary>
    public List<CreateEntrustedProcessingItemRequest> Items { get; set; } = new();
}

/// <summary>对外加工列表 批量新建的明细行。</summary>
public class CreateEntrustedProcessingItemRequest
{
    /// <summary>项次 Id（新建时忽略；整单更新时 &gt;0 更新既有项次，=0 新增项次）</summary>
    public int Id { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MaterialForm IncomingMaterialForm { get; set; }

    /// <summary>标准牌号（对外口径，必填）</summary>
    public string? IncomingStandardGrade { get; set; }

    /// <summary>工厂牌号（内部口径，留空时按标准牌号自动带出）</summary>
    public string? IncomingPlantGrade { get; set; }

    public string IncomingSpecification { get; set; } = null!;

    /// <summary>单据来料支数（对方送货单数量，仅登记参考）</summary>
    public int IncomingQuantity { get; set; }

    /// <summary>单据来料重量(kg)（对方送货单数量，仅登记参考）</summary>
    public decimal IncomingWeight { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeliveryState? IncomingManufacturingStatus { get; set; }

    public string? IncomingManufacturingStatusAppendix { get; set; }

    public string? ProcessContent { get; set; }

    /// <summary>备注（项次级）</summary>
    public string? Remark { get; set; }

    /// <summary>要求交付日期（项次级）</summary>
    public DateTime? RequireDeliveryDate { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MaterialForm? DeliveryMaterialForm { get; set; }

    public string? DeliverySpecification { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeliveryState? DeliveryManufacturingStatus { get; set; }

    public string? DeliveryManufacturingStatusAppendix { get; set; }

    /// <summary>要求交付率（百分比，1 位小数）</summary>
    public decimal RequiredDeliveryRate { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PricingUnit? PricingUnit { get; set; }

    public decimal? UnitPrice { get; set; }
}

/// <summary>
/// 对外加工列表 整单更新请求：按单号定位整单，全量对齐项次。
/// Items 中 Id&gt;0 为更新既有项次、Id=0 为新增项次；未出现在 Items 的既有项次将被删除；
/// 项次按列表顺序重排 1..N。
/// </summary>
public class UpdateEntrustedProcessingBatchRequest
{
    /// <summary>加工单号（定位整单）</summary>
    public string OrderNo { get; set; } = null!;

    public int CustomerId { get; set; }

    public DateTime RegisterDate { get; set; }

    public List<CreateEntrustedProcessingItemRequest> Items { get; set; } = new();
}
