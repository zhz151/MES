namespace MES.Core.Enums;

/// <summary>
/// 出库类型枚举
/// </summary>
public enum OutboundType
{
    /// <summary>
    /// 生产领料
    /// </summary>
    ProductionPick,

    /// <summary>
    /// 销售出库
    /// </summary>
    SalesOut,

    /// <summary>
    /// 退货出库
    /// </summary>
    ReturnOut,

    /// <summary>
    /// 委外穿孔（圆棒送外部穿孔）
    /// </summary>
    SubcontractOut,

    /// <summary>
    /// 委外制成品（按 WZ 委外制成品单发出/回收）
    /// </summary>
    SubcontractManufacturingOut,

    /// <summary>
    /// 其它出库
    /// </summary>
    OtherOut
}
