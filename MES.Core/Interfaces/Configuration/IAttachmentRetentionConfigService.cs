using MES.Core.DTOs.Configuration;

namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 附件保留期配置（「系统-附件保留期」）—— 单行配置，现场可配。
/// 替代原全局参数 AttachmentRetention 类目下的 6 个键。
/// </summary>
public interface IAttachmentRetentionConfigService
{
    /// <summary>读取当前配置（无行时返回内置默认值）。</summary>
    Task<AttachmentRetentionConfigDto> GetAsync();

    /// <summary>保存配置（单行 upsert）。</summary>
    Task<bool> SaveAsync(AttachmentRetentionConfigDto dto);
}
