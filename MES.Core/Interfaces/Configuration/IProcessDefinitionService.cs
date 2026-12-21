using MES.Core.Models;

using MES.Core.DTOs.Configuration;

namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 生产模式定义服务接口：配置表管理 + 显示映射 + 冷轧类判定。
/// </summary>
public interface IProcessDefinitionService
{
    /// <summary>分页查询</summary>
    Task<PagedResult<ProcessDefinitionDto>> GetPagedAsync(QueryParams query);

    /// <summary>根据 ID 获取</summary>
    Task<ProcessDefinitionDto?> GetByIdAsync(int id);

    /// <summary>新增或更新</summary>
    Task<bool> SaveAsync(ProcessDefinitionDto dto);

    /// <summary>删除</summary>
    Task<bool> DeleteAsync(int id);

    /// <summary>
    /// 获取启用生产模式列表（IsEnabled=true 且按 DisplayOrder 升序），下拉/展示层动态化用。
    /// </summary>
    Task<List<ProcessInfoDto>> GetEnabledProcessesAsync();

    /// <summary>获取 Key → 显示中文 映射（配置表优先，兜底 ProcessKeys），IMemoryCache 5 分钟</summary>
    Task<IReadOnlyDictionary<string, string>> GetProcessNameMapAsync();

    /// <summary>归一为显示中文：Key → 中文；已是中文原样返回；未知返回 null</summary>
    Task<string?> ToDisplayAsync(string? keyOrName);

    /// <summary>获取冷轧或冷拔 Key 集合（IsColdRoll || IsColdDraw），IMemoryCache 5 分钟</summary>
    Task<HashSet<string>> GetColdRollOrDrawKeysAsync();

    /// <summary>
    /// 获取各生产模式的前置工段映射（ProcessKey / ProcessName → 必须先记录的工段 Key）：
    /// 冷轧类 → ColdRolling；冷拔（拉机）类 → ColdDraw；其它变形类（默认工段首项为 OtherDeformation，如弯管/打波/打翅）→ OtherDeformation。
    /// 无前置要求的生产模式不在字典中。IMemoryCache 5 分钟。
    /// </summary>
    Task<Dictionary<string, string>> GetSectionPrerequisiteMapAsync();

    /// <summary>
    /// 获取冷轧或冷拔生产模式选项（IsColdRoll || IsColdDraw，**且 IsEnabled=true 仅启用生产模式**，按 DisplayOrder 升序），
    /// 机型下拉/工段 Tab/机台组配置生产模式多选动态化用；禁用生产模式不参与归组/机台数配置/工段 Tab。
    /// </summary>
    Task<List<ProcessInfoDto>> GetColdRollOrDrawOptionsAsync();

    /// <summary>
    /// 获取各生产模式的「主工段」映射（ProcessKey / ProcessName → MainSection，SectionKey）。
    /// 用于「相应工段序」等需要以主工段代表该生产模式的场景；未配置主工段的生产模式不在字典中。
    /// IMemoryCache 5 分钟，配置保存/删除后失效。
    /// </summary>
    Task<Dictionary<string, string>> GetMainSectionMapAsync();

    /// <summary>
    /// 获取「别名 → 稳定 ProcessKey」归一映射（OrdinalIgnoreCase）：
    /// 配置表全量 ProcessKey→ProcessKey、ProcessName→ProcessKey（不过滤禁用），
    /// 叠加 ProcessKeys.ChineseToKey（旧中文兜底）与 ProcessKeys.All 自映射。
    /// 用于消除「ProcessGroup.ProcessName / CurrentGroupName / NextProcess 混存英文 Key 与显示名」导致的比较失配。
    /// IMemoryCache 5 分钟，配置保存/删除后失效。
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> GetProcessKeyAliasMapAsync();
}
