using MES.Core.Enums;
using System.Text.Json.Serialization;

namespace MES.Core.DTOs.Materials;

/// <summary>
/// 受托加工库台账 DTO（一张台账表，<see cref="Stage"/> 区分来料区/成品区）。
/// 来料绑受托加工单（<see cref="OrderNo"/> + <see cref="Sequence"/>）做对账。
/// </summary>
public class EntrustedInventoryDto
{
    public int Id { get; set; }

    /// <summary>台账自有编号（DW+yyMMdd+3位流水）</summary>
    public string EntrustedBatchNo { get; set; } = "";

    /// <summary>库区（来料区/成品区）</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EntrustedInventoryStage Stage { get; set; }

    /// <summary>入库类型（来料区固定客户来料；成品区本厂产检/未加工转入）</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EntrustedInboundType? InboundType { get; set; }

    public int CustomerId { get; set; }

    /// <summary>委托客户名称（客户简称快照）</summary>
    public string CustomerName { get; set; } = "";

    /// <summary>受托加工单号（JG+yyMMdd+2位流水）</summary>
    public string OrderNo { get; set; } = "";

    /// <summary>项次</summary>
    public int Sequence { get; set; }

    /// <summary>对外加工单号（纯计算：单号-项次，如 JG26112701-01）</summary>
    public string FullOrderNo => $"{OrderNo}-{Sequence:D2}";

    /// <summary>生产批号（成品行有值；原料行=null）</summary>
    public string? ProcessingBatchNo { get; set; }

    /// <summary>成品包装编号（成品行可选，选填；原料行=null）</summary>
    public string? PackagingNo { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MaterialForm MaterialForm { get; set; }

    /// <summary>标准牌号（对外口径）</summary>
    public string? StandardGrade { get; set; }

    /// <summary>工厂牌号（内部口径，由标准牌号带出）</summary>
    public string? PlantGrade { get; set; }

    public string Specification { get; set; } = "";

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeliveryState? ManufacturingStatus { get; set; }

    public string? ManufacturingStatusAppendix { get; set; }

    public int InitialQuantity { get; set; }

    public decimal InitialWeight { get; set; }

    public int RemainingQuantity { get; set; }

    public decimal RemainingWeight { get; set; }

    public DateTime InboundDate { get; set; }

    public string? Remark { get; set; }

    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }
}

/// <summary>
/// 受托加工库台账 出库记录 DTO（原料生产出库 / 成品交付出库）。
/// </summary>
public class EntrustedOutboundRecordDto
{
    public int Id { get; set; }

    public int EntrustedInventoryBatchId { get; set; }

    /// <summary>台账编号（出库历史展示用）</summary>
    public string EntrustedBatchNo { get; set; } = "";

    /// <summary>库区（来料区/成品区）</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EntrustedInventoryStage Stage { get; set; }

    /// <summary>加工单号（单号-项次）</summary>
    public string FullOrderNo { get; set; } = "";

    /// <summary>委托客户名称（客户简称快照，来自台账批次）</summary>
    public string? CustomerName { get; set; }

    /// <summary>入库类型（成品区台账有值；来自台账批次）</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EntrustedInboundType? InboundType { get; set; }

    /// <summary>来料形态（来自台账批次）</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MaterialForm MaterialForm { get; set; }

    /// <summary>标准牌号（对外口径，来自台账批次）</summary>
    public string? StandardGrade { get; set; }

    /// <summary>规格（来自台账批次）</summary>
    public string Specification { get; set; } = "";

    /// <summary>制造状态（来自台账批次）</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeliveryState? ManufacturingStatus { get; set; }

    /// <summary>生产批号（成品行有值）</summary>
    public string? ProcessingBatchNo { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EntrustedOutboundType OutboundType { get; set; }

    /// <summary>受托加工单号（对账冗余快照）</summary>
    public string OrderNo { get; set; } = "";

    public int OutboundQuantity { get; set; }

    public decimal OutboundWeight { get; set; }

    public DateTime OutboundDate { get; set; }

    public string? OperatorName { get; set; }

    public string? Remark { get; set; }

    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
}

/// <summary>
/// 对外原料进库请求（Stage=Raw）。委托客户/来料缺省值由受托加工单（OrderNo+Sequence）推导。
/// </summary>
public class CreateEntrustedRawInboundRequest
{
    /// <summary>受托加工单号</summary>
    public string OrderNo { get; set; } = null!;

    /// <summary>项次</summary>
    public int Sequence { get; set; }

    /// <summary>来料形态（缺省取受托加工单来料形态）</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MaterialForm? MaterialForm { get; set; }

    /// <summary>来料标准牌号（缺省取受托加工单来料标准牌号）</summary>
    public string? StandardGrade { get; set; }

    /// <summary>来料钢种（工厂牌号，缺省按标准牌号或受托加工单带出）</summary>
    public string? PlantGrade { get; set; }

    /// <summary>来料规格（缺省取受托加工单来料规格）</summary>
    public string? Specification { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeliveryState? ManufacturingStatus { get; set; }

    public string? ManufacturingStatusAppendix { get; set; }

    /// <summary>来料支数</summary>
    public int InitialQuantity { get; set; }

    /// <summary>来料重量(kg)</summary>
    public decimal InitialWeight { get; set; }

    public DateTime InboundDate { get; set; }

    public string? Remark { get; set; }
}

/// <summary>
/// 受托加工库成品入库请求（Stage=Finished，按生产批号入库）。
/// </summary>
public class CreateEntrustedFinishedInboundRequest
{
    /// <summary>受托加工单号</summary>
    public string OrderNo { get; set; } = null!;

    /// <summary>项次</summary>
    public int Sequence { get; set; }

    /// <summary>生产批号（选填）</summary>
    public string? ProcessingBatchNo { get; set; }

    /// <summary>成品包装编号（选填；选中成品包装时由前端带出，用于与质量侧包装记录对账）</summary>
    public string? PackagingNo { get; set; }

    /// <summary>入库类型（仅成品区）：缺省=本厂产检；可选「未加工转入」。不接受「客户来料」「其它」（其它已下线）。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EntrustedInboundType? InboundType { get; set; }

    /// <summary>物料形态（缺省继承受托加工单交付形态，可改）</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MaterialForm? MaterialForm { get; set; }

    /// <summary>标准牌号（缺省继承受托加工单来料标准牌号，可改）</summary>
    public string? StandardGrade { get; set; }

    /// <summary>工厂牌号（缺省继承受托加工单来料工厂牌号，可改）</summary>
    public string? PlantGrade { get; set; }

    /// <summary>规格（缺省继承受托加工单交付规格，可改）</summary>
    public string? Specification { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeliveryState? ManufacturingStatus { get; set; }

    public string? ManufacturingStatusAppendix { get; set; }

    public int InitialQuantity { get; set; }

    public decimal InitialWeight { get; set; }

    public DateTime InboundDate { get; set; }

    public string? Remark { get; set; }
}

/// <summary>
/// 成品区出库请求（对成品区台账批次扣减并回写受托加工单状态）。
/// 支持出库类型：交付加工品（默认）/ 余次料出库 / 未加工退货。
/// </summary>
public class CreateEntrustedDeliveryRequest
{
    /// <summary>成品区台账批次Id</summary>
    public int EntrustedInventoryBatchId { get; set; }

    /// <summary>出库类型：缺省=交付加工品；可选「余次料出库」「未加工退货」。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EntrustedOutboundType? OutboundType { get; set; }

    public int OutboundQuantity { get; set; }

    public decimal OutboundWeight { get; set; }

    public DateTime OutboundDate { get; set; }

    public string? OperatorName { get; set; }

    public string? Remark { get; set; }
}

/// <summary>
/// 对外原料生产出库请求（库存列表批量出库，服务端自管事务落库）。
/// 与成品交付对称：扣减来料区台账批次结余并生成 RawIssue 出库记录。
/// </summary>
public class CreateEntrustedRawIssueRequest
{
    /// <summary>来料区台账批次Id</summary>
    public int EntrustedInventoryBatchId { get; set; }

    /// <summary>出库类型：缺省=对外料投产；可选「未加工转库」。不接受成品区出库类型。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EntrustedOutboundType? OutboundType { get; set; }

    public int OutboundQuantity { get; set; }

    public decimal OutboundWeight { get; set; }

    public DateTime OutboundDate { get; set; }

    public string? OperatorName { get; set; }

    public string? Remark { get; set; }
}

/// <summary>
/// 对外加工出库记录更正请求（出库历史内联更正）。
/// 可更正支数/重量/日期/备注；出库类型与所属台账批次不可改。
/// 支数/重量变更按 delta 回补台账结余，且不得使结余为负。
/// </summary>
public class UpdateEntrustedOutboundRequest
{
    public int OutboundQuantity { get; set; }

    public decimal OutboundWeight { get; set; }

    public DateTime OutboundDate { get; set; }

    public string? OperatorName { get; set; }

    public string? Remark { get; set; }
}

/// <summary>
/// 受托加工库台账批次更正请求（入库历史内联更正）。
/// 仅更正物料/数量/日期等可维护字段；台账编号与受托加工单关联不可改。
/// 剩余量由服务端按「原入库量 − 已出库量」重算，故入库量不得小于已出库量。
/// </summary>
public class UpdateEntrustedBatchRequest
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MaterialForm MaterialForm { get; set; }

    public string? StandardGrade { get; set; }

    public string? PlantGrade { get; set; }

    public string? Specification { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeliveryState? ManufacturingStatus { get; set; }

    public string? ManufacturingStatusAppendix { get; set; }

    /// <summary>生产批号（成品区选填，来料区忽略）</summary>
    public string? ProcessingBatchNo { get; set; }

    /// <summary>成品包装编号（选填，成品区可更正；来料区忽略）</summary>
    public string? PackagingNo { get; set; }

    public int InitialQuantity { get; set; }

    public decimal InitialWeight { get; set; }

    public DateTime InboundDate { get; set; }

    public string? Remark { get; set; }
}

/// <summary>
/// 受托加工单行（按「加工单号」如 JG26112701-01 查出的来料/交付缺省值），供台账录入自动填充。
/// </summary>
public class EntrustedOrderLineDto
{
    /// <summary>受托加工单号（JG+yyMMdd+2位流水）</summary>
    public string OrderNo { get; set; } = "";

    /// <summary>项次</summary>
    public int Sequence { get; set; }

    /// <summary>对外加工单号（单号-项次）</summary>
    public string FullOrderNo => $"{OrderNo}-{Sequence:D2}";

    public int CustomerId { get; set; }

    /// <summary>委托客户名称（客户简称快照）</summary>
    public string? CustomerName { get; set; }

    // ===== 来料缺省 =====
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MaterialForm IncomingMaterialForm { get; set; }

    public string? IncomingStandardGrade { get; set; }

    public string? IncomingPlantGrade { get; set; }

    public string IncomingSpecification { get; set; } = "";

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeliveryState? IncomingManufacturingStatus { get; set; }

    public string? IncomingManufacturingStatusAppendix { get; set; }

    // ===== 交付缺省 =====
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MaterialForm? DeliveryMaterialForm { get; set; }

    public string? DeliverySpecification { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeliveryState? DeliveryManufacturingStatus { get; set; }

    public string? DeliveryManufacturingStatusAppendix { get; set; }
}

/// <summary>
/// 生产批次查询结果（受托加工库成品入库「本厂产检」按生产批号自动带出）。
/// 用于：① 由生产批号取加工单号（再据此取受托加工单交付字段）；
/// ② 返回该批次「普通入库」日期（用于回填入库日期）；③ 标记批次是否含普通入库工段。
/// </summary>
public class EntrustedProductionBatchDto
{
    public string ProductionBatchNo { get; set; } = "";

    /// <summary>加工单号（对外加工批次专用；非对外加工批次为 null → 「本厂产检」直接拦截）</summary>
    public string? ProcessingOrderNo { get; set; }

    /// <summary>客户简称快照</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>批次路线是否含「普通入库」工段（决定本次入库是否置批次为完成）</summary>
    public bool HasWarehouseSection { get; set; }

    /// <summary>该批次「普通入库」日期（已有台账入库日期优先，其次当前执行到入库工段的日期；无则 null）</summary>
    public DateTime? InboundDate { get; set; }
}

/// <summary>
/// 可领用的「对外料投产」出库记录（供生产批次开卡投料候选）。
/// 两段式：来料区先做「原料出库(对外料投产)」→ 建批时整笔引用该出库记录，不二次扣减/不新建记录。
/// </summary>
public class AvailableEntrustedRawIssueDto
{
    /// <summary>出库记录Id（投料明细反向引用的键）</summary>
    public int OutboundRecordId { get; set; }

    /// <summary>台账批次Id</summary>
    public int EntrustedInventoryBatchId { get; set; }

    /// <summary>台账编号</summary>
    public string EntrustedBatchNo { get; set; } = "";

    /// <summary>对外加工单号（单号-项次）</summary>
    public string FullOrderNo { get; set; } = "";

    /// <summary>委托客户名称（客户简称快照）</summary>
    public string? CustomerName { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MaterialForm MaterialForm { get; set; }

    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }

    /// <summary>名义规格</summary>
    public string Specification { get; set; } = "";

    /// <summary>出库日期</summary>
    public DateTime OutboundDate { get; set; }

    /// <summary>出库支数（= 领料支数，整笔领用）</summary>
    public int OutboundQuantity { get; set; }

    /// <summary>出库重量(kg)（= 领料重量，整笔领用）</summary>
    public decimal OutboundWeight { get; set; }
}
