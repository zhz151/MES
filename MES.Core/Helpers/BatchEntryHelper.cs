using System;
using System.Collections.Generic;
using System.Linq;

namespace MES.Core.Helpers;

/// <summary>
/// 库存包「附加生产批号」明细的格式化、解析与校验。
/// <para>
/// 存储格式：<c>,批号:支数,批号:支数,</c>（首尾各一个逗号），例如
/// <c>,2611-0002:150,2611-0003:50,</c>。
/// 首尾逗号保证 <c>Contains(",批号:")</c> 前缀精确匹配，不会把 2611-00020 误判成 2611-0002。
/// </para>
/// <para>
/// 支数允许为空（不填写）：此时该项仍写成 <c>批号:</c>（**冒号保留**），
/// 保证 <c>LIKE '%,批号:%'</c> 判定不漏匹配。
/// </para>
/// <para>
/// 用途：多个生产批号合并入库（每捆跨批）时，主批号仍存
/// <c>InventoryBatch.ProductionBatchNo</c>，其余批号及各自支数存
/// <c>InventoryBatch.AdditionalBatchEntries</c>；仅成品库使用。
/// </para>
/// <para>
/// <b>录入侧宽松解析</b>（存储格式不变，仅放宽用户输入）：全角逗号/分号/冒号自动归一，
/// 项分隔符同时接受 <c>,</c> 与 <c>;</c>；批号与支数之间可用 <c>:</c>、<c>，</c> 或 <c>,</c> 分隔，
/// 也可以直接「批号,支数」。因此下列写法均等价可用：
/// <c>SN001,200;SN002,300</c>、<c>2026-123，100；2026-154，300；</c>、<c>2026-123；2026-154；</c>、<c>2026-123</c>。
/// </para>
/// <para>
/// <b>纯数字 token 一律视为支数</b>（吸附到紧邻的前一个尚未配支数的批号）。
/// 生产批号不要求含连字符（如 <c>SN001</c> 也是批号），但**不能是纯数字**——
/// 纯数字批号会被当成支数吞掉，故无主的纯数字 token 会被 <see cref="ValidateFormat"/> 判为格式错误。
/// </para>
/// </summary>
public static class BatchEntryHelper
{
    private const char EntrySeparator = ',';
    private const char QuantitySeparator = ':';

    /// <summary>录入侧可接受的项分隔符（逗号/分号，全角已归一为这两个）。</summary>
    private static readonly char[] InputEntrySeparators = { ',', ';' };

    /// <summary>
    /// 单条附加批号明细。<see cref="Quantity"/> 为空表示前端未填写支数。
    /// </summary>
    public readonly record struct BatchEntry(string ProductionBatchNo, int? Quantity);

    /// <summary>
    /// 格式化为持久化字符串；无有效项返回 null。
    /// </summary>
    public static string? Format(IEnumerable<BatchEntry>? entries)
    {
        if (entries == null) return null;

        var parts = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.ProductionBatchNo))
            // 支数可空：空值保留冒号（"批号:"），保证 LIKE '%,批号:%' 判定仍命中
            .Select(e => $"{e.ProductionBatchNo.Trim()}{QuantitySeparator}{(e.Quantity.HasValue ? e.Quantity.Value.ToString() : string.Empty)}")
            .ToList();

        return parts.Count == 0 ? null : $"{EntrySeparator}{string.Join(EntrySeparator, parts)}{EntrySeparator}";
    }

    /// <summary>
    /// 容错解析：跳过空项与格式非法的项，绝不抛异常（判定路径必须容忍历史脏数据）。
    /// 支持全角/半角逗号、分号混用，以及「批号,支数」「批号:支数」「批号，支数」三种配对写法。
    /// </summary>
    public static IReadOnlyList<BatchEntry> Parse(string? raw) => ParseCore(raw, null);

    /// <summary>
    /// 严格解析（供录入页提交校验）：返回格式错误消息列表，空列表 = 格式合法。
    /// </summary>
    public static IReadOnlyList<string> ValidateFormat(string? raw)
    {
        var errors = new List<string>();
        ParseCore(raw, errors);
        return errors;
    }

    /// <summary>
    /// 解析内核。<paramref name="errors"/> 为 null 时静默跳过非法段（容错模式），
    /// 非 null 时逐条记录格式错误（严格模式）。
    /// </summary>
    private static List<BatchEntry> ParseCore(string? raw, List<string>? errors)
    {
        var result = new List<BatchEntry>();
        if (string.IsNullOrWhiteSpace(raw)) return result;

        // 最近一个「尚未配支数」的批号在 result 中的下标；-1 = 当前没有可吸附的目标
        var pendingIndex = -1;

        foreach (var token in SplitTokens(raw))
        {
            var idx = token.LastIndexOf(QuantitySeparator);
            if (idx >= 0)
            {
                if (idx == 0)
                {
                    errors?.Add($"「{token}」缺少生产批号");
                    pendingIndex = -1;
                    continue;
                }

                var batchNo = token[..idx].Trim();
                if (batchNo.Length == 0)
                {
                    errors?.Add($"「{token}」缺少生产批号");
                    pendingIndex = -1;
                    continue;
                }

                int? quantity = null;
                var quantityText = token[(idx + 1)..].Trim();
                if (quantityText.Length > 0)
                {
                    if (!int.TryParse(quantityText, out var parsed) || parsed <= 0)
                    {
                        errors?.Add($"「{token}」的支数必须为大于 0 的整数");
                        pendingIndex = -1;
                        continue;
                    }
                    quantity = parsed;
                }

                result.Add(new BatchEntry(batchNo, quantity));
                pendingIndex = quantity.HasValue ? -1 : result.Count - 1;
                continue;
            }

            // 纯数字 token 一律视为支数：吸附到紧邻的前一个未配支数的批号
            if (IsPureDigits(token))
            {
                if (pendingIndex >= 0 && int.TryParse(token, out var absorbed) && absorbed > 0)
                {
                    result[pendingIndex] = result[pendingIndex] with { Quantity = absorbed };
                }
                else if (pendingIndex >= 0)
                {
                    errors?.Add($"「{token}」的支数必须为大于 0 的整数");
                }
                else
                {
                    errors?.Add($"「{token}」是纯数字支数，但前面没有可对应的生产批号（请写成「批号，支数」）");
                }
                pendingIndex = -1;
                continue;
            }

            // 其余视为新批号（支数未填）
            result.Add(new BatchEntry(token, null));
            pendingIndex = result.Count - 1;
        }

        return result;
    }

    private static bool IsPureDigits(string token)
    {
        if (token.Length == 0) return false;
        foreach (var ch in token)
        {
            if (ch < '0' || ch > '9') return false;
        }
        return true;
    }

    /// <summary>
    /// 拆分录入串：全角 <c>，</c>/<c>；</c>/<c>：</c> 先归一为半角，再按 <c>,</c> 与 <c>;</c> 切 token。
    /// </summary>
    private static IEnumerable<string> SplitTokens(string raw)
    {
        var normalized = raw
            .Replace('，', EntrySeparator)
            .Replace('；', ';')
            .Replace('：', QuantitySeparator);

        return normalized.Split(InputEntrySeparators,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// 判断某生产批号是否出现在附加明细中（内存判定；EF 查询须内联
    /// <c>Contains(",批号:")</c>，不可调用本方法）。
    /// </summary>
    public static bool Contains(string? raw, string? productionBatchNo)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.IsNullOrWhiteSpace(productionBatchNo)) return false;

        return Parse(raw).Any(e => string.Equals(e.ProductionBatchNo, productionBatchNo, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 校验附加批号明细，返回错误消息列表（空列表 = 通过）。
    /// </summary>
    /// <param name="entries">附加批号明细</param>
    /// <param name="mainProductionBatchNo">主生产批号</param>
    /// <param name="totalQuantity">本库存包总支数</param>
    public static IReadOnlyList<string> Validate(
        IEnumerable<BatchEntry>? entries,
        string? mainProductionBatchNo,
        int totalQuantity)
    {
        var errors = new List<string>();
        if (entries == null) return errors;

        var list = entries.ToList();
        if (list.Count == 0) return errors;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var additionalTotal = 0;

        foreach (var entry in list)
        {
            if (string.IsNullOrWhiteSpace(entry.ProductionBatchNo))
            {
                errors.Add("附加生产批号不能为空");
                continue;
            }

            var batchNo = entry.ProductionBatchNo.Trim();

            // 支数允许为空（不填写）；填了就必须大于 0
            if (entry.Quantity.HasValue && entry.Quantity.Value <= 0)
                errors.Add($"附加生产批号 {batchNo} 的支数必须大于 0");

            if (!string.IsNullOrWhiteSpace(mainProductionBatchNo)
                && string.Equals(batchNo, mainProductionBatchNo.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"附加生产批号 {batchNo} 不能与主生产批号相同");
                continue;
            }

            if (!seen.Add(batchNo))
            {
                errors.Add($"附加生产批号 {batchNo} 重复");
                continue;
            }

            if (entry.Quantity is > 0) additionalTotal += entry.Quantity.Value;
        }

        // 未填支数的项只会让实际合计更大，故按「已填值之和」判定仍然安全
        if (additionalTotal >= totalQuantity)
            errors.Add($"附加生产批号支数合计 {additionalTotal} 必须小于本库存包总支数 {totalQuantity}（主生产批号至少 1 支）");

        return errors;
    }
}
