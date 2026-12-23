namespace MES.Core.DTOs.Order;

/// <summary>
/// 首页「订单进度查询」卡的候选搜索结果（轻量，取 OrderListSummary）。
/// 关键字模糊匹配：订单号 / 客户简称 / 业务员（任一命中）。
/// </summary>
public class OrderProgressSearchItemDto
{
    /// <summary>订单号</summary>
    public string OrderNumber { get; set; } = null!;

    /// <summary>客户简称（快照）</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>业务员（快照）</summary>
    public string? Salesman { get; set; }

    /// <summary>交期截止</summary>
    public DateTime? DeliveryEnd { get; set; }

    /// <summary>执行关注阶段（null=未排产）</summary>
    public int? ScheduleStage { get; set; }

    /// <summary>是否精确命中订单号（前端据此直接渲染进度树，无需候选选择）</summary>
    public bool IsExactMatch { get; set; }
}
