using MES.Core.Models;

using MES.Core.DTOs.Shared;
using MES.Core.DTOs.StandardRegister;
namespace MES.Core.Interfaces.StandardRegister;

public interface ISubStandardQuickViewService
{
    Task<PagedResult<SubStandardQuickViewDto>> GetPagedAsync(QueryParams query);
    Task<SubStandardQuickViewDto> GetByIdAsync(int id);
    Task<SubStandardQuickViewDto> CreateAsync(CreateSubStandardQuickViewRequest request);
    Task<SubStandardQuickViewDto> UpdateAsync(int id, UpdateSubStandardQuickViewRequest request);
    Task DeleteAsync(int id);
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>子标准速览「化学分析(成品)」列去重候选值（化学检验「检验标准」下拉用）</summary>
    Task<List<string>> GetChemicalCompositionOptionsAsync();

    /// <summary>按标准号取子标准速览（未命中返回 null；理化检验「检验标准」按批次标准号自动匹配用）</summary>
    Task<SubStandardQuickViewDto?> GetByStandardNoAsync(string standardNo);

    /// <summary>各理化检测项目列去重候选值（硬度三列 + 晶粒度/点腐蚀/晶间腐蚀/室温拉伸/金相/压扁/扩口）</summary>
    Task<Dictionary<string, List<string>>> GetTestStandardOptionsAsync();

    /// <summary>批量打印选中记录</summary>
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns);
}
