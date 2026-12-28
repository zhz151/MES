using MES.Core.Enums;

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

    /// <summary>编号方式：只读=系统生成不可改；编辑=新建时可手工录入自由文本编号</summary>
    public NumberingEditMode EditMode { get; set; } = NumberingEditMode.ReadOnly;

    /// <summary>该规则是否允许切换编号方式（仅销售订单/生产批号白名单，其余固定只读）</summary>
    public bool SupportsEditMode { get; set; }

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

    /// <summary>编号方式（仅白名单规则可传 Editable，其余规则传 Editable 会被拒绝）</summary>
    public NumberingEditMode EditMode { get; set; } = NumberingEditMode.ReadOnly;

    public string? Remark { get; set; }
}
