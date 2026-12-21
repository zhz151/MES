namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 单据编号规则配置 DTO（2026-12-21 独立配置表 NumberingRuleConfigs）。
/// </summary>
public class NumberingRuleConfigDto
{
    public int Id { get; set; }
    public string RuleKey { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Prefix { get; set; } = "";
    public string DateFormat { get; set; } = "";
    public string PrefixDateSeparator { get; set; } = "";
    public string SeqSeparator { get; set; } = "";
    public int SeqDigits { get; set; }
    public int DisplayOrder { get; set; }
    public string? Remark { get; set; }

    /// <summary>该单号字段的数据库列宽上限（只读提示）</summary>
    public int MaxLength { get; set; }

    /// <summary>按当前配置拼出的示例编号（如 CG261221001）</summary>
    public string SampleText { get; set; } = "";
}

/// <summary>
/// 单据编号规则保存请求（RuleKey 定位，仅可改格式字段与备注）
/// </summary>
public class NumberingRuleConfigSaveRequest
{
    public string RuleKey { get; set; } = "";
    public string Prefix { get; set; } = "";
    public string DateFormat { get; set; } = "";
    public string PrefixDateSeparator { get; set; } = "";
    public string SeqSeparator { get; set; } = "";
    public int SeqDigits { get; set; } = 3;
    public string? Remark { get; set; }
}
