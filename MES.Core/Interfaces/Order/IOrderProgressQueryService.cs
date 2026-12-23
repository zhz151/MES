using MES.Core.DTOs.Order;

namespace MES.Core.Interfaces.Order;

/// <summary>
/// 订单进度树查询服务（只读）：按订单号聚合为「工单 → 四阶段分支 → 重量叶」的树。
/// 数据源均复用既有口径：工单枚举/原料锁定/生产执行取 WorkOrderExecutionSummary 快照，
/// 成品检验取成检看板（GetKanbanAsync），成品入库取 InventoryBatch/OutboundRecords 实时。
/// </summary>
public interface IOrderProgressQueryService
{
    /// <summary>
    /// 获取指定订单号的进度树；无该订单工单时返回 null
    /// </summary>
    Task<OrderProgressTreeDto?> GetTreeAsync(string salesOrderNo);

    /// <summary>
    /// 首页「订单进度查询」卡候选搜索：关键字模糊匹配订单号 / 客户简称 / 业务员（任一命中）。
    /// 取 OrderListSummary 轻量投影（不构建进度树）；关键字 Trim 后不足 2 个字符返回空列表。
    /// 排序：精确订单号优先 → 交期截止倒序 → 签订日期倒序；最多返回 <paramref name="limit"/> 条。
    /// </summary>
    Task<List<OrderProgressSearchItemDto>> SearchAsync(string keyword, int limit = 20);
}
