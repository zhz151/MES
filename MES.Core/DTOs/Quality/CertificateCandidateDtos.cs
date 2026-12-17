using MES.Core.Enums;
using MES.Core.Models;

namespace MES.Core.DTOs.Quality;

/// <summary>
/// 质量证明书新建 — 库存候选行（数据源：订单成品区 FG 的剩余库存）
/// </summary>
public class CertificateInventoryCandidateDto
{
    /// <summary>库存批次 Id</summary>
    public int Id { get; set; }

    /// <summary>入库号</summary>
    public string InventoryBatchNo { get; set; } = null!;

    /// <summary>入库日期</summary>
    public DateTime InboundDate { get; set; }

    /// <summary>来源类型（InboundSource 字典 Key）</summary>
    public string? InboundSource { get; set; }

    /// <summary>成品归属（实时推导，不落库）</summary>
    public OrderMatch? OrderMatch { get; set; }

    /// <summary>订单号</summary>
    public string? SalesOrderNo { get; set; }

    /// <summary>工单号</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>客户简称</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>生产批号（含回退链解析）</summary>
    public string? ProductionBatchNo { get; set; }

    /// <summary>炉号（含回退链解析）</summary>
    public string? HeatNo { get; set; }

    /// <summary>交货状态（取工单）</summary>
    public DeliveryState? DeliveryStatus { get; set; }

    /// <summary>交态附录（取工单）</summary>
    public string? DeliveryStateAppendix { get; set; }

    /// <summary>标准牌号</summary>
    public string? StandardGrade { get; set; }

    /// <summary>产品标准</summary>
    public string? ProductStandard { get; set; }

    /// <summary>规格</summary>
    public string? Specification { get; set; }

    /// <summary>长度状态</summary>
    public LengthStatus? LengthStatus { get; set; }

    /// <summary>最小长度(mm)</summary>
    public decimal? MinLength { get; set; }

    /// <summary>最大长度(mm)</summary>
    public decimal? MaxLength { get; set; }

    /// <summary>剩余支数</summary>
    public int RemainingQuantity { get; set; }

    /// <summary>剩余重量(kg)</summary>
    public decimal RemainingWeight { get; set; }

    /// <summary>剩余米数</summary>
    public decimal? RemainingMeters { get; set; }
}

/// <summary>
/// 质量证明书新建 — 出库候选行（数据源：订单成品区 FG 的全部出库类型记录）
/// </summary>
public class CertificateOutboundCandidateDto
{
    /// <summary>出库号（OutboundRecord.Id）</summary>
    public long OutboundId { get; set; }

    /// <summary>入库号（源库存批次）</summary>
    public string? InventoryBatchNo { get; set; }

    /// <summary>出库日期</summary>
    public DateTime OutboundDate { get; set; }

    /// <summary>出库类型</summary>
    public OutboundType OutboundType { get; set; }

    /// <summary>成品归属（实时推导，不落库）</summary>
    public OrderMatch? OrderMatch { get; set; }

    /// <summary>订单号</summary>
    public string? SalesOrderNo { get; set; }

    /// <summary>工单号（出库记录优先，空则回退源批工单号）</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>客户简称</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>生产批号（含回退链解析）</summary>
    public string? ProductionBatchNo { get; set; }

    /// <summary>炉号（含回退链解析）</summary>
    public string? HeatNo { get; set; }

    /// <summary>交货状态（取工单）</summary>
    public DeliveryState? DeliveryStatus { get; set; }

    /// <summary>交态附录（取工单）</summary>
    public string? DeliveryStateAppendix { get; set; }

    /// <summary>标准牌号</summary>
    public string? StandardGrade { get; set; }

    /// <summary>产品标准</summary>
    public string? ProductStandard { get; set; }

    /// <summary>规格</summary>
    public string? Specification { get; set; }

    /// <summary>长度状态</summary>
    public LengthStatus? LengthStatus { get; set; }

    /// <summary>最小长度(mm)</summary>
    public decimal? MinLength { get; set; }

    /// <summary>最大长度(mm)</summary>
    public decimal? MaxLength { get; set; }

    /// <summary>出库支数</summary>
    public int OutboundQuantity { get; set; }

    /// <summary>出库重量(kg)</summary>
    public decimal OutboundWeight { get; set; }

    /// <summary>出库米数</summary>
    public decimal? OutboundMeters { get; set; }
}

/// <summary>
/// 质量证明书候选查询参数（在通用 QueryParams 基础上补充出库日期区间）
/// </summary>
public class CertificateCandidateQueryParams : QueryParams
{
    /// <summary>出库日期范围筛选-开始（仅出库候选使用）</summary>
    public DateTime? OutboundDateFrom { get; set; }

    /// <summary>出库日期范围筛选-结束（仅出库候选使用，闭区间含结束日）</summary>
    public DateTime? OutboundDateTo { get; set; }
}

/// <summary>
/// 质量证明书新建 — 组装草稿请求（选中候选行 → 自动填充一次）
/// </summary>
public class CertificateDraftRequest
{
    /// <summary>来源类型：Inventory=成品库存 / Outbound=已发货成品</summary>
    public string SourceType { get; set; } = "Inventory";

    /// <summary>选中的库存批次 Id 列表（SourceType=Inventory）</summary>
    public List<int> InventoryBatchIds { get; set; } = new();

    /// <summary>选中的出库记录 Id 列表（SourceType=Outbound）</summary>
    public List<long> OutboundIds { get; set; } = new();
}

/// <summary>
/// 质量证明书新建草稿（进入编辑页时自动填充一次的证书头 + 子项仓库信息）
/// </summary>
public class CertificateDraftDto
{
    public string OrderNo { get; set; } = string.Empty;
    public string? WorkOrderNo { get; set; }
    public string? CustomerName { get; set; }
    public string? ProductStandard { get; set; }
    public string? ProductName { get; set; }
    public DeliveryState? DeliveryStatus { get; set; }
    public string? DeliveryStateAppendix { get; set; }
    public string? Remark { get; set; }
    public List<CertificateItemDto> Items { get; set; } = new();
}
