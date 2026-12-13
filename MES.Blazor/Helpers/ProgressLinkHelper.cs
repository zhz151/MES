using Microsoft.AspNetCore.Components.Rendering;
using MES.Blazor.Shared;

namespace MES.Blazor.Helpers;

/// <summary>进度链接类型（与 <see cref="ProgressLink"/> 的 Kind 参数对应）。</summary>
public enum ProgressLinkKind
{
    /// <summary>生产批号 → 批次执行进度</summary>
    Batch,
    /// <summary>工单号 → 工单进度树</summary>
    WorkOrder,
    /// <summary>订单号 → 订单进度树</summary>
    SalesOrder
}

/// <summary>
/// 列表页「生产批号 / 工单号 / 订单号」点击链接的共用渲染入口。
/// 行为与批次列表页一致：生产批号弹「批次执行进度」，工单号/订单号弹「进度树」；
/// 数据缺失时组件内部自动降级为纯文本。
/// </summary>
public static class ProgressLinkHelper
{
    /// <summary>生产批号 → 弹「批次执行进度」；无批次 Id 或批号为空时退化为纯文本。</summary>
    public static void RenderBatch(RenderTreeBuilder builder, int batchId, string? batchNo)
        => Render(builder, ProgressLinkKind.Batch, batchNo, batchId, null);

    /// <summary>工单号 → 弹该工单的进度树；缺订单号时退化为纯文本。</summary>
    public static void RenderWorkOrder(RenderTreeBuilder builder, string? workOrderNo, string? salesOrderNo)
        => Render(builder, ProgressLinkKind.WorkOrder, workOrderNo, 0, salesOrderNo);

    /// <summary>订单号 → 弹整棵订单进度树；为空时退化为纯文本。</summary>
    public static void RenderSalesOrder(RenderTreeBuilder builder, string? salesOrderNo)
        => Render(builder, ProgressLinkKind.SalesOrder, salesOrderNo, 0, null);

    private static void Render(
        RenderTreeBuilder builder, ProgressLinkKind kind, string? text, int batchId, string? salesOrderNo)
    {
        builder.OpenComponent<ProgressLink>(0);
        builder.AddAttribute(1, nameof(ProgressLink.Kind), kind);
        builder.AddAttribute(2, nameof(ProgressLink.Text), text);
        builder.AddAttribute(3, nameof(ProgressLink.BatchId), batchId);
        builder.AddAttribute(4, nameof(ProgressLink.SalesOrderNo), salesOrderNo);
        builder.CloseComponent();
    }
}
