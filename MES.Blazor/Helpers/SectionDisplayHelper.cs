using MES.Core.Constants;

namespace MES.Blazor.Helpers;

/// <summary>
/// 工段显示辅助：把存储层英文 Key 归一为中文显示。
/// 优先使用配置表加载的 OverrideMap（StandardWorkDays.SectionName，可随配置改名），
/// 否则回退 SectionDefs 规范中文；未知/空值原样返回（不崩）。
/// MainLayout 启动时经 StandardWorkDayService.GetSectionNameMapAsync() 填充 OverrideMap。
/// </summary>
public static class SectionDisplayHelper
{
    /// <summary>Key → 显示中文（由配置表加载，全局共享）</summary>
    public static Dictionary<string, string>? OverrideMap { get; set; }

    // 规范中文 → 稳定 Key（仅 PropertyToName 的规范名，不含别名）。
    // 用于把「已是规范中文」的派生显示值（SectionDefs / 汇总行产出）再映射到配置表当前中文名；
    // 不含别名是有意为之：存量别名（如「内修磨」）保持原样，不被改写成规范名。
    private static readonly Dictionary<string, string> CanonicalChineseToKey =
        SectionDefs.PropertyToName.ToDictionary(kvp => kvp.Value, kvp => kvp.Key, StringComparer.Ordinal);

    /// <summary>工段 Key/中文 → 显示中文</summary>
    public static string GetSectionNameText(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value ?? string.Empty;
        if (OverrideMap != null && OverrideMap.TryGetValue(value, out var cn))
        {
            // 防旧 API/英文种子库：OverrideMap 若返回的是英文 Key（如 "ColdRolling"），视为种子值未改名，回退规范中文
            if (SectionKeys.IsKey(cn)) return SectionKeys.ToChinese(cn) ?? cn;
            return cn;
        }
        // 规范中文 → Key → 配置表当前中文名（配置改名后，后端产出的中文派生值也能跟随）
        if (CanonicalChineseToKey.TryGetValue(value, out var key))
            return ResolveConfiguredName(key);
        return SectionKeys.ToChinese(value) ?? value;
    }

    /// <summary>
    /// 生产量汇总行标签 → 显示中文（跟随 StandardWorkDays 配置改名）。
    /// 汇总行由 <see cref="MES.Core.Helpers.ProductionSummaryHelper.SummaryAllSectionTabs"/> 生成，取的是规范中文：
    /// - 纯工段行（如「酸洗」）按规范中文反查 Key 再取配置名；
    /// - 冷轧分化行（如「冷轧-50冷轧」）显示为「工段(生产模式)」，如「冷轧(LG50)」；
    /// - 多工段区间行（「起始@模式 → 截止@模式」，旧数据「起始 → 截止」兼容）
    ///   显示为「A工段(B生产模式) → X工段(Y生产模式)」，如「固溶(在制检) → 表检(成检)」；
    /// - 合并行（如「内抛+内修磨」）逐个组成工段替换（未改名时保留原标签文字）；
    /// - 「检验-荒管/检验-在制」「合计」等非纯工段行原样返回。
    /// </summary>
    public static string GetSummarySectionText(string? tab)
    {
        if (string.IsNullOrEmpty(tab)) return tab ?? string.Empty;
        if (tab == "合计") return tab;

        // 多工段区间行：先拆分（"→" 高于其它分支，区间两端可能各自带生产模式）
        if (tab.Contains('→'))
        {
            var rangeParts = tab.Split('→');
            return string.Join(" → ", rangeParts.Select(p => FormatSectionPart(p.Trim())));
        }

        // 冷轧分化行「冷轧-50冷轧」→「冷轧(LG50)」
        var dash = tab.IndexOf('-');
        if (dash > 0 && SectionKeys.ToKey(tab[..dash]) is { } prefixKey
            && prefixKey == SectionKeys.ColdRolling)
        {
            var sectionCn = ResolveConfiguredName(prefixKey);
            var suffix = tab[(dash + 1)..];
            // 「90冷轧」未收录 ProcessKeys（不在 All 内），特判归 Key 以取配置表名（LG90）
            var processKey = suffix == "90冷轧" ? "ColdRoll90" : ProcessKeys.ToKey(suffix);
            var processCn = ProcessDisplayHelper.GetProcessNameText(processKey ?? suffix);
            // 配置缺失时 ProcessDisplayHelper 对未收录 Key（如 ColdRoll90）会原样回显英文 → 回落规范中文后缀
            if (processKey != null && processCn == processKey) processCn = suffix;
            return $"{sectionCn}({processCn})";
        }

        if (tab.Contains('+'))
        {
            var parts = tab.Split('+');
            var changed = false;
            for (var i = 0; i < parts.Length; i++)
            {
                var key = SectionKeys.ToKey(parts[i]);
                if (key == null) continue;
                var configured = ResolveConfiguredName(key);
                // 未改名时保留原标签文字（「内修磨」等历史别名不被改成规范名「内修」）
                if (configured != SectionDefs.PropertyToName[key])
                {
                    parts[i] = configured;
                    changed = true;
                }
            }
            return changed ? string.Join('+', parts) : tab;
        }

        return GetSectionNameText(tab);
    }

    /// <summary>
    /// 区间标签单端格式化：<c>工段@生产模式</c> → <c>工段(生产模式)</c>（工段与生产模式各自按配置表取名）；
    /// 无 <c>@</c> 时按纯工段翻译（兼容旧「起始 → 截止」标签）。
    /// </summary>
    private static string FormatSectionPart(string part)
    {
        var at = part.IndexOf('@');
        if (at > 0 && at < part.Length - 1)
        {
            var sectionCn = GetSectionNameText(part[..at]);
            var processCn = ProcessDisplayHelper.GetProcessNameText(part[(at + 1)..]);
            return $"{sectionCn}({processCn})";
        }
        return GetSectionNameText(part);
    }

    /// <summary>Key → 配置表当前中文名（无配置时回退规范中文）</summary>
    private static string ResolveConfiguredName(string key)
    {
        if (OverrideMap != null && OverrideMap.TryGetValue(key, out var configured)
            && !string.IsNullOrWhiteSpace(configured))
            return SectionKeys.IsKey(configured) ? SectionKeys.ToChinese(configured) ?? configured : configured;
        return SectionKeys.ToChinese(key) ?? key;
    }

    /// <summary>工段中文/别名 → 稳定 Key（提交层用）；未知返回 null</summary>
    public static string? GetSectionKey(string? nameOrKey) => SectionKeys.ToKey(nameOrKey);
}
