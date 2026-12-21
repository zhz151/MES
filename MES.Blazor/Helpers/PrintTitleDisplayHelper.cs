using MES.Core.DTOs.Configuration;

namespace MES.Blazor.Helpers;

/// <summary>
/// 「系统-打印配置」前端显示辅助：统一前缀 + 细类覆盖（按默认标题匹配）。
/// 与后端 <c>MES.Services.Printing.PrintTitleResolver</c> 同口径：
/// 先按默认标题套细类覆盖，再叠加统一前缀（已带前缀不重复）。
/// 由 <see cref="DisplayMapPreloader"/> 启动时填充、打印配置页保存后刷新；
/// 报表可见标题（printRawHtmlWithStyles 的 htmlContent 内）在渲染时调用 <see cref="Resolve"/> 拼接。
/// </summary>
public static class PrintTitleDisplayHelper
{
    private static string? _prefix;
    private static Dictionary<string, string> _overrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>更新快照（overrides 的 Key 为默认标题）</summary>
    public static void Update(string? prefix, IReadOnlyDictionary<string, string>? overrides)
    {
        _prefix = string.IsNullOrWhiteSpace(prefix) ? null : prefix.Trim();
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (overrides != null)
        {
            foreach (var kv in overrides)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value)) continue;
                map[kv.Key.Trim()] = kv.Value.Trim();
            }
        }
        _overrides = map;
    }

    /// <summary>从配置 DTO 直接填充（overrides 以 DefaultTitle 为 Key）</summary>
    public static void ApplyConfig(PrintTitleConfigDto? dto)
    {
        if (dto == null)
        {
            Update(null, null);
            return;
        }
        var overrides = BuildOverridesByDefaultTitle(dto);
        Update(dto.TitlePrefix, overrides);
    }

    /// <summary>构造「默认标题 → 配置标题」字典（留空项不纳入）</summary>
    public static Dictionary<string, string> BuildOverridesByDefaultTitle(PrintTitleConfigDto? dto)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (dto?.Items == null) return map;
        foreach (var item in dto.Items)
        {
            if (string.IsNullOrWhiteSpace(item.DefaultTitle) || string.IsNullOrWhiteSpace(item.Title)) continue;
            map[item.DefaultTitle.Trim()] = item.Title.Trim();
        }
        return map;
    }

    public static void Reset() => Update(null, null);

    /// <summary>默认标题 → 最终标题（细类覆盖优先，再叠加统一前缀；已带前缀不重复）</summary>
    public static string Resolve(string? defaultTitle)
    {
        if (string.IsNullOrWhiteSpace(defaultTitle)) return defaultTitle ?? string.Empty;
        var resolved = defaultTitle;
        if (_overrides.TryGetValue(defaultTitle, out var title))
            resolved = title;
        var prefix = _prefix;
        if (!string.IsNullOrEmpty(prefix) && !resolved.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            resolved = prefix + resolved;
        return resolved;
    }
}
