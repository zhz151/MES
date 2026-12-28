using MES.Core.Constants;
using MES.Core.DTOs.Configuration;

namespace MES.Blazor.Helpers;

/// <summary>
/// 生产模式显示辅助：把存储层英文 Key 归一为中文显示。
/// 优先使用配置表加载的 OverrideMap（ProcessDefinition.ProcessName，可随配置改名），
/// 否则回退 ProcessNames 规范中文；未知/空值原样返回（不崩）。
/// MainLayout 启动时经 ProcessDefinitionService.GetProcessNameMapAsync() 填充 OverrideMap。
/// </summary>
public static class ProcessDisplayHelper
{
    private static Dictionary<string, string>? _overrideMap;

    /// <summary>OverrideMap 变更事件（配置改名后重新拉取映射并赋值时触发，供保存后重渲染等场景订阅）</summary>
    public static event Action? OverrideMapChanged;

    /// <summary>Key → 显示中文（由配置表加载，全局共享）。赋值时同步登记 ProcessKeys 静态注册表（显示名→Key 反查）。</summary>
    public static Dictionary<string, string>? OverrideMap
    {
        get => _overrideMap;
        set
        {
            _overrideMap = value;
            ProcessKeys.RegisterDisplayNames(value);
            OverrideMapChanged?.Invoke();
        }
    }

    /// <summary>生产模式 Key/中文 → 显示中文</summary>
    public static string GetProcessNameText(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value ?? string.Empty;
        if (OverrideMap != null && OverrideMap.TryGetValue(value, out var cn))
            return cn;
        return ProcessKeys.ToChinese(value) ?? value;
    }

    /// <summary>
    /// 生产模式 Key → 显示中文；未知 Key（既不在配置表 OverrideMap、也非内置规范 Key、也不是中文文本）返回「-」。
    /// 专供「关注生产模式」列/筛选的显示使用，不改变 <see cref="GetProcessNameText"/> 的全局宽松兜底（未知原样返回）语义。
    /// </summary>
    public static string GetProcessNameTextOrDash(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "-";
        if (OverrideMap != null && OverrideMap.TryGetValue(value, out var cn) && !string.IsNullOrEmpty(cn))
            return cn;
        // 内置规范 Key / 中文（迁移前存量）正常显示；其余（未知英文 Key，如已删除的历史值）一律置「-」
        if (ProcessKeys.IsKey(value) || IsChineseText(value))
            return ProcessKeys.ToChinese(value) ?? value;
        return "-";
    }

    /// <summary>是否含中日韩统一表意文字（用于区分「已是中文显示文本」与「未知英文 Key」）</summary>
    private static bool IsChineseText(string value)
        => value.Any(ch => ch >= 0x4E00 && ch <= 0x9FFF);

    /// <summary>生产模式中文/别名 → 稳定 Key（提交层用）；未知返回 null</summary>
    public static string? GetProcessKey(string? nameOrKey) => ProcessKeys.ToKey(nameOrKey);

    /// <summary>
    /// 生产模式下拉的「存储值」：优先取配置显示名（ProcessDefinitions.ProcessName），
    /// 选项缺失或显示名为空时回退 <see cref="GetProcessNameText"/>（静态中文/Key 原样）。
    /// 2026-12-29：下拉 Value 统一写显示名（与库内存量及导入归一一致），不再写英文 Key。
    /// </summary>
    public static string GetProcessDisplayValue(string processKey, IEnumerable<ProcessInfoDto>? options = null)
    {
        if (options != null)
        {
            foreach (var opt in options)
            {
                if (string.Equals(opt.ProcessKey, processKey, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(opt.ProcessName))
                    return opt.ProcessName.Trim();
            }
        }
        return GetProcessNameText(processKey);
    }

    /// <summary>
    /// 判断存量/待存值是否等同于指定生产模式（兼容英文 Key、配置显示名、静态中文三种写法）。
    /// 用于「成检」「拉机」「在制检」「荒管处理」等业务判定的双口径比较。
    /// </summary>
    public static bool IsProcessMode(string? nameOrKey, string processKey, IEnumerable<ProcessInfoDto>? options = null)
    {
        if (string.IsNullOrWhiteSpace(nameOrKey)) return false;
        var trimmed = nameOrKey.Trim();
        if (string.Equals(trimmed, processKey, StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrWhiteSpace(processKey)) return false;

        if (options != null)
        {
            foreach (var opt in options)
            {
                if (string.Equals(opt.ProcessKey, processKey, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(opt.ProcessName)
                    && string.Equals(trimmed, opt.ProcessName.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        if (ProcessKeys.KeyToChinese.TryGetValue(processKey, out var cn)
            && !string.IsNullOrWhiteSpace(cn)
            && string.Equals(trimmed, cn, StringComparison.OrdinalIgnoreCase))
            return true;
        // 兜底：经 ProcessKeys 静态注册表（OverrideMap 赋值时已登记）反查显示名→Key
        return ProcessKeys.IsMode(trimmed, processKey);
    }

    /// <summary>
    /// 是否为冷轧类生产模式（兼容英文 Key、配置显示名如「LG60」、静态中文）。优先按配置选项 IsColdRoll 标记判定。
    /// </summary>
    public static bool IsColdRollProcessMode(string? nameOrKey, IEnumerable<ProcessInfoDto>? options = null)
    {
        if (string.IsNullOrWhiteSpace(nameOrKey)) return false;
        var trimmed = nameOrKey.Trim();
        if (options != null)
        {
            foreach (var opt in options)
            {
                if (!opt.IsColdRoll) continue;
                if (string.Equals(trimmed, opt.ProcessKey, StringComparison.OrdinalIgnoreCase)) return true;
                if (!string.IsNullOrWhiteSpace(opt.ProcessName)
                    && string.Equals(trimmed, opt.ProcessName.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        // 兜底：兼容规范中文（如「60冷轧」）与历史显示名别名
        return ProcessKeys.IsColdRollMode(trimmed);
    }

    /// <summary>两个生产模式值是否指向同一模式（兼容英文 Key、配置显示名、静态中文）</summary>
    public static bool IsSameProcessMode(string? a, string? b) => ProcessKeys.IsSameMode(a, b);
}
