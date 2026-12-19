namespace MES.Core.DTOs.Order;

/// <summary>
/// 生产投料产出（报表总览「业务总况」卡数据源，2026-12 改版：完全对齐订单进度树简化口径）。
/// 行维度 = 订单完成月 —— 订单完成日 = 该订单全部工单完成（ScheduleStage==1）时各工单
/// WarehousingEndDate 的最大值（与订单列表「预计完成」列工单完成档的绿色 Chip 同源）。
///
/// 口径（仅三类生产批次：荒管生产 + 半成品生产 + 库料改制；投料/次品/废品均不扣退货）：
/// 投料量 = Σ 三类生产批次 InputWeight（null 视为 0，其它生产类型排除）；
/// 产出按库存批主批号/附加批号命中三类生产批次归属工单：
/// 产出成品 = 订单成品区（FG）合格成品（订+临合计）、备料 = 备料成品区（FG_STOCK）合格成品、
/// 余料 = 余料库（WIP）合格、次品/废品 = 相关库房 Defect / Scrap 合计（已合并 8 叶为两列）。
/// 四个比率分母均为投料量（≤0 时 null）。
/// </summary>
public class OrderThroughputSummaryDto
{
    /// <summary>
    /// 月度行（仅含窗口内有完成订单的月，按月份升序；无数据的月不返回）。
    /// **日期区间模式下一次只返回 1 行**——整个所选区间跨订单聚合为单行，
    /// 该行 <see cref="OrderThroughputMonthDto.Month"/> 为所选范围文本。
    /// </summary>
    public List<OrderThroughputMonthDto> Months { get; set; } = [];
}

/// <summary>生产投料产出的单月行（日期区间模式下为区间聚合行）</summary>
public class OrderThroughputMonthDto
{
    /// <summary>
    /// 默认模式 = 完成月（`yyyy-MM`）；**日期区间模式 = 区间聚合行的范围文本**
    /// （`yyyy-MM-dd - yyyy-MM-dd`，未指定的端点显示「不限」）。
    /// </summary>
    public string Month { get; set; } = string.Empty;

    /// <summary>工单数（该完成月 / 区间内完成订单中，拥有三类生产批次（荒管/半成品/库料改制）的工单数）</summary>
    public int WorkOrderCount { get; set; }

    /// <summary>投料量（kg）：三类生产批次 InputWeight 合计（null 视为 0，不扣退货）</summary>
    public decimal InputWeight { get; set; }

    /// <summary>产出成品（kg）：订单成品区合格成品（订+临合计）</summary>
    public decimal FinishedWeight { get; set; }

    /// <summary>备料（kg）：备料成品区合格成品</summary>
    public decimal PreparedWeight { get; set; }

    /// <summary>余料（kg）：余料库合格</summary>
    public decimal SurplusWeight { get; set; }

    /// <summary>次品（kg）：相关库房 QualityStatus=Defect 合计（不扣退货）</summary>
    public decimal DefectWeight { get; set; }

    /// <summary>废品（kg）：相关库房 QualityStatus=Scrap 合计（不扣退货）</summary>
    public decimal ScrapWeight { get; set; }

    /// <summary>总产出率（0~1）：（产出成品+备料+余料+次品+废品）÷ 投料量；投料量 ≤0 时 null</summary>
    public decimal? TotalOutputRate { get; set; }

    /// <summary>正品率（0~1）：产出成品 ÷ 投料量；投料量 ≤0 时 null</summary>
    public decimal? QualifiedRate { get; set; }

    /// <summary>余备率（0~1）：（余料+备料）÷ 投料量；投料量 ≤0 时 null</summary>
    public decimal? SurplusPreparedRate { get; set; }

    /// <summary>次废率（0~1）：（次品+废品）÷ 投料量；投料量 ≤0 时 null</summary>
    public decimal? DefectScrapRate { get; set; }
}
