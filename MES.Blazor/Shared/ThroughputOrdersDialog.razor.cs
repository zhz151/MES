using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using MES.Core.DTOs.Order;

namespace MES.Blazor.Shared;

/// <summary>
/// 投料产出总况「订单数」单元格下钻弹窗（2026-09-16）：一单一块卡片，
/// 呈现形态对齐订单进度树的订单头（订单号 + 签订日期/业务员/客户简称/交期截止/延期罚款/订单总重量/含项次数
/// + 「总投料产出：…」行），另带可展开的**工单级明细**与「查看进度树」入口。
///
/// ⚠️ 数据由调用方（报表总览页）**取好后经 <see cref="Items"/> 传入**，本组件全程同步渲染（无加载态、无 spinner）。
/// ⚠️ 内容为多张卡片块而非单表，故打印走 <c>getElementHtml</c>（剔除 <c>.print-hide</c> 后代）+ <c>printRawHtml</c>，
///    **不重新请求**；样式一律内联，保证打印窗口（不加载 app.css / scoped CSS）下版式不丢。
/// </summary>
public partial class ThroughputOrdersDialog
{
    [CascadingParameter] private MudDialogInstance MudDialog { get; set; } = default!;

    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    /// <summary>弹窗标题（同时作为打印标题）</summary>
    [Parameter] public string Title { get; set; } = "投料产出订单明细";

    /// <summary>口径副标题（如「2026-03 · 全部（荒管+在制+库存+外购）」；区间模式为所选范围文本）</summary>
    [Parameter] public string ScopeText { get; set; } = "";

    /// <summary>该单元格（行）对应的订单明细（调用方预取，与报表行同源同口径）</summary>
    [Parameter] public List<OrderThroughputOrderDto> Items { get; set; } = new();

    /// <summary>
    /// 「查看进度树」回调（传订单号）。取数与弹窗统一由调用方（报表总览页）处理——
    /// 本组件不注入 <see cref="IDialogService"/>，避免「弹窗内再弹窗」的层级依赖集中在页面一处。
    /// </summary>
    [Parameter] public EventCallback<string> OnViewProgressTree { get; set; }

    /// <summary>已展开工单明细的订单号集合（默认全折叠）</summary>
    private readonly HashSet<string> _expandedOrders = new(StringComparer.Ordinal);

    private decimal TotalWeightKg => Items.Sum(r => (decimal)r.TotalContractWeight);

    private void Toggle(string orderNumber)
    {
        if (!_expandedOrders.Add(orderNumber))
            _expandedOrders.Remove(orderNumber);
    }

    private bool IsExpanded(string orderNumber) => _expandedOrders.Contains(orderNumber);

    private async Task PrintAsync()
    {
        try
        {
            var html = await JS.InvokeAsync<string>("getElementHtml", "#throughput-orders-print");
            if (string.IsNullOrWhiteSpace(html)) return;
            await JS.InvokeVoidAsync("printRawHtml", html, Title, "landscape");
        }
        catch (Exception ex)
        {
            Snackbar.Add($"打印失败：{ErrorMessageHelper.ToChinese(ex)}", Severity.Error);
        }
    }

    private void Close() => MudDialog.Close();

    /// <summary>工单号（无工单号的批次归入空串，显示占位）</summary>
    private static string WorkOrderLabel(string? workOrderNo)
        => string.IsNullOrWhiteSpace(workOrderNo) ? "（未指定工单）" : workOrderNo;

    private static string FmtDate(DateTime? value) => value?.ToString("yyyy-MM-dd") ?? "-";

    /// <summary>重量显示：与报表行同口径（四舍五入取整，不用列表截断）</summary>
    private static string FmtWeight(decimal kg)
        => Math.Round(kg, 0, MidpointRounding.AwayFromZero).ToString("0");

    /// <summary>比率显示：0~1 转百分数一位小数；分母 ≤0（null）显示占位符</summary>
    private static string FmtRate(decimal? ratio)
        => ratio.HasValue ? Math.Round(ratio.Value * 100m, 1, MidpointRounding.AwayFromZero).ToString("0.0") + "%" : "—";

    /// <summary>kg → 吨（取整，与业务总况卡片口径一致）</summary>
    private static string FmtTons(decimal weightKg)
        => $"{Math.Round(weightKg / 1000m, 0, MidpointRounding.AwayFromZero)}吨";

    /// <summary>
    /// 「投料产出」汇总分段（订单级与工单级共用，列序与报表行一致）：
    /// 生产投料（已扣退货）/ 临界成品-检验入库 / 临界成品-免检转入入库 / 订单成品-检验入库 / 订单成品-免检转入入库
    /// / 余库料入库 / 次品入库（已扣退货）/ 备料成品 / 退货（为 0 不渲染）/ 投料产出率 / 产出成品比（后两项 Highlight=true，前端高亮）。
    /// </summary>
    private static List<SummarySegment> BuildSegments(
        decimal inputWeight,
        decimal criticalInboundWeight, decimal criticalExemptTransferWeight,
        decimal orderInboundWeight, decimal orderExemptTransferWeight,
        decimal surplusWeight, decimal defectWeight,
        decimal preparedWeight, decimal returnWeight, decimal? inputOutputRate, decimal? finishedOutputRate)
    {
        var segments = new List<SummarySegment>
        {
            new($"生产投料{FmtWeight(inputWeight)}kg"),
            new($"临界成品-检验入库{FmtWeight(criticalInboundWeight)}kg"),
            new($"临界成品-免检转入入库{FmtWeight(criticalExemptTransferWeight)}kg"),
            new($"订单成品-检验入库{FmtWeight(orderInboundWeight)}kg"),
            new($"订单成品-免检转入入库{FmtWeight(orderExemptTransferWeight)}kg"),
            new($"余库料入库{FmtWeight(surplusWeight)}kg"),
            new($"次品入库{FmtWeight(defectWeight)}kg"),
            new($"备料成品{FmtWeight(preparedWeight)}kg"),
        };
        if (returnWeight > 0m)
            segments.Add(new($"退货{FmtWeight(returnWeight)}kg"));
        segments.Add(new($"投料产出率{FmtRate(inputOutputRate)}", true));
        segments.Add(new($"产出成品比{FmtRate(finishedOutputRate)}", true));
        return segments;
    }

    /// <summary>订单级「投料产出」分段</summary>
    private static List<SummarySegment> OrderSegments(OrderThroughputOrderDto o)
        => BuildSegments(o.InputWeight,
            o.CriticalInboundWeight, o.CriticalExemptTransferWeight,
            o.OrderInboundWeight, o.OrderExemptTransferWeight,
            o.SurplusWeight, o.DefectWeight,
            o.PreparedWeight, o.ReturnWeight, o.InputOutputRate, o.FinishedOutputRate);

    /// <summary>弹窗内合计行分段（各单求和，便于与报表行逐列核对）</summary>
    private List<SummarySegment> TotalSegments()
    {
        var input = Items.Sum(o => o.InputWeight);
        var criticalInbound = Items.Sum(o => o.CriticalInboundWeight);
        var criticalExempt = Items.Sum(o => o.CriticalExemptTransferWeight);
        var orderInbound = Items.Sum(o => o.OrderInboundWeight);
        var orderExempt = Items.Sum(o => o.OrderExemptTransferWeight);
        var surplus = Items.Sum(o => o.SurplusWeight);
        var defect = Items.Sum(o => o.DefectWeight);
        var prepared = Items.Sum(o => o.PreparedWeight);
        var ret = Items.Sum(o => o.ReturnWeight);
        var finished = criticalInbound + criticalExempt + orderInbound + orderExempt;
        var totalOutput = finished + surplus + defect + prepared;
        return BuildSegments(input,
            criticalInbound, criticalExempt, orderInbound, orderExempt,
            surplus, defect, prepared, ret,
            input > 0m ? totalOutput / input : null,
            totalOutput > 0m ? finished / totalOutput : null);
    }

    /// <summary>汇总分段（Text=段文本；Highlight=true 时前端标红，用于两项比率）</summary>
    private sealed record SummarySegment(string Text, bool Highlight = false);
}
