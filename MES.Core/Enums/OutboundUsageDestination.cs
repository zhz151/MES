namespace MES.Core.Enums;

/// <summary>
/// 出库领用去向（仅生产领料出库使用）
/// </summary>
public enum OutboundUsageDestination
{
    /// <summary>
    /// 本工单（出库单工单号 = 入库批工单号）
    /// </summary>
    SelfWorkOrder,

    /// <summary>
    /// 其它工单（出库单工单号 ≠ 入库批工单号，工单号由用户手填）
    /// </summary>
    OtherWorkOrder,

    /// <summary>
    /// 非工单（不归属任何工单）
    /// </summary>
    NotWorkOrder
}
