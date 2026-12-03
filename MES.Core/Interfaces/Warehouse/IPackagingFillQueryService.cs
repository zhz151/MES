using MES.Core.DTOs.Warehouse;
using MES.Core.Enums;

namespace MES.Core.Interfaces.Warehouse;

/// <summary>
/// 成品包装记录只读查询（仓库上下文专用）。
/// <para>
/// 成品包装接口（api/finished-packaging/*）全部要求质量角色，仓库用户无法调用；
/// 订单成品区入库页需要「包装编号」候选与自动填充数据，故由本服务以仓库侧权限提供。
/// </para>
/// </summary>
public interface IPackagingFillQueryService
{
    /// <summary>
    /// 获取成品包装记录候选（按包装日期倒序），含该包装编号的已入库汇总。
    /// </summary>
    /// <param name="keyword">模糊搜索（包装编号 / 主生产批号），可空</param>
    /// <param name="warehouseCode">
    /// 目标仓库编码：只返回入库向与该仓库匹配的包装记录
    /// （成品库 FG → 成品库去向，备料库 FG_STOCK → 备料库去向）。空则不按去向过滤。
    /// </param>
    /// <param name="destination">
    /// 直接指定入库向：优先于 <paramref name="warehouseCode"/>（对外库 = EntrustedFinished，无对应仓库编码时使用）。
    /// </param>
    Task<List<PackagingInboundOptionDto>> GetOptionsAsync(
        string? keyword = null, string? warehouseCode = null, PackagingDestination? destination = null);
}
