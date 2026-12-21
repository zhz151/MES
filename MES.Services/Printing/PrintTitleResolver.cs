using MES.Core.Constants;

namespace MES.Services.Printing;

/// <summary>
/// 打印标题解析器静态快照（「系统-打印配置」生效出口）。
/// 优先级：细类覆盖（按默认标题精确匹配注册表）→ 统一前缀叠加（已以前缀开头则不重复加）。
/// 默认快照为空 → 原样返回，不影响既有打印与测试。
/// </summary>
public static class PrintTitleResolver
{
    private sealed record Snapshot(string? Prefix, IReadOnlyDictionary<string, string> OverridesByKey)
    {
        public static readonly Snapshot Empty =
            new(null, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
    }

    private static volatile Snapshot _snapshot = Snapshot.Empty;

    /// <summary>更新快照（保存配置后 / 启动时调用）</summary>
    public static void Update(string? prefix, IReadOnlyDictionary<string, string>? overrides)
    {
        var normalizedPrefix = string.IsNullOrWhiteSpace(prefix) ? null : prefix.Trim();
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (overrides != null)
        {
            foreach (var kv in overrides)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                    dict[kv.Key] = kv.Value.Trim();
            }
        }
        _snapshot = new Snapshot(normalizedPrefix, dict);
    }

    /// <summary>恢复空快照（测试用）</summary>
    public static void Reset() => _snapshot = Snapshot.Empty;

    /// <summary>
    /// 解析打印标题：空白原样返回；默认标题命中注册表且有细类覆盖 → 用覆盖值；最后叠加统一前缀。
    /// 未登记/动态标题（如「生产批次 - {批号}」）仅受统一前缀影响。
    /// </summary>
    public static string Resolve(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return title ?? string.Empty;
        var snapshot = _snapshot;

        var resolved = title;
        var item = PrintTitleItems.FindByDefaultTitle(title);
        if (item != null
            && snapshot.OverridesByKey.TryGetValue(item.Key, out var overrideTitle)
            && !string.IsNullOrWhiteSpace(overrideTitle))
        {
            resolved = overrideTitle;
        }

        return ApplyPrefix(resolved, snapshot.Prefix);
    }

    /// <summary>
    /// 只叠加统一前缀（不参与细类覆盖）。用于标题由既有独立配置维护的 2 套打印
    ///（销售订单·技术要求 / 工艺流转卡），避免双源冲突。
    /// 注：质量证明书已完全豁免（不调用解析器，标题由 CertificatePrintSetting 独立维护）。
    /// </summary>
    public static string ResolvePrefixOnly(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return title ?? string.Empty;
        return ApplyPrefix(title, _snapshot.Prefix);
    }

    /// <summary>按细类 Key 显式解析（调用方可直接传注册表 Key，缺省回退 fallbackTitle）</summary>
    public static string ResolveByKey(string? key, string fallbackTitle)
    {
        var snapshot = _snapshot;
        var resolved = fallbackTitle;
        if (!string.IsNullOrWhiteSpace(key)
            && snapshot.OverridesByKey.TryGetValue(key, out var overrideTitle)
            && !string.IsNullOrWhiteSpace(overrideTitle))
        {
            resolved = overrideTitle;
        }
        return ApplyPrefix(resolved, snapshot.Prefix);
    }

    private static string ApplyPrefix(string title, string? prefix)
    {
        if (string.IsNullOrEmpty(prefix)) return title;
        if (title.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return title;
        return prefix + title;
    }
}
