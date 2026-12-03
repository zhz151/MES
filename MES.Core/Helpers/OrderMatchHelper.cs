using MES.Core.Enums;

namespace MES.Core.Helpers;

/// <summary>
/// 成品归属（<see cref="OrderMatch"/>）实时推导规则。
/// <para>
/// 由系统自动推导，不由用户手选、也不落库，两处消费：
/// </para>
/// <list type="bullet">
/// <item>库存批次（<see cref="Resolve"/>）：按「制造状态 vs 交货状态」「制态附录 vs 交态附录」推导；
/// 非成品管 → null（不适用，无此概念）；成品管未绑定工单或工单不存在 → 备料（Stock）。</item>
/// <item>成品采购计划（<see cref="ResolveByDelivery"/>）：按「采购成品的交货状态/交态附录」与工单同名字段比对推导，
/// 计划必然绑定工单 → 只有订单成品 / 临界成品两档。</item>
/// </list>
/// <para>
/// ⚠️ 附录比较：null 与空串视为相等（去首尾空格后比较），大小写不敏感。
/// </para>
/// </summary>
public static class OrderMatchHelper
{
    /// <summary>
    /// 推导成品归属。
    /// </summary>
    /// <param name="form">物料形态（仅 Finished 参与判定；非成品管返回 null）</param>
    /// <param name="workOrderNo">批次关联工单号（文本，无 FK）</param>
    /// <param name="manufacturingStatus">批次制造状态</param>
    /// <param name="manufacturingStatusAppendix">批次制态附录</param>
    /// <param name="workOrderDeliveryState">工单交货状态（工单不存在时传 null）</param>
    /// <param name="workOrderDeliveryStateAppendix">工单交态附录</param>
    public static OrderMatch? Resolve(
        MaterialForm? form,
        string? workOrderNo,
        DeliveryState? manufacturingStatus,
        string? manufacturingStatusAppendix,
        DeliveryState? workOrderDeliveryState,
        string? workOrderDeliveryStateAppendix)
    {
        // 非成品管（荒管/半成品/圆棒）无「成品归属」概念，返回 null（显示「-」）
        if (form != MaterialForm.Finished) return null;

        // 未绑定工单 / 工单不存在 → 备料
        if (string.IsNullOrWhiteSpace(workOrderNo)) return OrderMatch.Stock;
        if (!workOrderDeliveryState.HasValue) return OrderMatch.Stock;

        return CompareStatus(manufacturingStatus, manufacturingStatusAppendix,
                             workOrderDeliveryState.Value, workOrderDeliveryStateAppendix);
    }

    /// <summary>
    /// 按交货状态/交态附录推导成品归属（成品采购计划用，计划必绑工单 → 只返回订单成品/临界成品）。
    /// </summary>
    /// <param name="deliveryState">采购成品的交货状态</param>
    /// <param name="deliveryStateAppendix">采购成品的交态附录</param>
    /// <param name="workOrderDeliveryState">工单交货状态</param>
    /// <param name="workOrderDeliveryStateAppendix">工单交态附录</param>
    public static OrderMatch ResolveByDelivery(
        DeliveryState deliveryState,
        string? deliveryStateAppendix,
        DeliveryState workOrderDeliveryState,
        string? workOrderDeliveryStateAppendix)
        => CompareStatus(deliveryState, deliveryStateAppendix,
                         workOrderDeliveryState, workOrderDeliveryStateAppendix);

    private static OrderMatch CompareStatus(
        DeliveryState? status,
        string? statusAppendix,
        DeliveryState workOrderDeliveryState,
        string? workOrderDeliveryStateAppendix)
    {
        var statusMatched = status == workOrderDeliveryState;
        var appendixMatched = string.Equals(
            NormalizeAppendix(statusAppendix),
            NormalizeAppendix(workOrderDeliveryStateAppendix),
            StringComparison.OrdinalIgnoreCase);

        return statusMatched && appendixMatched ? OrderMatch.Order : OrderMatch.Critical;
    }

    private static string NormalizeAppendix(string? value) => (value ?? string.Empty).Trim();
}
