namespace MES.Core.DTOs.Order;

/// <summary>
/// 投料产出总况「订单数」下钻明细（点击报表行的订单数格 → 该行口径内的订单清单 + 各自投料产出）。
/// 呈现形态对齐订单进度树的订单头：订单号 + 签订日期 / 业务员 / 最终客户 / 交期截止 / 延期罚款 /
/// 订单总重量 / 含项次数 + 「总投料产出：…」汇总行，另带工单级明细（<see cref="WorkOrders"/>）。
///
/// ⚠️ 口径纪律：本 DTO 各量**一律按当前「生产类型范围」口径过滤**，故卡片合计恒等于报表行对应列；
///    口径 =「全部」时与订单进度树逐字一致（两者都排除返整 / 委外生产 / 对外加工）；
///    口径 ≠「全部」时范围收窄、且「订单成品入库」含临界成品（进度树只计交付态）。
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

    /// <summary>订单成品入库（kg）</summary>
    public decimal OrderFinishedWeight { get; set; }

    /// <summary>余库料入库（kg）</summary>
    public decimal SurplusWeight { get; set; }

    /// <summary>次品入库（kg，已扣退货）</summary>
    public decimal DefectWeight { get; set; }

    /// <summary>备料成品（kg）</summary>
    public decimal PreparedWeight { get; set; }

    /// <summary>退货（kg，次品库 ReturnOut，供核对；已分别从「生产投料」「次品入库」扣减）</summary>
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

    /// <summary>订单成品入库（kg）</summary>
    public decimal OrderFinishedWeight { get; set; }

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
