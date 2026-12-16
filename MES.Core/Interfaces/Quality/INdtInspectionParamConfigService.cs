using MES.Core.DTOs.Quality;

namespace MES.Core.Interfaces.Quality;

/// <summary>
/// 无损检验报告参数默认值配置服务（按检验项目一行：涡流 / 超声波）。
/// 新建报告页选中检验项目时按此配置带出参数默认值；修改只改本配置表，不影响已保存报告。
/// </summary>
public interface INdtInspectionParamConfigService
{
    /// <summary>读取两类检验项目的参数配置（缺行时返回内置默认值）。</summary>
    Task<List<NdtInspectionParamConfigDto>> GetAllAsync();

    /// <summary>保存参数配置（按检验项目 upsert）。</summary>
    Task<bool> SaveAsync(List<NdtInspectionParamConfigDto> configs);
}
