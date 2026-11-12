using MES.Core.Models;

using MES.Core.DTOs.Configuration;
namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 工段定义服务接口（工段主数据 + 标准天数）
/// </summary>
public interface IStandardWorkDayService
{
    /// <summary>分页查询</summary>
    Task<PagedResult<StandardWorkDayDto>> GetPagedAsync(QueryParams query);

    /// <summary>根据 ID 获取</summary>
    Task<StandardWorkDayDto?> GetByIdAsync(int id);

    /// <summary>新增或更新
    /// </summary>
    Task<bool> SaveAsync(StandardWorkDayDto dto);

    /// <summary>删除</summary>
    Task<bool> DeleteAsync(int id);

    /// <summary>
    /// 获取标准天数映射表：key=SectionKey（英文稳定标识），value=StandardDays。
    /// 一个工段恰一行（UNIQUE(SectionKey)），无牌号前缀维度。
    /// </summary>
    Task<Dictionary<string, double>> GetStandardDaysMapAsync();

    /// <summary>
    /// 获取启用工段列表（IsEnabled=true 且按 DisplayOrder 升序），展示层动态化用。
    /// </summary>
    Task<List<SectionInfoDto>> GetEnabledSectionsAsync();
}
