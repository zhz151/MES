namespace MES.Core.DTOs.Order;

/// <summary>
/// 订单接单·出库及现库存 / 当前负荷 汇总 DTO（按本年 1~12 月）。
/// 单元格口径（2026-12-19 起区分两套）：
///   订单级（z单/x吨/y万）= 接单量、订单负荷量(实时)、交期预估两小表；
///   工单级（（z工单）/x吨/y万）= 出库量、成品库存(工单完工)、成品库存(工单未完工)。
///   工单级口径 = 订单成品（成品库 FG + 成品 + 合格 + 成品归属=订单）批按工单执行读模型分档。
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

    /// <summary>
    /// 出库量（本年销售出库的<b>订单成品</b>重量，kg，按出库月份）。
    /// 订单成品 = 成品库 FG + 成品 + 合格 + 成品归属=订单（OrderMatch.Order），与读模型成品口径同源。
    /// 工单归属 = 出库记录工单号优先、回退批次归属工单（AttrWorkOrderNo）。
    /// </summary>
    public decimal[] OutboundWeightByMonth { get; set; } = new decimal[12];

    /// <summary>出库额（与出库量同源，按订单结算分治口径折算，元，按出库月份；无档案/未计价订单计 0）</summary>
    public decimal[] OutboundAmountByMonth { get; set; } = new decimal[12];

    /// <summary>
    /// 出库量-工单数（该月订单成品销售出库涉及的工单号去重数，按出库月份；
    /// 仅统计工单执行读模型存在的工单，与下钻工单清单同源）。
    /// </summary>
    public int[] OutboundWorkOrderCountByMonth { get; set; } = new int[12];

    /// <summary>出库量-工单数年度值（本年去重工单数，⚠️ 非各月之和，同工单跨月出库不去重相加会重复计）</summary>
    public int OutboundWorkOrderCountYear { get; set; }

    /// <summary>
    /// 成品库存-工单完工（工单执行读模型 ScheduleStage==1=工单完成 的工单名下订单成品批当前剩余重量，kg，当前存量）。
    /// 2026-12-19 起由订单级改工单级口径。
    /// </summary>
    public decimal FinishedStockCompleted { get; set; }

    /// <summary>成品库存-工单完工金额（订单级库存额按该订单下工单级库存重量占比分摊，元，当前存量）</summary>
    public decimal FinishedStockCompletedAmount { get; set; }

    /// <summary>
    /// 成品库存-工单完工的工单数（工单执行读模型 ScheduleStage==1 且有效入库&gt;0（WarehousingTotalWeight&gt;0）的工单数，当前存量，非按月）。
    /// </summary>
    public int CompletedWorkOrderCount { get; set; }

    /// <summary>
    /// 成品库存-工单未完工（工单执行读模型 ScheduleStage&lt;&gt;1 的工单名下订单成品批当前剩余重量，kg，当前存量）。
    /// 工单执行读模型缺失的归属工单一并归入未完工（保证两档库存重量之和 = 订单成品总存量）。2026-12-19 起由订单级改工单级口径。
    /// </summary>
    public decimal FinishedStockUncompleted { get; set; }

    /// <summary>成品库存-工单未完工金额（订单级库存额按该订单下工单级库存重量占比分摊，元，当前存量）</summary>
    public decimal FinishedStockUncompletedAmount { get; set; }

    /// <summary>
    /// 成品库存-工单未完工的工单数（工单执行读模型 ScheduleStage&lt;&gt;1 且有效入库&gt;0（WarehousingTotalWeight&gt;0）的工单数，当前存量，非按月）。
    /// <b>本字段仅供「成品库存(工单未完工)」行使用</b>——负荷量行的单数见 <see cref="TurnoverOrderCount"/>（订单级，口径不同）。
    /// </summary>
    public int UncompletedWorkOrderCount { get; set; }

    /// <summary>
    /// 订单负荷量-实时单数（执行关注&lt;&gt;工单完成 的<b>全部</b>订单数，订单级，当前存量，非按月）。
    /// ⚠️ 负荷量 = 该批订单合同重量 − 其已入成品库的量，未完工订单即便尚无成品入库也占用负荷，故本档<b>不加</b>「已入成品库」条件。
    /// </summary>
    public int TurnoverOrderCount { get; set; }

    /// <summary>
    /// 订单负荷量-实时（订单级：执行关注&lt;&gt;工单完成 的订单合同重量 − 订单级未完工成品库存 o.FinishedStockWeight，kg，当前存量）。
    /// ⚠️ 减数仍为订单级库存（与上方「成品库存(工单未完工)」工单级展示值口径不同，负荷行本次未改口径）。
    /// </summary>
    public decimal TurnoverTotal { get; set; }

    /// <summary>订单负荷量-实时金额（订单级：未完工订单项次总价合计 − 订单级未完工库存额，元，当前存量）</summary>
    public decimal TurnoverAmount { get; set; }
}
