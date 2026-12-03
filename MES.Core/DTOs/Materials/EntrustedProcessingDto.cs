using MES.Core.Enums;
using System.Text.Json.Serialization;

namespace MES.Core.DTOs.Materials;

/// <summary>
/// 受托加工登记 DTO（扁平单表，单号 + 项次）。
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

    public int IncomingQuantity { get; set; }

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

    public int DeliveryQuantity { get; set; }

    public decimal DeliveryWeight { get; set; }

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

    /// <summary>实收来料支数（原料区初始入库支数 − 未加工退货支数）</summary>
    public int ReceivedIncomingQuantity { get; set; }

    /// <summary>实收来料重量(kg)（原料区初始入库重量 − 未加工退货重量；实时入库率分母）</summary>
    public decimal ReceivedIncomingWeight { get; set; }

    /// <summary>入库目标品支数（成品区入库中「形态+规格+制造状态+制态附录」四要素与交付要求全等的支数）</summary>
    public int TargetFinishedQuantity { get; set; }

    /// <summary>入库目标品重量(kg)</summary>
    public decimal TargetFinishedWeight { get; set; }

    /// <summary>入库非目标品支数（成品区入库中与交付要求不全等的支数）</summary>
    public int NonTargetFinishedQuantity { get; set; }

    /// <summary>入库非目标品重量(kg)</summary>
    public decimal NonTargetFinishedWeight { get; set; }

    /// <summary>实时入库率(%) =（目标品重量 + 非目标品重量）÷ 实收来料重量 × 100；无实收来料时为 null</summary>
    public decimal? RealtimeInboundRate { get; set; }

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
/// 受托加工登记 批量新建请求：同一次登记 = 一个单号 + 多项次。
/// 表头字段（委托客户/登记日期）写入每一行；要求交付日期/备注为项次级。
/// </summary>
public class CreateEntrustedProcessingBatchRequest
{
    public int CustomerId { get; set; }
    public DateTime RegisterDate { get; set; }

    /// <summary>明细行（项次按列表顺序自动编号 1..N）</summary>
    public List<CreateEntrustedProcessingItemRequest> Items { get; set; } = new();
}

/// <summary>受托加工登记 批量新建的明细行。</summary>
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

    public int IncomingQuantity { get; set; }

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

    public int DeliveryQuantity { get; set; }

    public decimal DeliveryWeight { get; set; }

    /// <summary>要求交付率（百分比，1 位小数）</summary>
    public decimal RequiredDeliveryRate { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PricingUnit? PricingUnit { get; set; }

    public decimal? UnitPrice { get; set; }
}

/// <summary>
/// 受托加工登记 整单更新请求：按单号定位整单，全量对齐项次。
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
