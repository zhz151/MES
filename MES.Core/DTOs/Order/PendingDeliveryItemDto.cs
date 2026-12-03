using MES.Core.Enums;

namespace MES.Core.DTOs.Order;

/// <summary>
/// 待发货订单成品 DTO — 成品库中可发货的库存项
/// </summary>
public class PendingDeliveryItemDto
{
    // ========== 仓库信息 ==========
    /// <summary>库存批次（仓库批次号）</summary>
    public string InventoryBatchNo { get; set; } = null!;
    /// <summary>物料形态（2026-11-16 阶段 6：原「物料」旧枚举改为三维）</summary>
    public MaterialForm? MaterialForm { get; set; }
    /// <summary>质量等级</summary>
    public QualityStatus? QualityStatus { get; set; }
    /// <summary>来源（字典 InboundSourceKey）</summary>
    public string InboundSource { get; set; } = null!;
    /// <summary>来料单位</summary>
    public string SourceName { get; set; } = null!;
    /// <summary>生产批号</summary>
    public string? ProductionBatchNo { get; set; }
    /// <summary>炉号</summary>
    public string? HeatNo { get; set; }
    /// <summary>工厂牌号</summary>
    public string PlantGrade { get; set; } = null!;
    /// <summary>名义规格</summary>
    public string Specification { get; set; } = null!;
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
    /// <summary>米数</summary>
    public decimal? Meters { get; set; }
    /// <summary>剩余米数（仅成品库使用）</summary>
    public decimal? RemainingMeters { get; set; }
    /// <summary>入库日期</summary>
    public DateTime InboundDate { get; set; }

    // ========== 订单关联信息（从 SalesOrder + OrderItem 关联） ==========
    /// <summary>订单号</summary>
    public string? SalesOrderNo { get; set; }
    /// <summary>工单号</summary>
    public string? WorkOrderNo { get; set; }
    /// <summary>工单关注：工单执行状况读模型「实时关注」组的「主号-关注」档位（0=工单暂停 1=工单完成 2=原料锁定 3=生产执行 4=成品检验），按工单号关联，无读模型记录为 null</summary>
    public int? WorkOrderAttention { get; set; }
    /// <summary>客户简称</summary>
    public string? CustomerShortName { get; set; }
    /// <summary>业务员</summary>
    public string? Salesman { get; set; }
    /// <summary>产品标准</summary>
    public string? ProductStandard { get; set; }
    /// <summary>交货状态</summary>
    public DeliveryState? DeliveryStatus { get; set; }
    /// <summary>标准牌号</summary>
    public string? StandardGrade { get; set; }
}
