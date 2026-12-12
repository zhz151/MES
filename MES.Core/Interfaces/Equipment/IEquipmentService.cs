using MES.Core.Models;

using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Equipment;
namespace MES.Core.Interfaces.Equipment;

public interface IEquipmentService
{
    Task<PagedResult<EquipmentListDto>> GetPagedAsync(EquipmentQueryParams query);
    Task<EquipmentDetailDto> GetByIdAsync(int id);
    Task<List<EquipmentListDto>> GetAllAsync();

    /// <summary>设备下拉选项（精简字段，供维修工单建单等「仅需登录」页面使用）</summary>
    Task<List<EquipmentOptionDto>> GetOptionsAsync();

    /// <summary>取下一个可用的设备编码（EQ-### 连续流水），供新建页自动填入</summary>
    Task<List<string>> GetNextCodesAsync(int count);

    /// <summary>区域车间候选 = 区域车间字典（启用项）∪ 设备台账现有 Location 值</summary>
    Task<List<string>> GetLocationOptionsAsync();
    Task<EquipmentDetailDto> CreateAsync(CreateEquipmentRequest request);
    Task<EquipmentDetailDto> UpdateAsync(int id, UpdateEquipmentRequest request);
    Task DeleteAsync(int id);
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns);
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>设备台账提醒：待点检/待保养逾期设备汇总（各组取前 take 条）</summary>
    Task<EquipmentAttentionSummaryDto> GetAttentionSummaryAsync(int take);
}
