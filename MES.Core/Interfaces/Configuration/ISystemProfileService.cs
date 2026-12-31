using MES.Core.DTOs.Configuration;

namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 单位信息（「系统-单位信息」）—— 单行配置：单位名称 + 系统标题。
/// </summary>
public interface ISystemProfileService
{
    /// <summary>读取当前配置（无行时返回内置默认值）。</summary>
    Task<SystemProfileDto> GetAsync();

    /// <summary>保存配置（单行 upsert）。</summary>
    Task<bool> SaveAsync(SystemProfileDto dto);
}
