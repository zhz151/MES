namespace MES.Core.Enums;

/// <summary>
/// 成品包装「入库向」：这一包最终进入哪一类仓库。
/// <para>
/// 一条包装记录只能有一个去向（一包即一包），入库时据此校验目标仓库是否匹配。
/// 默认按主生产批次的制造物品推导：<see cref="OrderMatch.Stock"/> → <see cref="FinishedStock"/>，
/// 其余（订单成品 / 临界成品）→ <see cref="FinishedGoods"/>；对外加工批次强制 <see cref="EntrustedFinished"/>。
/// </para>
/// </summary>
public enum PackagingDestination
{
    /// <summary>成品库（订单成品 / 临界成品，对应仓库编码 FG）</summary>
    FinishedGoods,

    /// <summary>备料库（备料成品，对应仓库编码 FG_STOCK）</summary>
    FinishedStock,

    /// <summary>
    /// 对外库（对外加工产出，落独立台账 <c>EntrustedInventoryBatch</c>，不对应任何仓库编码）。
    /// <para>对外加工批次强制此去向，非对外批次不可选；入库侧从「对外加工成品入库」台账读取。</para>
    /// </summary>
    EntrustedFinished
}
