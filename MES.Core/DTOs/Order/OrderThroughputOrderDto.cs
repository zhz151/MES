namespace MES.Core.DTOs.Order;

/// <summary>
/// 投料产出总况「订单数」下钻明细（点击报表行的订单数格 → 该行口径内的订单清单 + 各自投料产出）。
/// 呈现形态对齐订单进度树的订单头：订单号 + 签订日期 / 业务员 / 最终客户 / 交期截止 / 延期罚款 /
/// 订单总重量 / 含项次数 + 「总投料产出：…」汇总行，另带工单级明细（<see cref="WorkOrders"/>）。
///
/// ⚠️ 口径纪律：本 DTO 各量**一律按当前「生产类型范围」口径过滤**，故卡片合计恒等于报表行对应列；
///    口径 =「全部」时 = 除「对外加工」外的六种生产类型（2026-11-25 起**已纳入委外成检**，
///    故与订单进度树「生产投料」叶的排除口径不同，后者仍排除委外成检 / 对外加工）；
///    口径 ≠「全部」时范围收窄；成品入库按「归属（临界/订单）× 入库来源（检验/免检转入）」四列呈现，
///    与工单执行现况 G17 四组对称口径一致（进度树只计交付态）。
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

    /// <summary>最终客户（与订单列表页「最终客户」列同字段）</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>交期截止（项次最大交货日期）</summary>
    public DateTime? DeliveryEnd { get; set; }

    /// <summary>是否有延期罚款</summary>
    public bool HasDelayPenalty { get; set; }

    /// <summary>订单总重量（合同重量 kg 取整）</summary>
    public int TotalContractWeight { get; set; }

    /// <summary>含项次数</summary>
    public int ItemCount { get; set; }

    // ========== 投料产出六项量（口径过滤后；与报表行同口径） ==========

    /// <summary>生产投料（kg，已扣退货）</summary>
    public decimal InputWeight { get; set; }

    /// <summary>临界成品-检验入库（kg）：成品合格但制造状态/制态附录与工单交货状态/交态附录不一致（或未绑工单），且入库来源 ≠ 免检转入</summary>
    public decimal CriticalInboundWeight { get; set; }

    /// <summary>临界成品-免检转入入库（kg）：上述临界成品中入库来源 = 免检转入的部分</summary>
    public decimal CriticalExemptTransferWeight { get; set; }

    /// <summary>订单成品-检验入库（kg，仅计正式交付态）：制造状态/制态附录与工单完全一致，且入库来源 ≠ 免检转入</summary>
    public decimal OrderInboundWeight { get; set; }

    /// <summary>订单成品-免检转入入库（kg）：上述订单成品中入库来源 = 免检转入的部分</summary>
    public decimal OrderExemptTransferWeight { get; set; }

    /// <summary>余库料入库（kg）</summary>
    public decimal SurplusWeight { get; set; }

    /// <summary>次品入库（kg，已扣退货）</summary>
    public decimal DefectWeight { get; set; }

    /// <summary>备料成品（kg）</summary>
    public decimal PreparedWeight { get; set; }

    /// <summary>退货（kg，成品不合格区 ReturnOut，供核对；已分别从「生产投料」「次品入库」扣减）</summary>
    public decimal ReturnWeight { get; set; }

    /// <summary>投料产出率（0~1；生产投料净量 ≤0 时为 null）</summary>
    public decimal? InputOutputRate { get; set; }

    /// <summary>产出成品比（0~1；总产出 ≤0 时为 null）</summary>
    public decimal? FinishedOutputRate { get; set; }

    /// <summary>工单级明细（按工单号升序；合计恒等于本订单各量）</summary>
    public List<OrderThroughputWorkOrderDto> WorkOrders { get; set; } = [];
}

/// <summary>投料产出总况下钻明细的工单行（同一订单内按 WorkOrderNo 聚合，口径与订单级一致）</summary>
public class OrderThroughputWorkOrderDto
{
    /// <summary>工单号（无工单号的批次归入「（未指定工单）」空键行）</summary>
    public string WorkOrderNo { get; set; } = "";

    /// <summary>生产投料（kg，已扣退货）</summary>
    public decimal InputWeight { get; set; }

    /// <summary>临界成品-检验入库（kg，该工单成品合格但制造状态/制态附录与工单交货状态/交态附录不一致或未绑工单，且入库来源 ≠ 免检转入）</summary>
    public decimal CriticalInboundWeight { get; set; }

    /// <summary>临界成品-免检转入入库（kg）</summary>
    public decimal CriticalExemptTransferWeight { get; set; }

    /// <summary>订单成品-检验入库（kg，仅计正式交付态，且入库来源 ≠ 免检转入）</summary>
    public decimal OrderInboundWeight { get; set; }

    /// <summary>订单成品-免检转入入库（kg）</summary>
    public decimal OrderExemptTransferWeight { get; set; }

    /// <summary>余库料入库（kg）</summary>
    public decimal SurplusWeight { get; set; }

    /// <summary>次品入库（kg，已扣退货）</summary>
    public decimal DefectWeight { get; set; }

    /// <summary>备料成品（kg）</summary>
    public decimal PreparedWeight { get; set; }

    /// <summary>退货（kg，供核对）</summary>
    public decimal ReturnWeight { get; set; }

    /// <summary>投料产出率（0~1；生产投料净量 ≤0 时为 null）</summary>
    public decimal? InputOutputRate { get; set; }

    /// <summary>产出成品比（0~1；总产出 ≤0 时为 null）</summary>
    public decimal? FinishedOutputRate { get; set; }
}
