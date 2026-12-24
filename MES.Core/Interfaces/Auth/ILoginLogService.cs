using MES.Core.DTOs.Auth;
using MES.Core.Models;

namespace MES.Core.Interfaces.Auth;

public interface ILoginLogService
{
    /// <summary>
    /// 分页查询登录日志（按时间倒序）。
    /// keyword 模糊匹配 用户名 / 姓名 / IP / 失败原因 / User-Agent；success 为空表示不限；日期为闭区间（含起止当日）。
    /// </summary>
    Task<PagedResult<LoginLogDto>> GetPagedAsync(
        int pageIndex, int pageSize,
        string? keyword = null,
        bool? success = null,
        DateTime? dateFrom = null,
        DateTime? dateTo = null,
        bool isDescending = true);
}
