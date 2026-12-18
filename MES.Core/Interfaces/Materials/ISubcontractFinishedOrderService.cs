using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Shared;
using MES.Core.Models;

namespace MES.Core.Interfaces.Materials;

/// <summary>
/// 委外制成品单服务（扁平单行；出库/回收入库以 SourceOrderNo = 单号关联）
/// </summary>
public interface ISubcontractFinishedOrderService
{
    /// <param name="query">分页与筛选参数</param>
    /// <param name="linkFilter">未完成卡片点击联动筛选（null = 不筛选）</param>
    Task<PagedResult<SubcontractFinishedOrderDto>> GetPagedAsync(SubcontractFinishedOrderQueryParams query, SubcontractFinishedLinkFilterDto? linkFilter = null);
    Task<SubcontractFinishedOrderDto> GetByIdAsync(int id);

    /// <summary>委外制成品未完成（委外单位×工单紧急性，在外未回 = Max(0, 实发-已回收)）</summary>
    Task<SubcontractFinishedInProgressResultDto> GetInProgressAsync();

    /// <summary>
    /// 委外制成品未完成二维表单元格下钻：一行 = 一张委外制成品单（WZ 单号），
    /// 在外未回量 = Max(0, 实发 − 已回收)（与格值同源同口径，故弹窗合计 ≡ 格值）；
    /// supplierName = null 不限委外单位；urgencyKey = null 不限，空串 = 仅未分级。
    /// </summary>
    Task<List<SubcontractFinishedInProgressOrderDto>> GetInProgressOrdersAsync(string? supplierName, string? urgencyKey = null);

    /// <summary>委外制成品月度（委外单位×1~12月，发/回按真实出库/入库日期）</summary>
    Task<SubcontractFinishedMonthlyResultDto> GetMonthlyAsync();
    Task<SubcontractFinishedOrderDto> CreateAsync(CreateSubcontractFinishedOrderRequest request);
    Task<SubcontractFinishedOrderDto> UpdateAsync(int id, UpdateSubcontractFinishedOrderRequest request);
    Task DeleteAsync(int id);

    /// <summary>单号是否存在（供仓库出库/入库校验来源单号）</summary>
    Task<bool> ExistsByOrderNoAsync(string orderNo);

    /// <summary>批量打印（按选中 Id；columns 为空则按服务端全字段投影）</summary>
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null);

    /// <summary>
    /// 按单号汇总回收入库批，回写回收支数/重量并按要求回收率重算完成状态。
    /// 由仓库入库（含删除/修改）后调用；单号不存在时静默返回。
    /// </summary>
    Task SyncRecoveryAsync(string orderNo);
}
