using System.Collections.Generic;

namespace MES.Core.Constants;

/// <summary>
/// 交态附录 / 制态附录取值常量（DictKey=DeliveryStateAppendixKey）。
/// 描述「交货状态之外的形状与加工附注」，与<see cref="MES.Core.Enums.DeliveryState"/>（4 档状态）正交：
/// 状态枚举只保留 固溶酸洗/光亮/硬态/固溶矫直，形状类（U型管、各类抛光、盘管等）一律本字典。
/// ⚠️ 本字典 Value 直接存**中文原文**（用户拍板），非英文 Key：
/// 因此配置表改 DisplayName 不会改写存量行，历史值以原文落库、以原文显示。
/// 属可扩展配置字典：用户在配置表可新增取值。
/// </summary>
public static class DeliveryStateAppendixKeys
{
    // ========== 内置取值常量（值即中文原文） ==========

    public const string UTube = "U型管";

    public const string ExternalPolished = "外抛光";

    public const string InternalPolished = "内抛光";

    public const string BothPolished = "内外抛光";

    public const string Coiled = "盘管";

    public const string Corrugated = "波纹管";

    public const string SpecialShaped = "异型管";

    public const string Square = "方管";

    public const string BrightBar = "光棒";

    /// <summary>所有内置取值的有序列表（顺序即配置表默认 DisplayOrder）</summary>
    public static readonly string[] All =
    [
        UTube, ExternalPolished, InternalPolished, BothPolished, Coiled,
        Corrugated, SpecialShaped, Square, BrightBar
    ];

    /// <summary>Value → 显示中文（本字典值即中文原文，恒等映射）</summary>
    public static readonly IReadOnlyDictionary<string, string> KeyToChinese =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [UTube] = UTube,
            [ExternalPolished] = ExternalPolished,
            [InternalPolished] = InternalPolished,
            [BothPolished] = BothPolished,
            [Coiled] = Coiled,
            [Corrugated] = Corrugated,
            [SpecialShaped] = SpecialShaped,
            [Square] = Square,
            [BrightBar] = BrightBar,
        };

    /// <summary>显示中文 → Value（本字典恒等映射，保留以与其它字典类接口一致）</summary>
    public static readonly IReadOnlyDictionary<string, string> ChineseToKey =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [UTube] = UTube,
            [ExternalPolished] = ExternalPolished,
            [InternalPolished] = InternalPolished,
            [BothPolished] = BothPolished,
            [Coiled] = Coiled,
            [Corrugated] = Corrugated,
            [SpecialShaped] = SpecialShaped,
            [Square] = Square,
            [BrightBar] = BrightBar,
        };

    private static readonly HashSet<string> KeySet = new(All, StringComparer.Ordinal);

    /// <summary>是否为合法取值（Ordinal）</summary>
    public static bool IsKey(string? value)
        => !string.IsNullOrEmpty(value) && KeySet.Contains(value!);

    /// <summary>归一为稳定 Value：已是合法值原样返回；未知返回 null。</summary>
    public static string? ToKey(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (KeySet.Contains(value)) return value;
        return ChineseToKey.TryGetValue(value, out var key) ? key : null;
    }

    /// <summary>
    /// 归一为显示中文：合法值 → 中文；存量自由文本（旧数据）原样返回；空返回 null。
    /// </summary>
    public static string? ToChinese(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (KeyToChinese.TryGetValue(value, out var cn)) return cn;
        // 存量自由文本或未知值：原样返回（不丢失历史信息）
        return value;
    }
}
