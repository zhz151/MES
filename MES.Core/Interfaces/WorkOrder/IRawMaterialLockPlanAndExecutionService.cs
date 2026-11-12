using MES.Core.DTOs.WorkOrder;
namespace MES.Core.Interfaces.WorkOrder;

/// <summary>
/// 待投料量汇总服务接口
/// （2026-10-15 起：原「原锁计划及执行」列表页连同 GetPagedAsync / SetPreExecuteFlagsAsync / PrintFileAsync
/// 一并删除，本接口只服务 报表总览 Tab3 与 工单用料页）
/// </summary>
public interface IRawMaterialLockPlanAndExecutionService
{
    /// <summary>「待投料量汇总」（标量 + 待投料矩阵，全部数值 kg）</summary>
    /// <param name="splitRows">
    /// true = 拆行模式（2026-09-17）：完善用料计划档拆「未完整 = 未计划+部分 / 已计划 = 满足+超量」，
    /// 执行用料计划档拆「未购 = 未购量 &gt; 0 / 在途 = 在途量 &gt; 0」；
    /// false（默认）= 基础 4 行。**仅报表总览 Tab3 传 true**，其余页面不传（行为不变）。
    /// </param>
    Task<RawMaterialLockPendingSummaryDto> GetPendingSummaryAsync(bool splitRows = false);

    /// <summary>
    /// 「待投料量汇总」矩阵单元格下钻：该格（备注 × 计划性）对应的工单清单。
    /// 取数口径与矩阵格同源；「现用料计划」取值范围由行键决定（见 <c>RawMaterialLockMatrixRows.ToPlanStatuses</c>）。
    /// </summary>
    /// <param name="remarkKey">备注英文 Key（RawMaterialLockRemarkKeys，如 ImprovePlan / ExecutePlan），或拆行伪键（RawMaterialLockMatrixRows）</param>
    /// <param name="urgencyKey">计划性英文 Key（UrgencyLevelKeys；空 = 不限）</param>
    /// <param name="purchaseOnly">true = 成购矩阵格（成品采购计划量 &gt; 0，含单一成品采购）；false = 待投料矩阵格（排除单一成品采购）</param>
    Task<List<PendingMaterialOrderDto>> GetPendingOrderDetailsAsync(string remarkKey, string urgencyKey, bool purchaseOnly);
}
