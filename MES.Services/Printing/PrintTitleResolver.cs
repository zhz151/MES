using MES.Core.Constants;

namespace MES.Services.Printing;

/// <summary>
/// 打印标题解析器静态快照（「系统-打印配置」生效出口）。
/// 规则：细类配置标题（按默认标题精确匹配注册表）→ 覆盖后的标题；未配置则原样返回默认标题。
/// 不再有统一前缀机制。默认快照为空 → 原样返回，不影响既有打印与测试。
/// </summary>
public static class PrintTitleResolver
{
    private sealed record Snapshot(IReadOnlyDictionary<string, string> OverridesByKey)
    {
        public static readonly Snapshot Empty =
            new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
    }

    private static volatile Snapshot _snapshot = Snapshot.Empty;

    /// <summary>更新快照（保存配置后 / 启动时调用）</summary>
    public static void Update(IReadOnlyDictionary<string, string>? overrides)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (overrides != null)
        {
            foreach (var kv in overrides)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                    dict[kv.Key] = kv.Value.Trim();
            }
        }
        _snapshot = new Snapshot(dict);
    }

    /// <summary>恢复空快照（测试用）</summary>
    public static void Reset() => _snapshot = Snapshot.Empty;

    /// <summary>
    /// 解析打印标题：空白原样返回；默认标题命中注册表且有细类配置标题 → 用配置值，否则原样返回。
    /// 未登记/动态标题（如「批次执行进度 批号」）原样返回。
    /// </summary>
    public static string Resolve(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return title ?? string.Empty;
        var snapshot = _snapshot;

        var item = PrintTitleItems.FindByDefaultTitle(title);
        if (item != null
            && snapshot.OverridesByKey.TryGetValue(item.Key, out var overrideTitle)
            && !string.IsNullOrWhiteSpace(overrideTitle))
        {
            return overrideTitle;
        }

        return title;
    }

    /// <summary>按细类 Key 显式解析（调用方可直接传注册表 Key，缺省回退 fallbackTitle）</summary>
    public static string ResolveByKey(string? key, string fallbackTitle)
    {
        var snapshot = _snapshot;
        if (!string.IsNullOrWhiteSpace(key)
            && snapshot.OverridesByKey.TryGetValue(key, out var overrideTitle)
            && !string.IsNullOrWhiteSpace(overrideTitle))
        {
            return overrideTitle;
        }
        return fallbackTitle;
    }
}
