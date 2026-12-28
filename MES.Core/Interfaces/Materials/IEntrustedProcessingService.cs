using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Shared;
using MES.Core.Models;

namespace MES.Core.Interfaces.Materials;

/// <summary>
/// 对外加工列表服务（扁平单表，单号 + 项次；不走工单）。
/// 本期仅登记与加工费计价，仓库联动/完成判定暂缓。
/// </summary>
public interface IEntrustedProcessingService
{
    Task<PagedResult<EntrustedProcessingDto>> GetPagedAsync(EntrustedProcessingQueryParams query);

    /// <summary>批量新建：一个单号 + 多项次，同一事务内落库，返回全部新建行。</summary>
    Task<List<EntrustedProcessingDto>> CreateBatchAsync(CreateEntrustedProcessingBatchRequest request);

    /// <summary>按加工单号取整单全部项次（按项次升序）。</summary>
    Task<List<EntrustedProcessingDto>> GetBatchByOrderNoAsync(string orderNo);

    /// <summary>
    /// 整单更新：按单号定位，保留带 Id 的项次、新增 Id=0 项次、删除未提交项次，项次重排 1..N，返回更新后整单。
    /// </summary>
    Task<List<EntrustedProcessingDto>> UpdateBatchAsync(UpdateEntrustedProcessingBatchRequest request);

    Task DeleteAsync(int id);

    /// <summary>按项次 Id 批量打印（生成 PDF 字节流）。</summary>
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null);
}
