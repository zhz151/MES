using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Infrastructure;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Infrastructure;

namespace MES.Services.Infrastructure;

public class OperationLogService : IOperationLogService
{
    private readonly AppDbContext _context;
    private readonly ICurrentUser? _currentUser;

    public OperationLogService(AppDbContext context, ICurrentUser? currentUser = null)
    {
        _context = context;
        _currentUser = currentUser;
    }

    public async Task AddLogAsync(string module, int entityId, string operationType, string? detail = null, string? entityNo = null)
    {
        // 超级管理员的操作信息不记录
        if (_currentUser?.IsAdmin() == true)
            return;

        var operatorName = await ResolveOperatorNameAsync();

        var log = new OperationLog
        {
            Module = TruncateText(module, 20),
            EntityId = entityId,
            EntityNo = TruncateOrNull(entityNo, 100),
            OperationType = TruncateText(operationType, 20),
            OperatorName = operatorName,
            Detail = TruncateOrNull(detail, 2000)
        };
        _context.OperationLogs.Add(log);
        await _context.SaveChangesAsync();
    }

    public async Task<List<OperationLogDto>> GetLogsAsync(string module, int entityId)
    {
        return await _context.OperationLogs
            .Where(l => l.Module == module && l.EntityId == entityId)
            .OrderByDescending(l => l.CreatedTime)
            .Select(l => new OperationLogDto
            {
                Id = l.Id,
                Module = l.Module,
                EntityNo = l.EntityNo,
                OperationType = l.OperationType,
                Detail = l.Detail,
                OperatorName = l.OperatorName,
                CreatedBy = l.CreatedBy,
                CreatedTime = l.CreatedTime
            })
            .ToListAsync();
    }

    public async Task<PagedResult<OperationLogDto>> GetPagedAsync(
        int pageIndex, int pageSize,
        string? keyword = null,
        string? module = null,
        string? operationType = null,
        DateTime? dateFrom = null,
        DateTime? dateTo = null,
        bool isDescending = true)
    {
        if (pageIndex < 1) pageIndex = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 5000) pageSize = 5000;

        var query = _context.OperationLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            query = query.Where(l =>
                l.Module.Contains(kw)
                || l.OperationType.Contains(kw)
                || (l.EntityNo ?? "").Contains(kw)
                || (l.OperatorName ?? "").Contains(kw)
                || (l.Detail ?? "").Contains(kw));
        }

        if (!string.IsNullOrWhiteSpace(module))
        {
            var m = module.Trim();
            query = query.Where(l => l.Module == m);
        }

        if (!string.IsNullOrWhiteSpace(operationType))
        {
            var t = operationType.Trim();
            query = query.Where(l => l.OperationType == t);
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
            .Select(l => new OperationLogDto
            {
                Id = l.Id,
                Module = l.Module,
                EntityNo = l.EntityNo,
                OperationType = l.OperationType,
                Detail = l.Detail,
                OperatorName = l.OperatorName,
                CreatedBy = l.CreatedBy,
                CreatedTime = l.CreatedTime
            })
            .ToListAsync();

        return new PagedResult<OperationLogDto>
        {
            Items = rows,
            TotalCount = totalCount,
            PageIndex = pageIndex,
            PageSize = pageSize
        };
    }

    /// <summary>
    /// 解析操作人显示名 = 「用户名（姓名）」，无姓名时仅用户名；无法解析时返回 null（DTO 回退 CreatedBy）
    /// </summary>
    private async Task<string?> ResolveOperatorNameAsync()
    {
        var userName = _currentUser?.GetUserName();
        if (string.IsNullOrWhiteSpace(userName) || userName == "system")
            return null;

        var fullName = await _context.Users.AsNoTracking()
            .Where(u => u.UserName == userName)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync();

        var display = string.IsNullOrWhiteSpace(fullName)
            ? userName
            : $"{userName}（{fullName}）";
        return TruncateOrNull(display, 120);
    }

    private static string TruncateText(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static string? TruncateOrNull(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return null;
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
