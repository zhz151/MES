namespace MES.Core.Helpers;

/// <summary>
/// 单据编号生成的共享助手（2026-12-16）。
/// 统一「前缀 + 日期 + 流水号」的拼装与最大流水号解析，流水号位数由 ConfigParameter（类目 NumberingRule）驱动。
/// 前缀字符与日期格式仍由各服务常量承载（仅位数可配置）。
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

    /// <summary>取有效流水号位数（非正回退默认、范围 1~9）</summary>
    public static int ResolveDigits(decimal? configured, decimal defaultDigits)
        => MES.Core.Constants.NumberingRuleKeys.ResolveSeqDigits(configured, defaultDigits);
}
