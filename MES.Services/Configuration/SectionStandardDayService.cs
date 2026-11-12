using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MES.Core.DTOs.Configuration;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Helpers;

namespace MES.Services.Configuration;

/// <summary>
/// 工段标准天数（「周期-工段天数」）服务 —— 现场可按实际产能状况调整。
/// 2026-11-04 自「结构-工段」（StandardWorkDay）拆出：
/// 工段集合与显示名归「结构」域（仅管理员维护），标准天数归「周期」域（现场可配）。
///
/// 行集口径：仅列「结构-工段」中已启用的工段（LEFT JOIN 标准天数，未配置时 Id=0、天数 0）。
/// 停用工段的天数行保留不删（槽位复用时沿用）；<see cref="IStandardWorkDayService.GetStandardDaysMapAsync"/>
/// 读取全量行（不过滤启用状态），保持既有工量口径不变。
/// 保存后全量刷新工单执行读模型（级联订单读模型）与用料计划总览。
/// </summary>
public class SectionStandardDayService : ISectionStandardDayService
{
    private readonly AppDbContext _context;
    private readonly IServiceScopeFactory _scopeFactory;

    public SectionStandardDayService(AppDbContext context, IServiceScopeFactory scopeFactory)
    {
        _context = context;
        _scopeFactory = scopeFactory;
    }

    public async Task<PagedResult<SectionStandardDayDto>> GetPagedAsync(QueryParams query)
    {
        var sections = _context.StandardWorkDays
            .AsNoTracking()
            .Where(s => s.IsEnabled && s.SectionKey != null);
        var days = _context.SectionStandardDays.AsNoTracking();

        var queryable = from s in sections
                        join d in days on s.SectionKey equals d.SectionKey into grouped
                        from d in grouped.DefaultIfEmpty()
                        select new SectionStandardDayDto
                        {
                            Id = d == null ? 0 : d.Id,
                            SectionKey = s.SectionKey!,
                            SectionName = s.SectionName,
                            DisplayOrder = s.DisplayOrder,
                            StandardDays = d == null ? 0 : d.StandardDays,
                            Remark = d == null ? null : d.Remark,
                        };

        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(x =>
                x.SectionName.Contains(kw) ||
                x.SectionKey.Contains(kw) ||
                (x.Remark != null && x.Remark.Contains(kw)));
        }

        var totalCount = await queryable.CountAsync();
        var items = await ApplySort(queryable, query.SortBy, query.IsDescending)
            .Skip(query.Skip)
            .Take(query.PageSize)
            .ToListAsync();

        return new PagedResult<SectionStandardDayDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<bool> SaveAsync(SectionStandardDayDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.SectionKey))
            throw new BusinessException("工段 Key 不能为空");
        if (dto.StandardDays < 0 || dto.StandardDays > 365)
            throw new BusinessException($"工段「{dto.SectionName}」的标准天数须在 0~365 天之间");

        var sectionKey = dto.SectionKey.Trim();

        // 只能配「结构-工段」中已启用的工段（停用工段不可在此修改，避免误改隐藏行）
        var section = await _context.StandardWorkDays
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.SectionKey == sectionKey);
        if (section == null)
            throw new BusinessException($"工段「{sectionKey}」不存在，请先在「结构-工段」中维护");
        if (!section.IsEnabled)
            throw new BusinessException($"工段「{section.SectionName}」已停用，请先在「结构-工段」中启用后配置标准天数");

        var entity = await _context.SectionStandardDays
            .FirstOrDefaultAsync(x => x.SectionKey == sectionKey);
        if (entity == null)
        {
            _context.SectionStandardDays.Add(new SectionStandardDay
            {
                SectionKey = sectionKey,
                StandardDays = dto.StandardDays,
                Remark = dto.Remark,
            });
        }
        else
        {
            entity.StandardDays = dto.StandardDays;
            entity.Remark = dto.Remark;
        }

        var saved = await _context.SaveChangesAsync() > 0;
        if (saved)
            await ConfigurationReadModelRefresher.RefreshAllAsync(_scopeFactory, _context);
        return saved;
    }

    private static IQueryable<SectionStandardDayDto> ApplySort(
        IQueryable<SectionStandardDayDto> query, string? sortBy, bool isDescending)
    {
        var key = string.IsNullOrEmpty(sortBy) ? "displayorder" : sortBy.ToLowerInvariant();
        return key switch
        {
            "sectionkey" => isDescending ? query.OrderByDescending(x => x.SectionKey) : query.OrderBy(x => x.SectionKey),
            "sectionname" => isDescending ? query.OrderByDescending(x => x.SectionName) : query.OrderBy(x => x.SectionName),
            "standarddays" => isDescending ? query.OrderByDescending(x => x.StandardDays) : query.OrderBy(x => x.StandardDays),
            "remark" => isDescending ? query.OrderByDescending(x => x.Remark) : query.OrderBy(x => x.Remark),
            _ => isDescending ? query.OrderByDescending(x => x.DisplayOrder) : query.OrderBy(x => x.DisplayOrder),
        };
    }
}
