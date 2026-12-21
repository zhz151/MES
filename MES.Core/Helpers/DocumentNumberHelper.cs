namespace MES.Core.Helpers;

/// <summary>
/// 单据编号生成的共享助手。
/// 统一「前缀 + 日期 + 流水号」的拼装与最大流水号解析；编号格式（前缀/日期格式/分隔符/位数）
/// 由独立配置表 NumberingRuleConfigs 驱动（MES.Core.Constants.NumberingRuleKeys 定义默认规则）。
/// </summary>
public static class DocumentNumberHelper
{
    /// <summary>拼装编号：prefix + 补零流水号</summary>
    public static string FormatSequence(string prefix, int sequence, int digits)
        => $"{prefix}{sequence.ToString().PadLeft(digits, '0')}";

    /// <summary>
    /// 从既有编号集合中解析最大流水号：仅匹配「以 prefix 开头且后缀恰为 digits 位数字」的编号。
    /// </summary>
    public static int ComputeMaxSequence(IEnumerable<string> existingNos, string prefix, int digits)
    {
        var max = 0;
        foreach (var no in existingNos)
        {
            if (string.IsNullOrEmpty(no)) continue;
            if (!no.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var suffix = no[prefix.Length..];
            if (suffix.Length != digits) continue;
            if (int.TryParse(suffix, out var s) && s > max)
                max = s;
        }
        return max;
    }
}
