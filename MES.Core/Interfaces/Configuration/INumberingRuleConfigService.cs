using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.Enums;

namespace MES.Core.Interfaces.Configuration;

/// <summary>
/// 单据编号规则配置服务（2026-12-21 独立配置表 NumberingRuleConfigs）。
/// 各编号生成点通过 <see cref="GetRuleAsync"/> 读取生效规则；配置每次直读数据库（无缓存）。
/// </summary>
public interface INumberingRuleConfigService
{
    /// <summary>获取全部编号规则（按默认顺序排列，未落库的规则回落默认值）</summary>
    Task<List<NumberingRuleConfigDto>> GetAllAsync();

    /// <summary>保存单条规则的格式配置（按 RuleKey 定位；带字符集/白名单/列宽校验）</summary>
    Task<NumberingRuleConfigDto> SaveAsync(NumberingRuleConfigSaveRequest request);

    /// <summary>按 RuleKey 读取生效规则（库内无行或值非法时回落默认规则）</summary>
    Task<NumberingRuleDefinition> GetRuleAsync(string ruleKey);

    /// <summary>获取各规则生效编号方式（RuleKey → ReadOnly/Editable），供新建页判断是否可手工录号</summary>
    Task<Dictionary<string, NumberingEditMode>> GetEditModesAsync();
}
