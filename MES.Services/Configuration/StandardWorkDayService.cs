using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MES.Core.Constants;
using MES.Core.DTOs.Auth;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Infrastructure;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.StandardRegister;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.DataExchange;
using MES.Core.Interfaces.Equipment;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.Order;
using MES.Core.Interfaces.StandardRegister;
using MES.Core.Interfaces.Quality;
using MES.Core.Interfaces.Warehouse;
using MES.Core.Interfaces.WorkOrder;
using MES.Core.Models;
using MES.Core.Exceptions;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Helpers;

namespace MES.Services.Configuration;

/// <summary>
/// 工段定义服务（「结构-工段」，1 工段 1 行）。
/// ⚠️ 2026-11-04 标准天数已拆至 <see cref="ISectionStandardDayService"/>（「周期」域，现场可配）；
/// 本服务只管工段主数据（显示名/稳定 Key/顺序/启用），并继续对外提供工量计算所需的
/// <see cref="GetStandardDaysMapAsync"/>（改读 SectionStandardDays，9 处消费点零改动）。
/// </summary>
public class StandardWorkDayService : IStandardWorkDayService
{
    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;

    public StandardWorkDayService(AppDbContext context, IMemoryCache cache)
    {
        _context = context;
        _cache = cache;
    }

    public async Task<PagedResult<StandardWorkDayDto>> GetPagedAsync(QueryParams query)
    {
        var queryable = _context.StandardWorkDays
            .AsNoTracking()
            .AsQueryable();

        // 关键字模糊搜索
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var keywords = query.Keyword.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var kw in keywords)
            {
                var keyword = kw;
                queryable = queryable.Where(w =>
                    w.SectionName.Contains(keyword) ||
                    (w.SectionKey != null && w.SectionKey.Contains(keyword)) ||
                    (w.Remark != null && w.Remark.Contains(keyword)));
            }
        }

        // 通用筛选
        queryable = queryable.ApplyFilters(query.Filters);

        // 排序
        var sortBy = string.IsNullOrEmpty(query.SortBy) || query.SortBy.Equals("CreatedTime", StringComparison.OrdinalIgnoreCase)
            ? "DisplayOrder"
            : query.SortBy;
        queryable = queryable.ApplySort(sortBy, query.IsDescending);

        var totalCount = await queryable.CountAsync();
        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(w => new StandardWorkDayDto
            {
                Id = w.Id,
                SectionName = w.SectionName,
                SectionKey = w.SectionKey,
                DisplayOrder = w.DisplayOrder,
                IsEnabled = w.IsEnabled,
                Remark = w.Remark
            })
            .ToListAsync();

        return new PagedResult<StandardWorkDayDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<StandardWorkDayDto?> GetByIdAsync(int id)
    {
        var entity = await _context.StandardWorkDays
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == id);

        if (entity == null)
            throw new BusinessException("工段定义配置不存在");

        return new StandardWorkDayDto
        {
            Id = entity.Id,
            SectionName = entity.SectionName,
            SectionKey = entity.SectionKey,
            DisplayOrder = entity.DisplayOrder,
            IsEnabled = entity.IsEnabled,
            Remark = entity.Remark
        };
    }

    public async Task<bool> SaveAsync(StandardWorkDayDto dto)
    {
        if (dto.Id > 0)
        {
            // 更新
            var entity = await _context.StandardWorkDays
                .FirstOrDefaultAsync(w => w.Id == dto.Id);

            if (entity == null)
                throw new BusinessException("工段定义配置不存在");

            // ⚠️ 稳定 Key 一旦落定即锁定（2026-11-04 拆表后尤为关键）：
            // 「周期-工段天数」按 SectionKey 关联，改 Key 会让天数行成为孤儿（静默丢配置）。
            // 仅允许「历史行 Key 为空 → 首次回填」这一种变更。
            var newKey = string.IsNullOrWhiteSpace(dto.SectionKey) ? null : dto.SectionKey.Trim();
            if (!string.IsNullOrEmpty(entity.SectionKey) &&
                !string.Equals(entity.SectionKey, newKey, StringComparison.OrdinalIgnoreCase))
            {
                throw new BusinessException(
                    $"工段「{entity.SectionName}」的稳定 Key「{entity.SectionKey}」已被程序引用，不可修改");
            }

            entity.SectionName = dto.SectionName;
            entity.SectionKey = newKey;
            entity.DisplayOrder = dto.DisplayOrder;
            entity.IsEnabled = dto.IsEnabled;
            entity.Remark = dto.Remark;
        }
        else
        {
            // 新增
            var entity = new StandardWorkDay
            {
                SectionName = dto.SectionName,
                SectionKey = string.IsNullOrWhiteSpace(dto.SectionKey) ? null : dto.SectionKey.Trim(),
                DisplayOrder = dto.DisplayOrder,
                IsEnabled = dto.IsEnabled,
                Remark = dto.Remark
            };
            _context.StandardWorkDays.Add(entity);
        }

        await _context.SaveChangesAsync();
        // 工段显示名（SectionName）变更 → 必须失效「Key→显示中文」映射缓存，
        // 否则生产模式定义「默认工段」、打印、各计划页默认工段等消费方最长 5 分钟内仍显示旧名
        _cache.Remove(CacheKeys.SectionNameDisplayMap);
        return true;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _context.StandardWorkDays
            .FirstOrDefaultAsync(w => w.Id == id);

        if (entity == null)
            throw new BusinessException("工段定义配置不存在");

        // 连带清理该工段的标准天数行，避免拆表后留下孤儿配置（按 SectionKey 关联）
        if (!string.IsNullOrEmpty(entity.SectionKey))
        {
            var day = await _context.SectionStandardDays
                .FirstOrDefaultAsync(x => x.SectionKey == entity.SectionKey);
            if (day != null)
                _context.SectionStandardDays.Remove(day);
        }

        _context.StandardWorkDays.Remove(entity);
        await _context.SaveChangesAsync();
        _cache.Remove(CacheKeys.SectionNameDisplayMap);
        return true;
    }

    /// <summary>
    /// 获取标准天数映射表：key=SectionKey（英文稳定标识），value=StandardDays。
    /// 消费方（工量/周期计算）应经 SectionKeys.ToKey 归一查询，兼容中文与 Key。
    /// ⚠️ 2026-11-04 拆表后改读 SectionStandardDays；口径保持原样 —— **不过滤 IsEnabled**
    /// （停用工段的天数行保留，复用时沿用；仅列表页按启用过滤）。
    /// </summary>
    public async Task<Dictionary<string, double>> GetStandardDaysMapAsync()
    {
        var rows = await _context.SectionStandardDays
            .AsNoTracking()
            .Where(w => w.SectionKey != "")
            .Select(w => new { w.SectionKey, w.StandardDays })
            .ToListAsync();

        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            // 忽略空 Key 行；Key 大小写变体视为同 Key（与 SectionNameDisplayService 口径一致）
            if (string.IsNullOrEmpty(row.SectionKey)) continue;
            result[row.SectionKey!] = row.StandardDays;
        }

        return result;
    }

    /// <summary>
    /// 获取启用工段列表：IsEnabled=true、SectionKey 非空，按 DisplayOrder 升序。
    /// </summary>
    public async Task<List<SectionInfoDto>> GetEnabledSectionsAsync()
    {
        var rows = await _context.StandardWorkDays
            .AsNoTracking()
            .Where(w => w.IsEnabled && w.SectionKey != null)
            .OrderBy(w => w.DisplayOrder)
            .ToListAsync();

        return rows
            .Select(x => new SectionInfoDto
            {
                SectionKey = x.SectionKey!,
                // 种子 SectionName 存英文 Key（如 "ColdRolling"），显示层必须中文；
                // 配置名若为合法英文 Key 视为种子值未改名 → 回退规范中文；否则（已是中文自定义名）原样采用
                SectionName = SectionKeys.IsKey(x.SectionName)
                    ? SectionKeys.ToChinese(x.SectionName) ?? x.SectionName
                    : x.SectionName,
                DisplayOrder = x.DisplayOrder,
                IsEnabled = x.IsEnabled,
                // 备注栏 = 归属分类真源（1生产 / 2生产备用 / 3检验 / 4检验备用 / 5包装入库）
                Remark = x.Remark
            })
            .ToList();
    }
}
