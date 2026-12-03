using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Shared;
using MES.Core.Models;

namespace MES.Core.Interfaces.Materials;

/// <summary>
/// 委外制成品单服务（扁平单行；出库/回收入库以 SourceOrderNo = 单号关联）
/// </summary>
public interface ISubcontractFinishedOrderService
{
    Task<PagedResult<SubcontractFinishedOrderDto>> GetPagedAsync(SubcontractFinishedOrderQueryParams query);
    Task<SubcontractFinishedOrderDto> GetByIdAsync(int id);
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
