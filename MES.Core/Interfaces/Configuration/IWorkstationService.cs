using MES.Core.Models;

using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Shared;
namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 工位管理服务接口
/// </summary>
public interface IWorkstationService
{
    /// <summary>分页查询</summary>
    Task<PagedResult<WorkstationDto>> GetPagedAsync(QueryParams query);

    /// <summary>按工位编码查询
    /// </summary>
    Task<WorkstationDto?> GetByCodeAsync(string code);

    /// <summary>
    /// 工位下拉选项（仅启用工位，扫码页「选择工位」用；仅需登录）。
    /// 2026-12-12：按登录员工档案「工段 + 报工职责」过滤 —— 普通报工/入缸看员工工段，
    /// 巡检/委外收发/轧拉坯称重看员工报工职责，自检不限制；管理员（<paramref name="isAdmin"/>）返回全部。
    /// 员工无档案或工段与职责皆空时返回空列表（由调用方提示联系管理员）。
    /// 排序：报工类型（枚举序）→ 工段 → 工位编码。
    /// </summary>
    /// <param name="loginName">登录用户名（=员工工号），用于反查员工档案</param>
    /// <param name="isAdmin">管理员放行全部工位</param>
    Task<List<WorkstationOptionDto>> GetOptionsAsync(string? loginName, bool isAdmin);

    /// <summary>新增或更新
    /// </summary>
    Task<bool> SaveAsync(WorkstationDto dto);

    /// <summary>删除</summary>
    Task<bool> DeleteAsync(int id);

    /// <summary>列头筛选上下文（自由文本列取存量去重值，枚举/工段列取标准选项）</summary>
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>批量打印（按ID）</summary>
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns);
}
