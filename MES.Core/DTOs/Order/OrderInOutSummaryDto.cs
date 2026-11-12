namespace MES.Core.DTOs.Order;

/// <summary>
/// 订单接单·出库及现库存 / 当前负荷 汇总 DTO（按本年 1~12 月）。
/// 单元格口径统一为 z单/x吨/y万（单数口径见各字段注释）。
/// </summary>
public class OrderInOutSummaryDto
{
    /// <summary>汇总年份</summary>
    public int Year { get; set; }

    /// <summary>月度标签（如 "2026年1月"~"2026年12月"，共 12 项）</summary>
    public string[] MonthLabels { get; set; } = new string[12];

    /// <summary>接单量（本年签订、排除已取消订单的合同重量，kg，按签订月份）</summary>
    public decimal[] OrderWeightByMonth { get; set; } = new decimal[12];

    /// <summary>接单额（与接单量同源订单的项次总价合计，元，按签订月份；未计价订单计 0）</summary>
    public decimal[] OrderAmountByMonth { get; set; } = new decimal[12];

    /// <summary>接单量-单数（本年签订、排除已取消订单的订单数，按签订月份；每单仅一个签订日，故年度值=各月之和）</summary>
    public int[] OrderCountByMonth { get; set; } = new int[12];

    /// <summary>接单量-单数年度值（= OrderCountByMonth 各月之和）</summary>
    public int OrderCountYear { get; set; }

    /// <summary>出库量（本年成品销售出库 SalesOut 重量，kg，按出库月份）</summary>
    public decimal[] OutboundWeightByMonth { get; set; } = new decimal[12];

    /// <summary>出库额（与出库量同源，按订单结算分治口径折算，元，按出库月份；无档案/未计价订单计 0）</summary>
    public decimal[] OutboundAmountByMonth { get; set; } = new decimal[12];

    /// <summary>出库量-单数（该月成品销售出库批次所挂销售订单号的去重数，按出库月份；批次未挂订单号则只计重量不计单）</summary>
    public int[] OutboundOrderCountByMonth { get; set; } = new int[12];

    /// <summary>出库量-单数年度值（本年去重订单数，⚠️ 非各月之和，同一订单跨月出库不去重相加会重复计）</summary>
    public int OutboundOrderCountYear { get; set; }

    /// <summary>成品库存-完工（执行关注=工单完成 的订单成品库存量，kg，当前存量）</summary>
    public decimal FinishedStockCompleted { get; set; }

    /// <summary>成品库存-完工金额（对应订单按结算分治口径折算的库存额，元，当前存量）</summary>
    public decimal FinishedStockCompletedAmount { get; set; }

    /// <summary>
    /// 成品库存-完工单数（执行关注==工单完成 <b>且已入成品库</b>（FinishedInboundWeight&gt;0）的订单数，当前存量，非按月）。
    /// ⚠️ 2026-09-16 修正：原口径只按 ScheduleStage==1 计，会把「工单完成但从未入成品库」的订单也计入 → 与库存重量不匹配。
    /// </summary>
    public int CompletedOrderCount { get; set; }

    /// <summary>成品库存-未完工（执行关注&lt;&gt;工单完成 的订单成品库存量，kg，当前存量）</summary>
    public decimal FinishedStockUncompleted { get; set; }

    /// <summary>成品库存-未完工金额（对应订单按结算分治口径折算的库存额，元，当前存量）</summary>
    public decimal FinishedStockUncompletedAmount { get; set; }

    /// <summary>
    /// 成品库存-未完工单数（执行关注&lt;&gt;工单完成 <b>且已入成品库</b>（FinishedInboundWeight&gt;0）的订单数，当前存量，非按月）。
    /// ⚠️ 2026-09-16 修正：原口径只按 ScheduleStage&lt;&gt;1 计，会把「在产、尚无任何成品入库」的订单也计入 → 单数远大于库存重量所对应的订单数；
    /// 现要求已入成品库。<b>本字段仅供「成品库存(未完工)」行使用</b>——负荷量行的单数见 <see cref="TurnoverOrderCount"/>（口径不同，2026-09-16 拆开）。
    /// </summary>
    public int UncompletedOrderCount { get; set; }

    /// <summary>
    /// 订单负荷量-实时单数（执行关注&lt;&gt;工单完成 的<b>全部</b>订单数，当前存量，非按月）。
    /// ⚠️ 负荷量 = 该批订单合同重量 − 其已入成品库的量，未完工订单即便尚无成品入库也占用负荷，故本档<b>不加</b>「已入成品库」条件。
    /// </summary>
    public int TurnoverOrderCount { get; set; }

    /// <summary>订单负荷量-实时（执行关注&lt;&gt;工单完成 的订单合同重量 − 成品库存-未完工，kg，当前存量）</summary>
    public decimal TurnoverTotal { get; set; }

    /// <summary>订单负荷量-实时金额（未完工订单项次总价合计 − 未完工库存额，元，当前存量）</summary>
    public decimal TurnoverAmount { get; set; }
}
