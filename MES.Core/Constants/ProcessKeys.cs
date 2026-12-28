namespace MES.Core.Constants;

/// <summary>
/// 生产模式英文稳定 Key 常量及双向映射。英文 Key（如 "ColdRoll60"）是程序识别契约，后端匹配/判定优先归一为 Key；
/// 存储层历史上混存英文 Key 与配置表显示名（如「荒抛检」「LG60」「拉机」），经 <see cref="RegisterDisplayNames"/>
/// 登记配置显示名后，<see cref="ToKey"/> / <see cref="IsMode"/> / <see cref="GetEquivalentNames"/> 等把两者归一为同一生产模式。
/// 与 <see cref="ProcessNames"/> 一一对应：ProcessNames 值是规范中文（显示兜底），
/// ProcessKeys 值是与常量名一致的英文 Key，两者通过本类双向转换。
/// </summary>
public static class ProcessKeys
{
    // ========== 生产模式英文 Key 常量（与 ProcessNames 常量名一致） ==========
    public const string RoughTubeProcessing = "RoughTubeProcessing";
    public const string InProcessRepair = "InProcessRepair";
    public const string ColdRoll60 = "ColdRoll60";
    public const string ColdRoll50 = "ColdRoll50";
    public const string ColdRoll30 = "ColdRoll30";
    public const string ColdRoll20 = "ColdRoll20";
    public const string ThreeRollColdRoll = "ThreeRollColdRoll";
    public const string ColdDraw = "ColdDraw";
    public const string AdditionalFinalInspection = "AdditionalFinalInspection";

    // ========== 2026-12 新增：G18「在产节点待量」扩展到配置表 15 个生产模式 ==========
    // 仅作为「待量」键名契约使用；⚠️ 有意不加入 All / ColdRollKeySet（避免改变既有 IsColdRoll 等判定与下拉选项）。
    public const string ColdRoll110 = "ColdRoll110";
    public const string ColdRoll90 = "ColdRoll90";
    public const string LD50 = "LD50";
    public const string LD15 = "LD15";
    public const string PipeBending = "PipeBending";
    public const string PipeCorrugating = "PipeCorrugating";
    public const string PipeFinning = "PipeFinning";

    /// <summary>所有生产模式 Key 的有序列表（顺序同 ProcessNames.All）</summary>
    public static readonly string[] All =
    [
        RoughTubeProcessing, InProcessRepair, ColdRoll60, ColdRoll50,
        ColdRoll30, ColdRoll20, ThreeRollColdRoll, ColdDraw,
        AdditionalFinalInspection
    ];

    /// <summary>Key → 规范中文（ProcessNames.PropertyToName，显示兜底）</summary>
    public static readonly IReadOnlyDictionary<string, string> KeyToChinese =
        ProcessNames.PropertyToName;

    /// <summary>规范中文（含别名）→ Key。程序识别输入归一用。</summary>
    public static readonly IReadOnlyDictionary<string, string> ChineseToKey = BuildChineseToKey();

    /// <summary>所有 Key 的集合（Ordinal 比较，供 IsKey 快速判定）</summary>
    private static readonly HashSet<string> KeySet = new(All, StringComparer.Ordinal);

    // ========== 静态显示名注册表（2026-12-29） ==========
    // 配置表 ProcessDefinition.ProcessName 与英文 Key 的映射快照，由
    // ProcessDefinitionService（后端启动/读取/保存/导入后）与 ProcessDisplayHelper.OverrideMap（前端）登记，
    // 让存储层直接存配置显示名（如「荒抛检」「LG60」「拉机」「在制检」「成检」）的场景也能归一为稳定 Key。
    // 用「整表快照引用」替换：登记时构建新字典后原子替换引用，读侧无锁且不会读到半清空状态
    private static volatile Dictionary<string, string> RegisteredDisplayToKey =
        new(StringComparer.OrdinalIgnoreCase);
    private static volatile Dictionary<string, string> RegisteredKeyToDisplay =
        new(StringComparer.OrdinalIgnoreCase);
    // 历史显示名别名：Key → 曾用显示名（只增不删）。改名后旧数据/旧模板/旧缓存里的历史显示名仍可归一为同一 Key，
    // 避免「同一生产模式裂成两个值」的后遗症。
    private static volatile Dictionary<string, List<string>> RegisteredKeyToAliases =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly object RegisterLock = new();

    /// <summary>
    /// 登记 Key→显示名 映射。当前显示名整表替换（避免已删除/改名的配置残留），
    /// 但历史显示名永久保留在别名表中（只增不删）供反查与等价展开。
    /// display 与某个英文 Key 同名时跳过显示名→Key 方向，防止覆盖 Key 识别。
    /// </summary>
    public static void RegisterDisplayNames(IEnumerable<KeyValuePair<string, string>>? keyToDisplay)
    {
        lock (RegisterLock)
        {
            // 历史别名继承：旧登记表的全部显示名 + 已累积的别名
            var aliases = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in RegisteredKeyToAliases)
                aliases[kvp.Key] = new List<string>(kvp.Value);
            foreach (var kvp in RegisteredDisplayToKey)
            {
                if (!aliases.TryGetValue(kvp.Value, out var list))
                {
                    list = new List<string>();
                    aliases[kvp.Value] = list;
                }
                if (!list.Contains(kvp.Key, StringComparer.OrdinalIgnoreCase))
                    list.Add(kvp.Key);
            }

            var newKeyToDisplay = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var newDisplayToKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var currentPairs = new List<(string Key, string Display)>();
            if (keyToDisplay != null)
            {
                foreach (var kvp in keyToDisplay)
                {
                    var key = kvp.Key?.Trim();
                    var display = kvp.Value?.Trim();
                    if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(display)) continue;
                    newKeyToDisplay[key] = display;
                    currentPairs.Add((key, display));
                    if (!aliases.TryGetValue(key, out var list))
                    {
                        list = new List<string>();
                        aliases[key] = list;
                    }
                    if (!list.Contains(display, StringComparer.OrdinalIgnoreCase))
                        list.Add(display);
                }
            }
            // 历史别名 → display→key（供旧显示名反查）
            foreach (var kvp in aliases)
            {
                foreach (var display in kvp.Value)
                {
                    if (!KeySet.Contains(display))
                        newDisplayToKey[display] = kvp.Key;
                }
            }
            // 本次登记的当前显示名最终优先（若与历史别名冲突，以当前为准）
            foreach (var (key, display) in currentPairs)
            {
                if (!KeySet.Contains(display))
                    newDisplayToKey[display] = key;
            }

            RegisteredKeyToDisplay = newKeyToDisplay;
            RegisteredDisplayToKey = newDisplayToKey;
            RegisteredKeyToAliases = aliases;
        }
    }

    /// <summary>
    /// 返回某生产模式值的全部等价写法（原值、稳定 Key、当前配置显示名、规范中文/别名、历史显示名）。
    /// 供筛选/匹配把「一个生产模式」展开为 IN 列表，兼容存量里 Key 与显示名混存的数据。
    /// 无法归一时只返回原值；空值返回空集合。
    /// </summary>
    public static List<string> GetEquivalentNames(string? value)
    {
        var result = new List<string>();
        var raw = value?.Trim();
        if (string.IsNullOrEmpty(raw)) return result;

        void Add(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return;
            var t = s.Trim();
            if (!result.Contains(t, StringComparer.OrdinalIgnoreCase)) result.Add(t);
        }

        Add(raw);
        var key = ToKey(raw);
        if (key == null) return result;

        Add(key);
        if (KeyToChinese.TryGetValue(key, out var cn)) Add(cn);
        if (RegisteredKeyToDisplay.TryGetValue(key, out var current)) Add(current);
        if (RegisteredKeyToAliases.TryGetValue(key, out var aliases))
        {
            foreach (var a in aliases) Add(a);
        }
        // 中文/别名 → Key 表中指向同一 Key 的所有写法
        foreach (var kvp in ChineseToKey)
        {
            if (string.Equals(kvp.Value, key, StringComparison.OrdinalIgnoreCase))
                Add(kvp.Key);
        }
        return result;
    }

    /// <summary>Key → 显示名：已登记配置显示名 → 规范中文兜底 → 原值兜底</summary>
    public static string? GetDisplayName(string? key)
    {
        if (string.IsNullOrEmpty(key)) return key;
        if (RegisteredKeyToDisplay.TryGetValue(key, out var display) && !string.IsNullOrEmpty(display))
            return display;
        return KeyToChinese.TryGetValue(key, out var cn) ? cn : key;
    }

    /// <summary>值（Key / 规范中文 / 已登记的配置显示名）是否等同于指定生产模式 Key</summary>
    public static bool IsMode(string? value, string? processKey)
    {
        if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(processKey)) return false;
        var key = ToKey(value.Trim());
        return key != null && string.Equals(key, processKey.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>两个值是否指向同一生产模式（各自归一为 Key 后忽略大小写比较；无法归一时按原文比较）</summary>
    public static bool IsSameMode(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            return string.IsNullOrWhiteSpace(a) && string.IsNullOrWhiteSpace(b);
        var ta = a.Trim();
        var tb = b.Trim();
        var ka = ToKey(ta) ?? ta;
        var kb = ToKey(tb) ?? tb;
        return string.Equals(ka, kb, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>是否为冷轧类生产模式（支持 Key / 规范中文 / 已登记配置显示名）</summary>
    public static bool IsColdRollMode(string? value)
    {
        var key = ToKey(value?.Trim());
        return key != null && IsColdRoll(key);
    }

    /// <summary>是否为冷轧或冷拔类生产模式（支持 Key / 规范中文 / 已登记配置显示名）</summary>
    public static bool IsColdRollOrColdDrawMode(string? value)
    {
        var key = ToKey(value?.Trim());
        return key != null && IsColdRollOrColdDraw(key);
    }

    /// <summary>冷轧类生产模式 Key 集（五档冷轧，不含冷拔），Ordinal 比较</summary>
    private static readonly HashSet<string> ColdRollKeySet = new(
        new[] { ColdRoll60, ColdRoll50, ColdRoll30, ColdRoll20, ThreeRollColdRoll },
        StringComparer.Ordinal);

    /// <summary>是否为冷轧类生产模式（五档冷轧）</summary>
    public static bool IsColdRoll(string? value)
        => !string.IsNullOrEmpty(value) && ColdRollKeySet.Contains(value!);

    /// <summary>是否为冷轧或冷拔类生产模式（需冷轧拔工段）</summary>
    public static bool IsColdRollOrColdDraw(string? value)
        => IsColdRoll(value) || value == ColdDraw;

    private static IReadOnlyDictionary<string, string> BuildChineseToKey()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        // 规范中文 → Key（反查 PropertyToName）；历史显示名别名由 RegisterDisplayNames 登记
        foreach (var kvp in ProcessNames.PropertyToName)
        {
            map[kvp.Value] = kvp.Key;
        }
        return map;
    }

    /// <summary>是否为合法英文 Key（Ordinal）</summary>
    public static bool IsKey(string? value)
        => !string.IsNullOrEmpty(value) && KeySet.Contains(value!);

    /// <summary>
    /// 归一为稳定 Key：已是 Key 原样返回；规范中文/别名反查；已登记的配置显示名反查；未知返回 null。
    /// </summary>
    public static string? ToKey(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (KeySet.Contains(value)) return value;
        if (ChineseToKey.TryGetValue(value, out var key)) return key;
        return RegisteredDisplayToKey.TryGetValue(value, out var regKey) ? regKey : null;
    }

    /// <summary>
    /// 归一为显示中文：Key → 规范中文；已是中文（规范/别名）或未知值原样返回（兼容存量）。
    /// </summary>
    public static string? ToChinese(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (ProcessNames.PropertyToName.TryGetValue(value, out var cn)) return cn;
        // 已是中文（含别名）或未知值：原样返回
        return value;
    }
}
