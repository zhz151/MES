using Microsoft.EntityFrameworkCore;
using MES.Core.Helpers;

namespace MES.Services.Helpers;

/// <summary>
/// 编号生成器（前缀 + N 位数字流水，N 默认 4，可经配置 NumberingRule/ArchiveSeqDigits 调整）
/// 示例：MA0001, SU0042
/// </summary>
public static class CodeGenerator
{
    /// <summary>
    /// 生成下一个可用编码
    /// </summary>
    /// <param name="existingCodes">已存在的编码查询（IQueryable&lt;string&gt;）</param>
    /// <param name="prefix">编码前缀，如 "MA"、"SU"</param>
    /// <param name="seqDigits">流水号位数（默认 4，前缀 2 + 4 = 6 位）</param>
    /// <returns>下一个可用编码，如 "MA0042"</returns>
    public static async Task<string> GenerateNextAsync(IQueryable<string> existingCodes, string prefix, int seqDigits = 4)
    {
        var totalLength = prefix.Length + seqDigits;
        var codes = await existingCodes
            .Where(c => c.StartsWith(prefix) && c.Length == totalLength)
            .ToListAsync();

        var max = DocumentNumberHelper.ComputeMaxSequence(codes, prefix, seqDigits);
        return DocumentNumberHelper.FormatSequence(prefix, max + 1, seqDigits);
    }
}
