using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MES.Core.Constants;
using MES.Core.Interfaces.Configuration;
using MES.Data;
using MES.Data.Entities.Configuration;

namespace MES.Services.Configuration;

/// <summary>
/// 工段显示名解析服务：Key（英文，存储）↔ 中文（显示）双向转换。
/// 显示名优先取配置表 StandardWorkDays.SectionName（按 SectionKey，一工段一行），
/// 缺行/禁用时兜底 SectionDefs 规范中文，保证 42 个 Key 全覆盖。
/// </summary>
public class SectionNameDisplayService : ISectionNameDisplayService
{
    private const string CacheKey = CacheKeys.SectionNameDisplayMap;

    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;

    public SectionNameDisplayService(AppDbContext context, IMemoryCache cache)
    {
        _context = context;
        _cache = cache;
    }

    public async Task<IReadOnlyDictionary<string, string>> GetSectionNameMapAsync()
    {
        return (await _cache.GetOrCreateAsync(CacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            // 分组按 OrdinalIgnoreCase，map 也必须一致（SectionKey 大小写变体视为同 Key）
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // 配置表：一个工段恰一行（UNIQUE(SectionKey)，2026-10-14 删除牌号前缀后无覆盖行）
            var rows = await _context.StandardWorkDays
                .AsNoTracking()
                .Where(w => w.SectionKey != null)
                .ToListAsync();

            foreach (var row in rows)
            {
                if (string.IsNullOrEmpty(row.SectionName)) continue;
                // 种子 SectionName 存英文 Key（如 "ColdRolling"），显示层必须中文；
                // 配置名若为合法英文 Key 视为种子值未改名 → 回退规范中文；否则（已是中文自定义名）原样采用
                map[row.SectionKey!] = SectionKeys.IsKey(row.SectionName)
                    ? SectionKeys.ToChinese(row.SectionName) ?? row.SectionName
                    : row.SectionName;
            }

            // 兜底：SectionDefs 规范中文，保证 40 Key 全覆盖
            foreach (var kvp in SectionKeys.KeyToChinese)
            {
                map.TryAdd(kvp.Key, kvp.Value);
            }

            return (IReadOnlyDictionary<string, string>)map;
        }))!;
    }

    public async Task<string?> ToDisplayAsync(string? keyOrName)
    {
        if (string.IsNullOrEmpty(keyOrName)) return null;

        // ⚠️ 必须先查配置表映射、不能先按 SectionKeys.IsKey 过滤：map 的键 = StandardWorkDays.SectionKey，
        // 含「不在 SectionKeys.All 的配置表自定义工段」（冷拔/切头尾/喷印/色标/倒角/其它变形）——
        // 按 IsKey 过滤会让这些工段原样漏出英文 Key（2026-09-27 修复）。
        var map = await GetSectionNameMapAsync();
        if (map.TryGetValue(keyOrName, out var cn)) return cn;

        // 映射未命中：已知 Key 走规范中文兜底；已是中文（迁移前存量/别名）或未知值原样返回
        return SectionKeys.ToChinese(keyOrName);
    }
}
