using MES.Core.DTOs.Configuration;

namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 默认工艺周期（「周期-默认天数」）—— 单行配置，现场可配。
/// 替代原全局参数 DefaultValue 类目下的 StandardCycle / DefaultProcessCycle 两键。
/// </summary>
public interface IProcessCycleDefaultService
{
    /// <summary>读取当前配置（无行时返回内置默认 3 / 22）。</summary>
    Task<ProcessCycleDefaultDto> GetAsync();

    /// <summary>保存配置（单行 upsert），成功后刷新受影响读模型。</summary>
    Task<bool> SaveAsync(ProcessCycleDefaultDto dto);
}
