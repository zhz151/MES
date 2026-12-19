namespace MES.Core.DTOs.Order;

/// <summary>
/// 生产投料产出「工单数」下钻明细（点击报表行的工单数格 → 该行口径内的订单清单 + 各自投料产出）。
/// 呈现形态对齐订单进度树的订单头：订单号 + 完成日期 / 签订日期 / 业务员 / 客户简称 / 交期截止 / 延期罚款 /
/// 订单总重量 / 含项次数 + 「总投料产出：…」汇总行，另带工单级明细（<see cref="WorkOrders"/>）。
///
/// ⚠️ 口径与报表行同源（2026-12 改版：仅三类生产批次、不扣退货、产出按批号归属），卡片合计恒等于报表行对应列。
/// </summary>
public class OrderThroughputOrderDto
{
    /// <summary>订单主键（供跳转详情页）</summary>
    public int OrderId { get; set; }

    /// <summary>订单号</summary>
    public string OrderNumber { get; set; } = "";

    /// <summary>完成日期（订单全部工单完成时各工单 WarehousingEndDate 的最大值，即报表行的归属依据）</summary>
    public DateTime CompletedDate { get; set; }

    /// <summary>签订日期（OrderListSummary，读模型中非空）</summary>
    public DateTime SignDate { get; set; }

    /// <summary>业务员</summary>
    public string? Salesman { get; set; }

    /// <summary>客户简称（与订单列表页「客户简称」列同字段）</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>交期截止（项次最大交货日期）</summary>
    public DateTime? DeliveryEnd { get; set; }

    /// <summary>是否有延期罚款</summary>
    public bool HasDelayPenalty { get; set; }

    /// <summary>订单总重量（合同重量 kg 取整）</summary>
    public int TotalContractWeight { get; set; }

    /// <summary>含项次数</summary>
    public int ItemCount { get; set; }

    // ========== 投料产出六项量（与报表行同口径） ==========

    /// <summary>投料量（kg）：三类生产批次 InputWeight 合计（null 视为 0，不扣退货）</summary>
    public decimal InputWeight { get; set; }

    /// <summary>产出成品（kg）：订单成品区合格成品（订+临合计）</summary>
    public decimal FinishedWeight { get; set; }

    /// <summary>备料（kg）：备料成品区合格成品</summary>
    public decimal PreparedWeight { get; set; }

    /// <summary>余料（kg）：余料库合格</summary>
    public decimal SurplusWeight { get; set; }

    /// <summary>次品（kg）：相关库房 Defect 合计（不扣退货）</summary>
    public decimal DefectWeight { get; set; }

    /// <summary>废品（kg）：相关库房 Scrap 合计（不扣退货）</summary>
    public decimal ScrapWeight { get; set; }

    /// <summary>总产出率（0~1；投料量 ≤0 时 null）</summary>
    public decimal? TotalOutputRate { get; set; }

    /// <summary>正品率（0~1；投料量 ≤0 时 null）</summary>
    public decimal? QualifiedRate { get; set; }

    /// <summary>余备率（0~1；投料量 ≤0 时 null）</summary>
    public decimal? SurplusPreparedRate { get; set; }

    /// <summary>次废率（0~1；投料量 ≤0 时 null）</summary>
    public decimal? DefectScrapRate { get; set; }

    /// <summary>工单级明细（该订单内拥有三类生产批次的工单，按工单号升序；合计恒等于本订单各量）</summary>
    public List<OrderThroughputWorkOrderDto> WorkOrders { get; set; } = [];
}

/// <summary>生产投料产出下钻明细的工单行（口径与订单级一致）</summary>
public class OrderThroughputWorkOrderDto
{
    /// <summary>工单号</summary>
    public string WorkOrderNo { get; set; } = "";

    /// <summary>投料量（kg）</summary>
    public decimal InputWeight { get; set; }

    /// <summary>产出成品（kg）</summary>
    public decimal FinishedWeight { get; set; }

    /// <summary>备料（kg）</summary>
    public decimal PreparedWeight { get; set; }

    /// <summary>余料（kg）</summary>
    public decimal SurplusWeight { get; set; }

    /// <summary>次品（kg）</summary>
    public decimal DefectWeight { get; set; }

    /// <summary>废品（kg）</summary>
    public decimal ScrapWeight { get; set; }

    /// <summary>总产出率（0~1；投料量 ≤0 时 null）</summary>
    public decimal? TotalOutputRate { get; set; }

    /// <summary>正品率（0~1；投料量 ≤0 时 null）</summary>
    public decimal? QualifiedRate { get; set; }

    /// <summary>余备率（0~1；投料量 ≤0 时 null）</summary>
    public decimal? SurplusPreparedRate { get; set; }

    /// <summary>次废率（0~1；投料量 ≤0 时 null）</summary>
    public decimal? DefectScrapRate { get; set; }
}
