using MES.Core.Helpers;

namespace MES.Core.DTOs.Order;

/// <summary>
/// 业务总况单元格下钻弹窗用的工单精简行（数据源自 WorkOrderExecutionSummary 读模型，与汇总工单级口径同源）。
/// 2026-12-19：卡 A「出库量」「成品库存(工单完工)」「成品库存(工单未完工)」为工单口径，下钻弹窗改用本 DTO。
/// 不含金额（弹窗不显示金额成分，故不受报表页「显示金额」开关影响）。
/// </summary>
public class OrderCellWorkOrderDto
{
    /// <summary>工单主键</summary>
    public int WorkOrderId { get; set; }

    /// <summary>工单号（弹窗首列，点击链接工单进度树）</summary>
    public string WorkOrderNo { get; set; } = "";

    /// <summary>销售订单号（工单所属订单，工单进度树入参之一）</summary>
    public string SalesOrderNo { get; set; } = "";

    /// <summary>签订日期</summary>
    public DateTime? SignDate { get; set; }

    /// <summary>业务员（弹窗分组维度）</summary>
    public string? Salesman { get; set; }

    /// <summary>客户简称</summary>
    public string? CustomerShortName { get; set; }

    /// <summary>交期截止</summary>
    public DateTime? DeliveryDate { get; set; }

    /// <summary>工单总重量（kg）</summary>
    public decimal TotalWeight { get; set; }

    /// <summary>工单关注阶段（WorkOrderExecutionSummary.ScheduleStage：0工单暂停 1工单完成 2原料锁定 3生产执行 4成品检验）</summary>
    public int ScheduleStage { get; set; }

    /// <summary>
    /// 计划性（WorkOrderExecutionSummary.UrgencyLevel，存英文 Key）。
    /// ⚠️ 仅送原始 Key 到前端，中文显示由页面侧走 <c>DictValueDisplayHelper.GetText</c> 字典出口（同订单列表页口径）。
    /// </summary>
    public string? UrgencyLevel { get; set; }

    /// <summary>
    /// 预计完成日期（工单完成取有效入库截止日 WarehousingEndDate，其余取工艺预计完成日 EstimatedProcessCompletionDate，可为空）
    /// </summary>
    public DateTime? EstimatedCompletionDate { get; set; }

    /// <summary>工单关注中文（与工单执行页「工单关注」列同出口）</summary>
    public string ScheduleStageText => IntStatusDisplayHelper.GetScheduleStageText(ScheduleStage, "未排产");
}
