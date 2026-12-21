using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Core.Interfaces.Configuration;

namespace MES.Services.Helpers;

/// <summary>
/// 编号规则解析与生成的共享助手（2026-12-21，配置表 NumberingRuleConfigs）。
/// 服务层注入的 INumberingRuleConfigService 为 null 时（单测直接 new）回落默认规则，
/// 保证编号生成逻辑与旧常量一致。
/// </summary>
public static class NumberingHelper
{
    /// <summary>解析生效编号规则（服务为空时回落默认规则）</summary>
    public static async Task<NumberingRuleDefinition> ResolveRuleAsync(
        INumberingRuleConfigService? service, string ruleKey)
        => service == null
            ? NumberingRuleKeys.GetDefault(ruleKey)
            : await service.GetRuleAsync(ruleKey);

    /// <summary>按规则生成下一个编号（查询既有编号 → 求最大流水 → 格式化为下一个）</summary>
    public static async Task<string> GenerateNextAsync(
        IQueryable<string> existingCodes, INumberingRuleConfigService? service, string ruleKey, DateTime date)
    {
        var rule = await ResolveRuleAsync(service, ruleKey);
        var prefix = rule.BuildPrefix(date);
        var codes = await existingCodes.Where(c => c.StartsWith(prefix)).ToListAsync();
        var max = DocumentNumberHelper.ComputeMaxSequence(codes, prefix, rule.SeqDigits);
        return DocumentNumberHelper.FormatSequence(prefix, max + 1, rule.SeqDigits);
    }
}
