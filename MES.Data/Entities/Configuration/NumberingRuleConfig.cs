using MES.Core.Enums;

namespace MES.Data.Entities.Configuration;

/// <summary>
/// 单据编号规则配置（2026-12-21 独立配置表，每类单据一行）。
/// 编号拼装模型：{Prefix}{PrefixDateSeparator}{日期(DateFormat 格式化)}{SeqSeparator}{补零流水}；
/// DateFormat 为空时跳过日期段（也不输出 PrefixDateSeparator）。
/// RuleKey 为稳定标识（不可改），默认规则与可选值白名单见 MES.Core.Constants.NumberingRuleKeys。
/// </summary>
public class NumberingRuleConfig : BaseEntity
{
    /// <summary>规则稳定键（唯一，如 PurchaseOrder / BatchNo / Certificate）</summary>
    public string RuleKey { get; set; } = "";

    /// <summary>规则显示名（如 采购订单 / 生产批号）</summary>
    public string DisplayName { get; set; } = "";

    /// <summary>编号前缀（字母/数字，可为空如生产批号）</summary>
    public string Prefix { get; set; } = "";

    /// <summary>日期格式（空串=无日期；白名单 yy / yyMM / yyMMdd / yyyyMMdd）</summary>
    public string DateFormat { get; set; } = "";

    /// <summary>前缀与日期之间的分隔符（DateFormat 为空时忽略）</summary>
    public string PrefixDateSeparator { get; set; } = "";

    /// <summary>日期/前缀与流水号之间的分隔符</summary>
    public string SeqSeparator { get; set; } = "";

    /// <summary>流水号位数（1~9）</summary>
    public int SeqDigits { get; set; } = 3;

    /// <summary>编号方式：只读=系统生成不可改；编辑=新建时可手工录入（仅白名单规则可设）</summary>
    public NumberingEditMode EditMode { get; set; } = NumberingEditMode.ReadOnly;

    /// <summary>显示顺序</summary>
    public int DisplayOrder { get; set; }

    /// <summary>备注（含格式示例）</summary>
    public string? Remark { get; set; }
}
