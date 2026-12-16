namespace MES.Core.Constants;

/// <summary>
/// 质量阈值配置键（ConfigParameter 类目 QualityThreshold）。
/// 2026-12-16 起：质量照片张数上限、成品包装编号规则由硬编码改为配置驱动（默认值与原硬编码一致）。
/// 说明：ConfigParameters.ParamValue 为 decimal，包装编号前缀字符以 ASCII 码存储（默认 80 = 'P'）。
/// </summary>
public static class QualityThresholdKeys
{
    public const string Category = "QualityThreshold";

    // ===== 质量照片张数上限 =====

    /// <summary>按「记录」计数的照片张数上限（过程检验 / 成品检验 / 自检反馈 / 成品包装）</summary>
    public const string PhotoMaxPerRecordKey = "PhotoMaxPerRecord";
    public const decimal PhotoMaxPerRecordDefault = 4m;

    /// <summary>按「照片类型」计数的照片张数上限（巡检单）</summary>
    public const string PhotoMaxPerTypeKey = "PhotoMaxPerType";
    public const decimal PhotoMaxPerTypeDefault = 4m;

    // ===== 成品包装编号 =====

    /// <summary>包装编号流水号位数（默认 3 位，如 P261115-001）</summary>
    public const string PackagingSeqDigitsKey = "PackagingSeqDigits";
    public const decimal PackagingSeqDigitsDefault = 3m;

    /// <summary>包装编号前缀字符的 ASCII 码（默认 80 = 'P'）</summary>
    public const string PackagingNoPrefixAsciiKey = "PackagingNoPrefixAscii";
    public const decimal PackagingNoPrefixAsciiDefault = 80m;

    /// <summary>默认前缀字符（'P'）</summary>
    public const char DefaultPackagingNoPrefix = 'P';

    /// <summary>包装编号日期段格式（固定 yyMMdd，如 261115；格式串不适合 decimal 参数表，收口为常量）</summary>
    public const string PackagingNoDateFormat = "yyMMdd";

    /// <summary>解析包装编号前缀字符：仅接受可见 ASCII 字符（33~126），非法值回退 'P'</summary>
    public static char ResolvePackagingPrefix(decimal configured)
    {
        var code = (int)System.Math.Clamp(configured, 0m, 1000m);
        return code is >= 33 and <= 126 ? (char)code : DefaultPackagingNoPrefix;
    }

    /// <summary>解析包装编号流水号位数：非正回退默认 3，上限 9 位</summary>
    public static int ResolvePackagingSeqDigits(decimal configured)
        => configured is > 0 ? (int)System.Math.Clamp(configured, 1m, 9m) : (int)PackagingSeqDigitsDefault;
}
