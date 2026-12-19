using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Shared;
using MES.Core.Models;

namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 区域车间（本厂车间/区域）服务接口。底层复用通用字典 DictValueDefinition。
/// </summary>
public interface IWorkshopAreaService
{
    /// <summary>分页查询</summary>
    Task<PagedResult<WorkshopAreaDto>> GetPagedAsync(QueryParams query);

    /// <summary>启用车间的名称候选（巡检在产单位、设备所在区域、委外本厂车间下拉共用）</summary>
    Task<List<string>> GetOptionsAsync();

    /// <summary>新增或更新</summary>
    Task<bool> SaveAsync(WorkshopAreaDto dto);

    /// <summary>删除</summary>
    Task<bool> DeleteAsync(int id);

    /// <summary>列头筛选上下文（ExcelFilter 下拉选项）</summary>
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>批量打印（勾选行）</summary>
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null);
}
