using MES.Core.Helpers;

namespace MES.Core.DTOs.Order;

/// <summary>
/// 业务总况单元格下钻弹窗用的订单精简行（数据源自 OrderListSummary 读模型，与汇总同源同口径）。
/// 不含金额（弹窗不显示金额成分，故不受报表页「显示金额」开关影响）。
/// </summary>
public class OrderCellOrderDto
{
    /// <summary>订单主键（供跳转详情页）</summary>
    public int OrderId { get; set; }

    /// <summary>订单号</summary>
    public string OrderNumber { get; set; } = "";

    /// <summary>签订日期（可为空）</summary>
    public DateTime? SignDate { get; set; }

    /// <summary>业务员（弹窗分组维度）</summary>
    public string? Salesman { get; set; }

    /// <summary>客户简称（OrderListSummary.CustomerShortName，与订单列表页「客户简称」列同字段，可为空）</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>交期截止（可为空）</summary>
    public DateTime? DeliveryEnd { get; set; }

    /// <summary>订单总重量（合同重量 kg，与订单列表页同字段同口径）</summary>
    public int TotalContractWeight { get; set; }

    /// <summary>执行关注阶段（OrderListSummary.ScheduleStage；null=未排产，可为空）</summary>
    public int? ScheduleStage { get; set; }

    /// <summary>
    /// 紧急性（OrderListSummary.UrgencyLevel，存英文 Key，取最紧急）。
    /// ⚠️ 仅送原始 Key 到前端，中文显示由页面侧走 <c>DictValueDisplayHelper.GetText</c> 字典出口（同订单列表页口径）。
    /// </summary>
    public string? UrgencyLevel { get; set; }

    /// <summary>执行关注中文（与订单列表页「执行关注」列同出口：未排产 fallback）</summary>
    public string ScheduleStageText => IntStatusDisplayHelper.GetScheduleStageText(ScheduleStage, "未排产");

    /// <summary>
    /// 预计完成日期（OrderListSummary.EstimatedCompletionDate，取工单中最大预计完成日；
    /// 与订单列表页「预计完成」列同字段，可为空）
    /// </summary>
    public DateTime? EstimatedCompletionDate { get; set; }
}
