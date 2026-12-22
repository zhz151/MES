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
/// 订单上下文打印配置服务：管理销售订单/技术要求打印的标题、字体字号、档名列宽（Key→Value 键值对），
/// 数据库全局共享（仿 CertificatePrintSetting 模式）。
/// </summary>
public class OrderPrintSettingService : IOrderPrintSettingService
{
    private const string MapCacheKey = "OrderPrintSetting:Map";

    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;

    public OrderPrintSettingService(AppDbContext context, IMemoryCache cache)
    {
        _context = context;
        _cache = cache;
    }

    public async Task<List<OrderPrintSettingDto>> GetAllAsync()
    {
        return await _context.OrderPrintSettings
            .AsNoTracking()
            .OrderBy(x => x.Key)
            .Select(x => new OrderPrintSettingDto
            {
                Id = x.Id,
                Key = x.Key,
                Value = x.Value,
                DisplayName = x.DisplayName,
                Remark = x.Remark
            })
            .ToListAsync();
    }

    /// <summary>配置映射：Key → Value（打印链路覆盖版式用），IMemoryCache 5 分钟。</summary>
    public async Task<Dictionary<string, string>> GetSettingMapAsync()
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
    public async Task<int> SaveAllAsync(List<OrderPrintSettingDto> items)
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
            if (dto.Key.Length > 50 || dto.DisplayName.Length > 50)
                throw new BusinessException("配置键/显示名不能超过 50 字符");
            if (dto.Value.Length > 500)
                throw new BusinessException("配置值不能超过 500 字符");

            ValidateNumericRange(dto.Key, dto.Value);

            if (!seen.Add(dto.Key))
                throw new BusinessException($"配置列表中存在重复锚点：{dto.Key}");
        }

        var existing = await _context.OrderPrintSettings.ToListAsync();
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
                _context.OrderPrintSettings.Add(new OrderPrintSetting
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
    /// 防止极端字号/列宽（如 0.1pt 字号或 700pt 档名列宽）导致打印布局异常。
    /// </summary>
    private static readonly Dictionary<string, (float Min, float Max)> NumericRanges = new(StringComparer.OrdinalIgnoreCase)
    {
        [OrderPrintStyleKeys.TitleFontSize] = (4f, 48f),
        [OrderPrintStyleKeys.DocumentHeaderFontSize] = (4f, 48f),
        [OrderPrintStyleKeys.OrderTableHeaderFontSize] = (4f, 48f),
        [OrderPrintStyleKeys.OrderTableCellFontSize] = (4f, 48f),
        [OrderPrintStyleKeys.OrderSummaryFontSize] = (4f, 48f),
        [OrderPrintStyleKeys.FooterFontSize] = (4f, 48f),
        [OrderPrintStyleKeys.ReqGroupTitleFontSize] = (4f, 48f),
        [OrderPrintStyleKeys.ReqSectionNameFontSize] = (4f, 48f),
        [OrderPrintStyleKeys.ReqFieldNameFontSize] = (4f, 48f),
        [OrderPrintStyleKeys.ReqFieldValueFontSize] = (4f, 48f),
        [OrderPrintStyleKeys.ReqSectionNameWidth] = (20f, 400f)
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
