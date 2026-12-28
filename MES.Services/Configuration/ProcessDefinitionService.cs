using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Helpers;

namespace MES.Services.Configuration;

/// <summary>
/// 生产模式定义服务：配置表管理（分页/增删改）+ 显示名双向映射 + 冷轧类判定集合。
/// 显示名优先取配置表 ProcessDefinitions.ProcessName，兜底 ProcessNames 规范中文。
/// </summary>
public class ProcessDefinitionService : IProcessDefinitionService
{
    private const string ColdRollOrDrawCacheKey = "ProcessDefinition:ColdRollOrDrawKeys";
    private const string SectionPrerequisiteCacheKey = "ProcessDefinition:SectionPrerequisiteMap";
    private const string MainSectionCacheKey = "ProcessDefinition:MainSectionMap";
    private const string ProcessKeyAliasCacheKey = "ProcessDefinition:ProcessKeyAliasMap";

    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;

    public ProcessDefinitionService(AppDbContext context, IMemoryCache cache)
    {
        _context = context;
        _cache = cache;
    }

    public async Task<PagedResult<ProcessDefinitionDto>> GetPagedAsync(QueryParams query)
    {
        var queryable = _context.ProcessDefinitions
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
                    w.ProcessKey.Contains(keyword) ||
                    w.ProcessName.Contains(keyword) ||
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
        var rows = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(w => new
            {
                w.Id,
                w.ProcessKey,
                w.ProcessName,
                w.DisplayOrder,
                w.IsEnabled,
                w.IsColdRoll,
                w.IsColdDraw,
                w.MainSection,
                DefaultSectionsText = w.DefaultSections,
                w.Remark
            })
            .ToListAsync();

        // 默认工段为 JSON 数组字符串，EF 无法翻译解析，采用 Hybrid 模式内存补充
        var items = rows.Select(w => new ProcessDefinitionDto
        {
            Id = w.Id,
            ProcessKey = w.ProcessKey,
            ProcessName = w.ProcessName,
            DisplayOrder = w.DisplayOrder,
            IsEnabled = w.IsEnabled,
            IsColdRoll = w.IsColdRoll,
            IsColdDraw = w.IsColdDraw,
            MainSection = w.MainSection,
            DefaultSections = ParseDefaultSections(w.DefaultSectionsText),
            Remark = w.Remark
        }).ToList();

        return new PagedResult<ProcessDefinitionDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<ProcessDefinitionDto?> GetByIdAsync(int id)
    {
        var entity = await _context.ProcessDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == id);

        if (entity == null)
            throw new BusinessException("生产模式定义不存在");

        return new ProcessDefinitionDto
        {
            Id = entity.Id,
            ProcessKey = entity.ProcessKey,
            ProcessName = entity.ProcessName,
            DisplayOrder = entity.DisplayOrder,
            IsEnabled = entity.IsEnabled,
            IsColdRoll = entity.IsColdRoll,
            IsColdDraw = entity.IsColdDraw,
            MainSection = entity.MainSection,
            DefaultSections = ParseDefaultSections(entity.DefaultSections),
            Remark = entity.Remark
        };
    }

    public async Task<bool> SaveAsync(ProcessDefinitionDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.ProcessKey) || string.IsNullOrWhiteSpace(dto.ProcessName))
            throw new BusinessException("生产模式 Key 与生产模式名称不能为空");

        // 主工段必填（「在产节点待量」判定锚点）
        if (string.IsNullOrWhiteSpace(dto.MainSection))
            throw new BusinessException("主工段不能为空");

        // 格式校验：字母开头，仅含字母/数字/下划线（程序识别契约，禁中文/空格/特殊字符）
        if (dto.ProcessKey.Length > 50)
            throw new BusinessException("生产模式 Key 不能超过 50 字符");
        if (!IsValidKey(dto.ProcessKey))
            throw new BusinessException($"生产模式 Key「{dto.ProcessKey}」格式不正确：须字母开头，仅含字母/数字/下划线");

        // 唯一性校验（ProcessKey 全局唯一，忽略自身）
        // 注意：SQL Server 默认 collation 大小写不敏感，直接 == 即等价 OrdinalIgnoreCase；
        // 不能用 string.Equals(..., StringComparison.OrdinalIgnoreCase)，EF 无法翻译该重载
        var duplicate = await _context.ProcessDefinitions
            .AnyAsync(w => w.Id != dto.Id && w.ProcessKey == dto.ProcessKey);
        if (duplicate)
            throw new BusinessException($"生产模式 Key「{dto.ProcessKey}」已存在");

        if (dto.Id > 0)
        {
            // 更新
            var entity = await _context.ProcessDefinitions
                .FirstOrDefaultAsync(w => w.Id == dto.Id);
            if (entity == null)
                throw new BusinessException("生产模式定义不存在");

            entity.ProcessKey = dto.ProcessKey;
            entity.ProcessName = dto.ProcessName;
            entity.DisplayOrder = dto.DisplayOrder;
            entity.IsEnabled = dto.IsEnabled;
            entity.IsColdRoll = dto.IsColdRoll;
            entity.IsColdDraw = dto.IsColdDraw;
            entity.MainSection = dto.MainSection;
            entity.DefaultSections = SerializeDefaultSections(dto.DefaultSections);
            entity.Remark = dto.Remark;
        }
        else
        {
            // 新增
            var entity = new ProcessDefinition
            {
                ProcessKey = dto.ProcessKey,
                ProcessName = dto.ProcessName,
                DisplayOrder = dto.DisplayOrder,
                IsEnabled = dto.IsEnabled,
                IsColdRoll = dto.IsColdRoll,
                IsColdDraw = dto.IsColdDraw,
                MainSection = dto.MainSection,
                DefaultSections = SerializeDefaultSections(dto.DefaultSections),
                Remark = dto.Remark
            };
            _context.ProcessDefinitions.Add(entity);
        }

        // 生产模式禁用时自动删除其机台数配置记录，并清理段落替代关系中指向该模式的边
        //（禁用生产模式不参与排程建议产能平衡；存量批次仍按冷轧/冷拔处理由 GetColdRollOrDrawKeysAsync 口径保障）。
        // 段落同步会把被禁模式的冷轧段落下线，这里只需把残留的 SubstituteByMode 置空，避免悬空替代关系。
        if (!dto.IsEnabled)
        {
            var machineConfigs = await _context.ColdRollMachineConfigs
                .Where(c => c.ProcessType == dto.ProcessKey)
                .ToListAsync();
            if (machineConfigs.Count > 0)
                _context.ColdRollMachineConfigs.RemoveRange(machineConfigs);

            var paragraphs = await _context.SectionParagraphConfigs
                .Where(p => p.SubstituteByMode == dto.ProcessKey)
                .ToListAsync();
            foreach (var paragraph in paragraphs)
                paragraph.SubstituteByMode = null;

            // 机台数配置/段落替代关系变更 → 失效排机估算、排程建议、机台组三处引擎缓存
            _cache.Remove(CacheKeys.ColdRollPlanMachineGroups);
            _cache.Remove(CacheKeys.ColdRollPlanMachineEstimate);
            _cache.Remove(CacheKeys.ColdRollPlanScheduleSuggestion);
        }

        await _context.SaveChangesAsync();
        InvalidateCaches();
        // 立刻重建并重新登记静态显示名注册表，避免下一请求把存储层配置显示名当未知值
        await GetProcessKeyAliasMapAsync();
        return true;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _context.ProcessDefinitions
            .FirstOrDefaultAsync(w => w.Id == id);
        if (entity == null)
            throw new BusinessException("生产模式定义不存在");

        _context.ProcessDefinitions.Remove(entity);
        await _context.SaveChangesAsync();
        InvalidateCaches();
        await GetProcessKeyAliasMapAsync();
        return true;
    }

    /// <summary>
    /// 获取启用生产模式列表：IsEnabled=true，按 DisplayOrder 升序。
    /// </summary>
    public async Task<List<ProcessInfoDto>> GetEnabledProcessesAsync()
    {
        var rows = await _context.ProcessDefinitions
            .AsNoTracking()
            .Where(w => w.IsEnabled)
            .OrderBy(w => w.DisplayOrder)
            .Select(w => new
            {
                w.ProcessKey,
                w.ProcessName,
                w.DisplayOrder,
                w.IsEnabled,
                w.IsColdRoll,
                w.IsColdDraw,
                w.MainSection,
                DefaultSectionsText = w.DefaultSections
            })
            .ToListAsync();

        // 默认工段为 JSON 数组字符串，EF 无法翻译解析，采用 Hybrid 模式内存补充
        return rows.Select(w => new ProcessInfoDto
        {
            ProcessKey = w.ProcessKey,
            ProcessName = w.ProcessName,
            DisplayOrder = w.DisplayOrder,
            IsEnabled = w.IsEnabled,
            IsColdRoll = w.IsColdRoll,
            IsColdDraw = w.IsColdDraw,
            MainSection = w.MainSection,
            DefaultSections = ParseDefaultSections(w.DefaultSectionsText)
        }).ToList();
    }

    public async Task<IReadOnlyDictionary<string, string>> GetProcessNameMapAsync()
    {
        return (await _cache.GetOrCreateAsync(CacheKeys.ProcessNameDisplayMap, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // 配置表全量（不禁用过滤：存量记录可能仍引用已禁用生产模式）
            var rows = await _context.ProcessDefinitions
                .AsNoTracking()
                .ToListAsync();

            foreach (var row in rows)
            {
                if (!string.IsNullOrEmpty(row.ProcessKey) && !string.IsNullOrEmpty(row.ProcessName))
                    map[row.ProcessKey] = row.ProcessName;
            }

            // 兜底：ProcessNames 规范中文，保证 9 Key 全覆盖
            foreach (var kvp in ProcessKeys.KeyToChinese)
            {
                map.TryAdd(kvp.Key, kvp.Value);
            }

            // 同步登记静态显示名注册表：存储层直接存配置显示名（如「荒抛检」「LG60」）时可反查归一为 Key
            ProcessKeys.RegisterDisplayNames(map);

            return (IReadOnlyDictionary<string, string>)map;
        }))!;
    }

    public async Task<string?> ToDisplayAsync(string? keyOrName)
    {
        if (string.IsNullOrEmpty(keyOrName)) return null;
        if (ProcessKeys.IsKey(keyOrName))
        {
            var map = await GetProcessNameMapAsync();
            return map.TryGetValue(keyOrName, out var cn) ? cn : ProcessKeys.ToChinese(keyOrName);
        }
        // 已是中文（迁移前存量）原样返回
        return keyOrName;
    }

    public async Task<HashSet<string>> GetColdRollOrDrawKeysAsync()
    {
        return (await _cache.GetOrCreateAsync(ColdRollOrDrawCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            var keys = await _context.ProcessDefinitions
                .AsNoTracking()
                .Where(w => w.IsColdRoll || w.IsColdDraw)
                .Select(w => w.ProcessKey)
                .ToListAsync();
            return new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
        }))!;
    }

    public async Task<Dictionary<string, string>> GetSectionPrerequisiteMapAsync()
    {
        return (await _cache.GetOrCreateAsync(SectionPrerequisiteCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            var rows = await _context.ProcessDefinitions
                .AsNoTracking()
                .Select(w => new { w.ProcessKey, w.ProcessName, w.IsColdRoll, w.IsColdDraw, w.DefaultSections })
                .ToListAsync();

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in rows)
            {
                // 三类变形生产模式的前置工段：冷轧 → 冷轧；拉机（冷拔）→ 冷拔；其它变形（弯管等）→ 其它变形
                var required = w.IsColdRoll ? SectionKeys.ColdRolling
                    : w.IsColdDraw ? SectionKeys.ColdDraw
                    : IsOtherDeformationProcess(w.DefaultSections) ? SectionKeys.OtherDeformation
                    : null;
                if (required == null) continue;

                // ProcessGroup.ProcessName 存 Key（如 ColdRoll60），但兼容存显示名的存量数据 → 两个键都登记
                if (!string.IsNullOrWhiteSpace(w.ProcessKey)) map[w.ProcessKey] = required;
                if (!string.IsNullOrWhiteSpace(w.ProcessName)) map[w.ProcessName] = required;
            }
            return map;
        }))!;
    }

    public async Task<Dictionary<string, string>> GetMainSectionMapAsync()
    {
        return (await _cache.GetOrCreateAsync(MainSectionCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;
            var rows = await _context.ProcessDefinitions
                .AsNoTracking()
                .Select(w => new { w.ProcessKey, w.ProcessName, w.MainSection })
                .ToListAsync();

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in rows)
            {
                if (string.IsNullOrWhiteSpace(w.MainSection)) continue;
                // ProcessGroup.ProcessName 存 Key 或显示名 → 两个键都登记
                if (!string.IsNullOrWhiteSpace(w.ProcessKey)) map[w.ProcessKey] = w.MainSection;
                if (!string.IsNullOrWhiteSpace(w.ProcessName)) map[w.ProcessName] = w.MainSection;
            }
            return map;
        }))!;
    }

    public async Task<IReadOnlyDictionary<string, string>> GetProcessKeyAliasMapAsync()
    {
        return (await _cache.GetOrCreateAsync(ProcessKeyAliasCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // 配置表全量（不过滤禁用，存量记录可能仍引用已禁用生产模式）→ Key 与显示名都登记为别名
            var rows = await _context.ProcessDefinitions
                .AsNoTracking()
                .Select(w => new { w.ProcessKey, w.ProcessName })
                .ToListAsync();

            foreach (var row in rows)
            {
                if (string.IsNullOrWhiteSpace(row.ProcessKey)) continue;
                map[row.ProcessKey] = row.ProcessKey;
                if (!string.IsNullOrWhiteSpace(row.ProcessName))
                    map[row.ProcessName] = row.ProcessKey;
            }

            // 同步登记静态显示名注册表（Key→配置显示名）
            ProcessKeys.RegisterDisplayNames(rows
                .Where(r => !string.IsNullOrWhiteSpace(r.ProcessKey) && !string.IsNullOrWhiteSpace(r.ProcessName))
                .Select(r => new KeyValuePair<string, string>(r.ProcessKey, r.ProcessName)));

            // 兜底：ProcessKeys 固定 Key 自映射 + 旧规范中文/别名 → Key
            foreach (var key in ProcessKeys.All)
                map.TryAdd(key, key);
            foreach (var kvp in ProcessKeys.ChineseToKey)
                map.TryAdd(kvp.Key, kvp.Value);

            return (IReadOnlyDictionary<string, string>)map;
        }))!;
    }

    /// <summary>默认工段首项为「其它变形」→ 该生产模式属于其它变形类（弯管/打波/打翅等）</summary>
    private static bool IsOtherDeformationProcess(string? defaultSectionsJson)
        => ParseDefaultSections(defaultSectionsJson) is { Count: > 0 } list
            && string.Equals(list[0], SectionKeys.OtherDeformation, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 获取冷轧或冷拔生产模式选项（仅 IsEnabled=true 的启用生产模式，禁用生产模式不参与机型下拉/工段 Tab/机台组归组），按 DisplayOrder 升序。
    /// 2026-08-29 收紧：原不过滤 IsEnabled，用户决策改为仅启用生产模式可选（禁用生产模式无法归组/配置机台数/工段 Tab）。
    /// </summary>
    public async Task<List<ProcessInfoDto>> GetColdRollOrDrawOptionsAsync()
    {
        var rows = await _context.ProcessDefinitions
            .AsNoTracking()
            .Where(w => (w.IsColdRoll || w.IsColdDraw) && w.IsEnabled)
            .OrderBy(w => w.DisplayOrder)
            .Select(w => new
            {
                w.ProcessKey,
                w.ProcessName,
                w.DisplayOrder,
                w.IsEnabled,
                w.IsColdRoll,
                w.IsColdDraw,
                w.MainSection,
                DefaultSectionsText = w.DefaultSections
            })
            .ToListAsync();

        // 默认工段为 JSON 数组字符串，EF 无法翻译解析，采用 Hybrid 模式内存补充
        return rows.Select(w => new ProcessInfoDto
        {
            ProcessKey = w.ProcessKey,
            ProcessName = w.ProcessName,
            DisplayOrder = w.DisplayOrder,
            IsEnabled = w.IsEnabled,
            IsColdRoll = w.IsColdRoll,
            IsColdDraw = w.IsColdDraw,
            MainSection = w.MainSection,
            DefaultSections = ParseDefaultSections(w.DefaultSectionsText)
        }).ToList();
    }

    private void InvalidateCaches()
    {
        _cache.Remove(CacheKeys.ProcessNameDisplayMap);
        _cache.Remove(ColdRollOrDrawCacheKey);
        _cache.Remove(SectionPrerequisiteCacheKey);
        _cache.Remove(MainSectionCacheKey);
        _cache.Remove(ProcessKeyAliasCacheKey);
        // 不清空 ProcessKeys 静态注册表：Save/Delete 随后会 await GetProcessKeyAliasMapAsync() 重建，
        // 清空只会造成「重建前」的空窗（并发请求把显示名当未知模式）。
        // 历史显示名由 ProcessKeys 别名表永久保留。
    }

    /// <summary>稳定 Key 格式校验：字母开头，仅含字母/数字/下划线（程序识别契约，禁中文/空格/特殊字符）</summary>
    private static bool IsValidKey(string key)
        => System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Za-z][A-Za-z0-9_]*$");

    /// <summary>默认工段 JSON 数组字符串 → List&lt;string&gt;（SectionKey）；空/非法返回 null</summary>
    private static List<string>? ParseDefaultSections(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var list = System.Text.Json.JsonSerializer.Deserialize<List<string>>(json);
            return list is { Count: > 0 } ? list : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>List&lt;string&gt;（SectionKey） → 默认工段 JSON 数组字符串；空列表返回 null</summary>
    private static string? SerializeDefaultSections(List<string>? list)
    {
        if (list == null || list.Count == 0) return null;
        return System.Text.Json.JsonSerializer.Serialize(list);
    }
}
