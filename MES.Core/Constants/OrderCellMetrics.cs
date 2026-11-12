namespace MES.Core.Constants;

/// <summary>
/// 业务总况（订单接单·出库及现库存 / 当前负荷）可下钻单元格口径标识。
/// 前端点击某数值格时回传本标识 + 年月（+ 交期桶边界），服务端按同一口径反查该格对应的订单清单。
/// </summary>
public static class OrderCellMetrics
{
    /// <summary>接单量（按签订日期归属年月/年度）</summary>
    public const string Sign = "sign";

    /// <summary>出库量（按出库日期归属年月/年度，批次挂销售订单号）</summary>
    public const string Outbound = "outbound";

    /// <summary>成品库存(完工)（当前时点存量，ScheduleStage == 1）</summary>
    public const string StockCompleted = "stock-completed";

    /// <summary>成品库存(未完工)（当前时点存量，ScheduleStage != 1）</summary>
    public const string StockUncompleted = "stock-uncompleted";

    /// <summary>订单负荷量(实时)（与「成品库存(未完工)」同集合）</summary>
    public const string Load = "load";

    /// <summary>交期预估桶（表 complete/delay + 桶日期边界，走 ApplyEstimateFilter）</summary>
    public const string Estimate = "estimate";
}
