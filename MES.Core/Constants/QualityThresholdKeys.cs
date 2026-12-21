namespace MES.Core.Constants;

/// <summary>
/// 质量阈值配置键（ConfigParameter 类目 QualityThreshold）。
/// 2026-12-16 起：质量照片张数上限由硬编码改为配置驱动（默认值与原硬编码一致）。
/// 2026-12-21 起：成品包装编号规则已迁入独立配置表 NumberingRuleConfigs（RuleKey=Packaging），本类只保留照片张数上限。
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
}
