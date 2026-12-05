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
    /// true = 拆行模式（2026-12 改版）：待投料 7 行（完善用料单行 + 执行用料 5 阶段 + 质量补料单行）+
    /// 成购 4 行（未购 / 已购未至 / 已至在库 / 已出库未开卡）= 共 11 行（见 <c>RawMaterialLockMatrixRows.SplitRows</c>）；
    /// false（默认）= 基础 3 行。**报表总览 Tab3 与工单用料页传 true**，其余页面不传（行为不变）。
    /// </param>
    Task<RawMaterialLockPendingSummaryDto> GetPendingSummaryAsync(bool splitRows = false);

    /// <summary>
    /// 「待投料量汇总」矩阵单元格下钻：该格（备注 × 计划性）对应的工单清单。
    /// 取数口径与矩阵格同源；行键决定按哪一量筛选（执行用料原料侧 5 阶段 / 成购成品 4 阶段各自分流）。
    /// </summary>
    /// <param name="remarkKey">备注英文 Key（RawMaterialLockRemarkKeys，如 ImprovePlan / ExecutePlan），或拆行伪键（RawMaterialLockMatrixRows）</param>
    /// <param name="urgencyKey">计划性英文 Key（UrgencyLevelKeys；空 = 不限）</param>
    /// <param name="purchaseOnly">true = 成购矩阵格（成品采购计划量 &gt; 0，含单一成品采购）；false = 待投料矩阵格（排除单一成品采购）</param>
    Task<List<PendingMaterialOrderDto>> GetPendingOrderDetailsAsync(string remarkKey, string urgencyKey, bool purchaseOnly);
}
