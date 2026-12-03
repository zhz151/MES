using MES.Core.Constants;
using MES.Core.DTOs.Batch;

namespace MES.Blazor.Helpers;

/// <summary>委外新建页「按坯料称重自动填充」的命中结果</summary>
public class OutsourceWeighingFillResult
{
    /// <summary>委外规格 = 称重记录的坯料规格（称重当时所选生产模式的制造规格）</summary>
    public string? OutsourceSpec { get; init; }
    /// <summary>委外支数 = 称重记录点支数</summary>
    public int Quantity { get; init; }
    /// <summary>委外重量(kg) = 称重记录重量</summary>
    public decimal Weight { get; init; }
    /// <summary>命中的称重记录</summary>
    public BatchWeighingDto Matched { get; init; } = null!;
}

/// <summary>
/// 生产委外 ← 坯料称重 自动填充匹配（纯函数，便于单测）。
/// <para>
/// 「生产道次」= 生产模式执行序号 <see cref="ProcessGroupDto.SequenceNumber"/>。
/// 变形工段（冷轧/冷拔/其他变形）：委外所属生产模式序号 与 称重记录的「下生产模式序号」相等即命中；
/// 非变形工段：委外所属生产模式序号 与 称重记录「所在生产模式序号」相等即命中。
/// </para>
/// </summary>
public static class OutsourceWeighingFillHelper
{
    /// <summary>变形工段（SectionKeys 键）</summary>
    private static readonly HashSet<string> DeformationSectionKeys =
        new(StringComparer.OrdinalIgnoreCase)
        {
            SectionKeys.ColdRolling,
            SectionKeys.ColdDraw,
            SectionKeys.OtherDeformation
        };

    /// <summary>判断工段是否为变形工段（入参为 SectionKeys 键）</summary>
    public static bool IsDeformationSection(string? sectionKey)
        => !string.IsNullOrWhiteSpace(sectionKey) && DeformationSectionKeys.Contains(sectionKey.Trim());

    /// <summary>
    /// 按委外行所属生产模式序号 + 工段，匹配批次内的称重记录；多条命中取最近一次（称重日期、Id 降序）。
    /// </summary>
    public static OutsourceWeighingFillResult? Resolve(
        IReadOnlyList<BatchWeighingDto>? weighings,
        IReadOnlyList<ProcessGroupDto>? processGroups,
        int sequenceNumber,
        string? sectionKey)
    {
        if (weighings == null || weighings.Count == 0 || sequenceNumber <= 0) return null;

        var isDeformation = IsDeformationSection(sectionKey);
        var matched = weighings
            .Where(w => isDeformation
                ? w.SequenceNumber == sequenceNumber
                : ResolveWeighSequence(w, processGroups) == sequenceNumber)
            .OrderByDescending(w => w.WeighDate)
            .ThenByDescending(w => w.Id)
            .FirstOrDefault();

        if (matched == null) return null;

        return new OutsourceWeighingFillResult
        {
            OutsourceSpec = matched.WeighProcessSpec,
            Quantity = matched.Quantity,
            Weight = matched.Weight,
            Matched = matched
        };
    }

    /// <summary>
    /// 无称重记录时的委外规格回退：
    /// 变形工段取「上一个生产模式」的制造规格（与称重命中时取 <see cref="BatchWeighingDto.WeighProcessSpec"/> 同源），
    /// 非变形工段取当前生产模式的制造规格；无法推导返回 null。
    /// </summary>
    public static string? ResolveFallbackSpec(
        IReadOnlyList<ProcessGroupDto>? processGroups,
        int sequenceNumber,
        string? sectionKey)
    {
        if (processGroups == null || processGroups.Count == 0 || sequenceNumber <= 0) return null;

        ProcessGroupDto? source;
        if (IsDeformationSection(sectionKey))
        {
            // 变形工段：进入当前模式前，上一个模式完成后的称重规格
            source = processGroups
                .Where(g => g.SequenceNumber < sequenceNumber)
                .OrderByDescending(g => g.SequenceNumber)
                .ThenByDescending(g => g.Id)
                .FirstOrDefault();
        }
        else
        {
            source = processGroups
                .Where(g => g.SequenceNumber == sequenceNumber)
                .OrderByDescending(g => g.Id)
                .FirstOrDefault();
        }

        var spec = source?.ManufacturingSpec?.Trim();
        return string.IsNullOrWhiteSpace(spec) ? null : spec;
    }

    /// <summary>
    /// 推导称重记录「所在的生产模式序号」：称重完成的是 <see cref="BatchWeighingDto.WeighProcessName"/> 那个模式，
    /// 其执行序号严格小于「下生产模式序号」；同名模式多道时优先取制造规格一致者，再取最大序号。
    /// 无法推导返回 null。
    /// </summary>
    public static int? ResolveWeighSequence(
        BatchWeighingDto weighing,
        IReadOnlyList<ProcessGroupDto>? processGroups)
    {
        if (processGroups == null || processGroups.Count == 0) return null;
        if (string.IsNullOrWhiteSpace(weighing.WeighProcessName)) return null;

        var candidates = processGroups
            .Where(g => g.SequenceNumber < weighing.SequenceNumber
                && string.Equals(g.ProcessName, weighing.WeighProcessName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (candidates.Count == 0) return null;

        var exact = candidates
            .Where(g => string.Equals(
                g.ManufacturingSpec?.Trim(),
                weighing.WeighProcessSpec?.Trim(),
                StringComparison.OrdinalIgnoreCase))
            .ToList();

        var pool = exact.Count > 0 ? exact : candidates;
        return pool.Max(g => g.SequenceNumber);
    }
}
