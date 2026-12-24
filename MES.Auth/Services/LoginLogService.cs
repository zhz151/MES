using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Auth;
using MES.Core.Interfaces.Auth;
using MES.Core.Models;
using MES.Data;

namespace MES.Auth.Services;

public class LoginLogService : ILoginLogService
{
    private readonly AppDbContext _context;

    public LoginLogService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<PagedResult<LoginLogDto>> GetPagedAsync(
        int pageIndex, int pageSize,
        string? keyword = null,
        bool? success = null,
        DateTime? dateFrom = null,
        DateTime? dateTo = null,
        bool isDescending = true)
    {
        if (pageIndex < 1) pageIndex = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 5000) pageSize = 5000;

        var query = _context.LoginLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            query = query.Where(l =>
                l.UserName.Contains(kw)
                || (l.FullName ?? "").Contains(kw)
                || (l.Ip ?? "").Contains(kw)
                || (l.FailReason ?? "").Contains(kw)
                || (l.UserAgent ?? "").Contains(kw));
        }

        if (success.HasValue)
        {
            var want = success.Value;
            query = query.Where(l => l.Success == want);
        }

        if (dateFrom.HasValue)
        {
            var from = dateFrom.Value.Date;
            query = query.Where(l => l.CreatedTime >= from);
        }

        if (dateTo.HasValue)
        {
            // 闭区间：含结束当日全天
            var toExclusive = dateTo.Value.Date.AddDays(1);
            query = query.Where(l => l.CreatedTime < toExclusive);
        }

        var totalCount = await query.CountAsync();

        query = isDescending
            ? query.OrderByDescending(l => l.CreatedTime).ThenByDescending(l => l.Id)
            : query.OrderBy(l => l.CreatedTime).ThenBy(l => l.Id);

        var rows = await query
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .Select(l => new LoginLogDto
            {
                Id = l.Id,
                UserName = l.UserName,
                FullName = l.FullName,
                UserId = l.UserId,
                Success = l.Success,
                FailReason = l.FailReason,
                Ip = l.Ip,
                UserAgent = l.UserAgent,
                CreatedTime = l.CreatedTime
            })
            .ToListAsync();

        return new PagedResult<LoginLogDto>
        {
            Items = rows,
            TotalCount = totalCount,
            PageIndex = pageIndex,
            PageSize = pageSize
        };
    }
}
