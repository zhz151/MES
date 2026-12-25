using MES.Core.Models;

using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Quality;
namespace MES.Core.Interfaces.Quality;

/// <summary>
/// 来料炉号登记服务接口
/// </summary>
public interface IFurnaceRegistrationService
{
    /// <summary>
    /// 获取来料炉号登记详情
    /// </summary>
    Task<FurnaceRegistrationDto?> GetByIdAsync(int id);

    /// <summary>
    /// 查询所有来料炉号登记（分页�?    /// </summary>
    Task<PagedResult<FurnaceRegistrationDto>> GetAllAsync(QueryParams query);

    /// <summary>
    /// 批量创建来料炉号登记
    /// </summary>
    Task<List<FurnaceRegistrationDto>> BatchCreateAsync(List<CreateFurnaceRegistrationRequest> requests);

    /// <summary>
    /// 更新来料炉号登记
    /// </summary>
    Task<FurnaceRegistrationDto> UpdateAsync(int id, UpdateFurnaceRegistrationRequest request);

    /// <summary>
    /// 删除来料炉号登记
    /// </summary>
    Task DeleteAsync(int id);

    /// <summary>
    /// 根据登记牌号查询关联工厂牌号
    /// </summary>
    Task<string?> LookupPlantGradeAsync(string registeredGrade);

    /// <summary>
    /// 根据炉号查询最近一条来料炉号登记（用于化学检验录入联动带出牌号）
    /// </summary>
    Task<FurnaceRegistrationDto?> LookupByFurnaceNumberAsync(string furnaceNumber);

    /// <summary>
    /// 获取筛选上下文（各列的 DISTINCT 值，用于 ExcelFilter�?    /// </summary>
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>批量打印选中记录</summary>
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns);

    /// <summary>
    /// 化学成分符合性检查（提交前确认用，仅返回提示消息，不阻断提交）
    /// </summary>
    Task<List<FurnaceCompositionCheckResult>> CheckCompositionAsync(List<FurnaceCompositionCheckRow> rows);
}
