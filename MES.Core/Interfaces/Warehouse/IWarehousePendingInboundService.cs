using MES.Core.DTOs.Warehouse;

namespace MES.Core.Interfaces.Warehouse;

/// <summary>
/// 仓库入库页「未完成待入库」卡片数据源（仓库上下文只读查询）。
/// <para>
/// 跨上下文读取采购单 / 委外穿孔子项 / 委外制成品单，使用仓库侧授权（<c>WarehouseView</c>），
/// 避免仓库用户被物料侧角色拦截。三类查询均只返回「未完成」记录，且「未发出」不显示
/// （采购无此概念；委外穿孔要求单头已有 <c>SubcontractOut</c> 出库；委外制成品要求实发重量 &gt; 0）。
/// </para>
/// </summary>
public interface IWarehousePendingInboundService
{
    /// <summary>待入库采购单（状态 = 已下单 / 部分到货）。</summary>
    /// <param name="warehouseCode">目标仓库编码；按该库允许的物料形态过滤采购单（来源单形态 = <c>MaterialCategory</c>）。</param>
    /// <param name="keyword">关键字模糊搜索（可选）</param>
    Task<List<PendingPurchaseInboundDto>> GetPendingPurchasesAsync(string? warehouseCode, string? keyword = null);

    /// <summary>待入库委外穿孔子项（行状态未完成，且所在委外单已发出）。</summary>
    /// <param name="warehouseCode">目标仓库编码；按该库允许的物料形态过滤子项（加工后形态 = <c>MaterialCategory</c>）。</param>
    /// <param name="keyword">关键字模糊搜索（可选）</param>
    Task<List<PendingPiercingInboundDto>> GetPendingPiercingsAsync(string? warehouseCode, string? keyword = null);

    /// <summary>待入库委外制成品（未完成，且实发重量 &gt; 0 即已发出）。</summary>
    /// <param name="warehouseCode">目标仓库编码（委外制成品单无回收形态字段，暂不做形态过滤）。</param>
    /// <param name="keyword">关键字模糊搜索（可选）</param>
    Task<List<PendingSubcontractFinishedInboundDto>> GetPendingSubcontractFinishedAsync(string? warehouseCode, string? keyword = null);
}
