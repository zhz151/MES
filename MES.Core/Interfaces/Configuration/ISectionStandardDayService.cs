using MES.Core.DTOs.Configuration;
using MES.Core.Models;

namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 工段标准天数（「周期-工段天数」）—— 现场可配的生产周期系数表。
/// </summary>
public interface ISectionStandardDayService
{
    /// <summary>分页查询：行集 = 已启用工段（LEFT JOIN 标准天数），未配置天数的工段 Id=0。</summary>
    Task<PagedResult<SectionStandardDayDto>> GetPagedAsync(QueryParams query);

    /// <summary>按 SectionKey 新增或更新标准天数（工段须存在且已启用）。</summary>
    Task<bool> SaveAsync(SectionStandardDayDto dto);
}
