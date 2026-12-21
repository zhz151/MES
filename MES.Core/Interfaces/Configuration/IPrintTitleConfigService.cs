using MES.Core.DTOs.Configuration;

namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 打印配置（「系统-打印配置」）—— 统一前缀 + 细类标题覆盖。
/// </summary>
public interface IPrintTitleConfigService
{
    /// <summary>读取当前配置（注册表全量清单 + DB 覆盖值合并）。</summary>
    Task<PrintTitleConfigDto> GetAsync();

    /// <summary>保存配置（单行前缀 upsert + 覆盖行 upsert/空即删），保存后刷新解析器快照。</summary>
    Task<bool> SaveAsync(PrintTitleConfigDto dto);

    /// <summary>从数据库刷新 PrintTitleResolver 静态快照（启动时与保存后调用）。</summary>
    Task RefreshSnapshotAsync();
}
