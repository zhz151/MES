using MES.Core.Models;

using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Quality;
namespace MES.Core.Interfaces.Quality;

/// <summary>
/// NCR 不合格品报告服务接口
/// </summary>
public interface INcrService
{
    /// <summary>分页查询</summary>
    Task<PagedResult<NcrDto>> GetAllAsync(QueryParams query);

    /// <summary>获取详情</summary>
    Task<NcrDto?> GetByIdAsync(int id);

    /// <summary>创建</summary>
    Task<NcrDto> CreateAsync(CreateNcrRequest request);

    /// <summary>更新</summary>
    Task<NcrDto> UpdateAsync(int id, UpdateNcrRequest request);

    /// <summary>删除</summary>
    Task DeleteAsync(int id);

    /// <summary>状态变更
    /// </summary>
    Task<NcrDto> UpdateStatusAsync(int id, UpdateNcrStatusRequest request);

    /// <summary>根据生产批号调取批次信息（用于新建页自动填充）
    /// </summary>
    Task<NcrLookupResultDto?> LookupBatchAsync(string batchNo);

    /// <summary>取不合格报告来源关联的照片（主动来源传 feedbackId；巡检来源传 patrolId；被动来源传 groupKey，同 Ncr.SourceGroupKey）</summary>
    Task<List<NcrSourcePhotoGroupDto>> GetSourcePhotosAsync(string? groupKey, int? feedbackId, int? patrolId = null);

    /// <summary>获取筛选上下文</summary>
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>获取待处理批次卡片数据（分析过程检验和成品检验）</summary>
    Task<List<NcrPendingCheckDto>> GetPendingChecksAsync();

    /// <summary>获取不合格品月度汇总（来源类型→责任类别→责任单位/工段→处置方式 四级，自检反馈/巡检按批统计）</summary>
    Task<NcrMonthlySummaryDto> GetMonthlySummaryAsync();

    /// <summary>打印选中 NCR（生成 PDF）</summary>
    Task<byte[]> PrintSelectedAsync(int[] ids, List<PrintColumnDef> columns);

    /// <summary>打印选中列表（按当前可见列渲染列表 PDF，Mode A 前端已准备数据）</summary>
    Task<byte[]> PrintNcrListAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns);
}
