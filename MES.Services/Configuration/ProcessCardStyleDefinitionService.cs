using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Data;
using MES.Data.Entities.Configuration;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MES.Services.Configuration;

/// <summary>
/// 工艺卡打印版式配置服务：管理打印字体/字号键值对（Key→Value），
/// 数据库全局共享（仿 ProcessCardColumnDefinition 模式）。
/// </summary>
public class ProcessCardStyleDefinitionService : IProcessCardStyleDefinitionService
{
    private const string MapCacheKey = "ProcessCardStyleDefinition:Map";

    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;

    public ProcessCardStyleDefinitionService(AppDbContext context, IMemoryCache cache)
    {
        _context = context;
        _cache = cache;
    }

    public async Task<List<ProcessCardStyleDefinitionDto>> GetAllAsync()
    {
        return await _context.ProcessCardStyleDefinitions
            .AsNoTracking()
            .OrderBy(x => x.Key)
            .Select(x => new ProcessCardStyleDefinitionDto
            {
                Id = x.Id,
                Key = x.Key,
                Value = x.Value,
                DisplayName = x.DisplayName,
                Remark = x.Remark
            })
            .ToListAsync();
    }

    /// <summary>配置映射：Key → Value（打印链路覆盖字体/字号用），IMemoryCache 5 分钟。</summary>
    public async Task<Dictionary<string, string>> GetStyleMapAsync()
    {
        return (await _cache.GetOrCreateAsync(MapCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var rows = await GetAllAsync();
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
                map[row.Key] = row.Value;
            return map;
        }))!;
    }

    /// <summary>批量新增/更新（锚点 Key），校验后写入并清缓存，返回写入行数。</summary>
    public async Task<int> SaveAllAsync(List<ProcessCardStyleDefinitionDto> items)
    {
        if (items == null || items.Count == 0)
            throw new BusinessException("配置列表不能为空");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dto in items)
        {
            if (string.IsNullOrWhiteSpace(dto.Key))
                throw new BusinessException("配置键不能为空");
            if (!IsValidKey(dto.Key))
                throw new BusinessException($"配置键「{dto.Key}」格式不正确：须字母开头，仅含字母/数字/下划线");
            if (string.IsNullOrWhiteSpace(dto.Value))
                throw new BusinessException($"配置「{dto.Key}」值不能为空");
            if (string.IsNullOrWhiteSpace(dto.DisplayName))
                throw new BusinessException($"配置「{dto.Key}」显示名不能为空");
            if (dto.Key.Length > 50 || dto.Value.Length > 50 || dto.DisplayName.Length > 50)
                throw new BusinessException("配置键/值/显示名不能超过 50 字符");

            ValidateNumericRange(dto.Key, dto.Value);

            if (!seen.Add(dto.Key))
                throw new BusinessException($"配置列表中存在重复锚点：{dto.Key}");
        }

        var existing = await _context.ProcessCardStyleDefinitions.ToListAsync();
        var byKey = existing.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var dto in items)
        {
            if (byKey.TryGetValue(dto.Key, out var entity))
            {
                // 锚点行已存在：仅更新可调字段（Value/DisplayName/Remark）
                entity.Value = dto.Value;
                entity.DisplayName = dto.DisplayName;
                entity.Remark = dto.Remark;
            }
            else
            {
                _context.ProcessCardStyleDefinitions.Add(new ProcessCardStyleDefinition
                {
                    Key = dto.Key,
                    Value = dto.Value,
                    DisplayName = dto.DisplayName,
                    Remark = dto.Remark
                });
            }
        }

        var written = await _context.SaveChangesAsync();
        _cache.Remove(MapCacheKey);
        return written;
    }

    /// <summary>
    /// 数值类配置键的取值范围：值为数字且须落在区间内，
    /// 防止极端字号导致打印布局异常。
    /// </summary>
    private static readonly Dictionary<string, (float Min, float Max)> NumericRanges = new(StringComparer.OrdinalIgnoreCase)
    {
        [ProcessCardStyleKeys.PageFontSize] = (4f, 48f),
        [ProcessCardStyleKeys.HeaderFontSize] = (4f, 48f),
        [ProcessCardStyleKeys.BatchNoFontSize] = (4f, 48f),
        [ProcessCardStyleKeys.BlockTitleFontSize] = (4f, 48f),
        [ProcessCardStyleKeys.TableHeaderFontSize] = (4f, 48f),
        [ProcessCardStyleKeys.CellFontSize] = (4f, 48f)
    };

    /// <summary>数值类配置键值校验：非数字或超出取值范围时抛业务异常（非数值键不校验）</summary>
    private static void ValidateNumericRange(string key, string value)
    {
        if (!NumericRanges.TryGetValue(key, out var range)) return;
        if (!float.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            throw new BusinessException($"配置「{key}」的值「{value}」不是有效数字");
        if (number < range.Min || number > range.Max)
            throw new BusinessException($"配置「{key}」的值须在 {range.Min:0.##} ~ {range.Max:0.##} 之间（当前：{number:0.##}）");
    }

    /// <summary>配置键格式校验：字母开头，仅含字母/数字/下划线</summary>
    private static bool IsValidKey(string key)
        => Regex.IsMatch(key, "^[A-Za-z][A-Za-z0-9_]*$");
}
