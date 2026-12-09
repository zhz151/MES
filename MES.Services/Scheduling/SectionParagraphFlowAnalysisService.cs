using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Scheduling;
using MES.Core.Interfaces.Scheduling;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Services.Extensions;
using MES.Services.Helpers;

namespace MES.Services.Scheduling;

/// <summary>
/// 生产段落流转量分析服务 — 按生产段落汇总待在产量数据。
/// 段落由 3 类配置自动生成（冷轧拔=生产模式 / 普通工段=StandardWorkDays〔含 7 个检验项与普通入库〕 / 表检=按 3 产类固定），
/// 聚合按段落类别直接匹配待在产三维行；表检 3 行改走流水线解析（以「待执行所在生产模式」判定产类）。
/// 冷轧互替（如 50↔60 / 20↔30）按「合并产能池」处理：重量/批次数/日产合计相同、两行显示一致。
/// </summary>
public class SectionParagraphFlowAnalysisService : ISectionParagraphFlowAnalysisService
{
    private readonly AppDbContext _context;
    private readonly ISectionProductionStatusService _statusService;
    private readonly ISectionParagraphConfigService _paragraphService;

    public SectionParagraphFlowAnalysisService(
        AppDbContext context,
        ISectionProductionStatusService statusService,
        ISectionParagraphConfigService paragraphService)
    {
        _context = context;
        _statusService = statusService;
        _paragraphService = paragraphService;
    }

    public async Task<List<SectionParagraphFlowAnalysisDto>> GetAnalysisAsync()
    {
        // 1. 段落配置（内部先同步 3 类配置展开的期望段落集再返回）
        var allParagraphs = (await _paragraphService.GetSettingsAsync())
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.Id)
            .ToList();

        // 2. 仅显示「日流转设定 + 偏少天数 + 过多天数」三项齐备的行
        var paragraphs = allParagraphs
            .Where(p => p.DailyFlowTarget.HasValue && p.LowerLimitDays.HasValue && p.UpperLimitDays.HasValue)
            .ToList();
        if (paragraphs.Count == 0)
            return new List<SectionParagraphFlowAnalysisDto>();

        // 3. 待在产三维现况（(生产模式,工段,产类) → 生产中+待产重量/批次数）
        var statusData = await _statusService.GetStatusAsync();

        // 4. 逐段落基础聚合（冷轧/普通工段按三维匹配；表检 3 行走流水线解析）
        var baseAgg = new Dictionary<int, (int Count, decimal WeightKg)>();
        foreach (var p in paragraphs)
        {
            if (p.CategoryType == ParagraphCategoryTypes.Fixed)
                continue; // 表检 3 行稍后统一走流水线解析

            int count = 0;
            decimal weightKg = 0m;
            foreach (var match in statusData)
            {
                if (!MatchesParagraph(p, match.ProcessGroupName, match.SectionName, match.ProductStatus))
                    continue;
                count += match.TotalCount;
                weightKg += match.Total ?? 0m;
            }
            baseAgg[p.Id] = (count, weightKg);
        }

        // 5. 表检 3 行：以批次「下一待执行工段」流水线解析为准（修正原三维「下一工段」跨组错位）
        var inspectionAgg = paragraphs.Any(p => p.CategoryType == ParagraphCategoryTypes.Fixed)
            ? await ComputeInspectionPendingAsync()
            : null;

        // 6. 冷轧合并产能池（有向替代：本模式可被上位模式承担，如 50→60 / 20→30）
        var substituteEdges = allParagraphs
            .Where(p => p.CategoryType == ParagraphCategoryTypes.Cold
                        && !string.IsNullOrEmpty(p.ParagraphKey)
                        && !string.IsNullOrEmpty(p.SubstituteByMode))
            .Select(p => (Lower: p.ParagraphKey!, Upper: p.SubstituteByMode!))
            .ToList();
        var coldByKey = paragraphs
            .Where(p => p.CategoryType == ParagraphCategoryTypes.Cold && !string.IsNullOrEmpty(p.ParagraphKey))
            .GroupBy(p => p.ParagraphKey!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // 7. 组装结果（精确吨值 DTO 存值，前端单行显示时取整）
        var results = new List<SectionParagraphFlowAnalysisDto>(paragraphs.Count);
        foreach (var p in paragraphs)
        {
            int count;
            decimal weightKg;
            decimal dailyTarget;

            if (p.CategoryType == ParagraphCategoryTypes.Fixed)
            {
                var key = p.ParagraphKey ?? string.Empty;
                (count, weightKg) = inspectionAgg != null && inspectionAgg.TryGetValue(key, out var ia)
                    ? ia
                    : (0, 0m);
                dailyTarget = p.DailyFlowTarget ?? 0m;
            }
            else if (p.CategoryType == ParagraphCategoryTypes.Cold && !string.IsNullOrEmpty(p.ParagraphKey))
            {
                // 合并产能池：合计同池已显示行的重量、批次数、日产（两行同值）
                var poolKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { p.ParagraphKey };
                foreach (var (lower, upper) in substituteEdges)
                {
                    if (string.Equals(p.ParagraphKey, lower, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(p.ParagraphKey, upper, StringComparison.OrdinalIgnoreCase))
                    {
                        poolKeys.Add(lower);
                        poolKeys.Add(upper);
                    }
                }

                count = 0;
                weightKg = 0m;
                dailyTarget = 0m;
                foreach (var poolKey in poolKeys)
                {
                    if (!coldByKey.TryGetValue(poolKey, out var member))
                        continue; // 仅已显示行参与池化
                    var agg = baseAgg[member.Id];
                    count += agg.Count;
                    weightKg += agg.WeightKg;
                    dailyTarget += member.DailyFlowTarget ?? 0m;
                }
            }
            else
            {
                var agg = baseAgg[p.Id];
                count = agg.Count;
                weightKg = agg.WeightKg;
                dailyTarget = p.DailyFlowTarget ?? 0m;
            }

            // 精确吨值（DTO 存精确值：前端单行显示时取整、消除逐行取整放大）
            var pendingTonsExact = weightKg / 1000m;
            // 取整吨（仅供可持续天数与状态判定，保持既有判定口径）
            var pendingTons = Math.Round(pendingTonsExact, 0);

            var sustainableDays = dailyTarget > 0
                ? Math.Round(pendingTons / dailyTarget, 1)
                : (decimal?)null;

            string? status = null;
            if (sustainableDays.HasValue && p.LowerLimitDays.HasValue && p.UpperLimitDays.HasValue)
            {
                if (sustainableDays.Value < p.LowerLimitDays.Value)
                    status = SustainStatusKeys.Insufficient;
                else if (sustainableDays.Value > p.UpperLimitDays.Value)
                    status = SustainStatusKeys.Excessive;
                else
                    status = SustainStatusKeys.Normal;
            }

            results.Add(new SectionParagraphFlowAnalysisDto
            {
                Id = p.Id,
                ParagraphName = p.ParagraphName,
                DisplayOrder = p.DisplayOrder,
                PendingTotal = pendingTons > 0 ? pendingTonsExact : null,
                PendingBatchCount = count,
                DailyFlowTarget = p.DailyFlowTarget,
                SustainableDays = sustainableDays,
                LowerLimitDays = p.LowerLimitDays,
                UpperLimitDays = p.UpperLimitDays,
                StatusJudgment = status,
            });
        }

        return results;
    }

    /// <summary>
    /// 表检 3 行待在产聚合：逐批次解析「下一待执行工段」，仅当该待执行位置恰为「表检」时计入；
    /// 产类以「待执行所在生产模式」的制造规格判定（修正原三维数据把下一生产模式与下一工段错配的偏差）。
    /// 返回 荒管检/在制检/成品检 → (批次数, 重量kg)。
    /// </summary>
    private async Task<Dictionary<string, (int Count, decimal WeightKg)>> ComputeInspectionPendingAsync()
    {
        var result = new Dictionary<string, (int Count, decimal WeightKg)>(StringComparer.OrdinalIgnoreCase)
        {
            [BatchPlanSectionTabs.RoughTubeInspection] = (0, 0m),
            [BatchPlanSectionTabs.InProcessInspection] = (0, 0m),
            [BatchPlanSectionTabs.FinishedInspection] = (0, 0m),
        };

        var batches = await _context.Set<ProductionBatch>()
            .AsNoTracking()
            .Where(b => b.Status != BatchStatus.Completed)
            .Select(b => new
            {
                b.Id,
                b.CurrentValidWeight,
                b.CurrentGroupName,
                b.CurrentSectionName,
                b.CurrentSectionCompleted,
                b.ManufacturingItem,
                b.Specification,
            })
            .ToListAsync();

        if (batches.Count == 0)
            return result;

        var batchIds = batches.Select(b => b.Id).ToList();
        var pgByBatch = (await _context.Set<ProcessGroup>()
                .AsNoTracking()
                .Where(pg => batchIds.Contains(pg.ProductionBatchId))
                .ToListAsync())
            .GroupBy(pg => pg.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.SequenceNumber).ToList());

        foreach (var b in batches)
        {
            var weight = b.CurrentValidWeight ?? 0m;
            if (weight <= 0m) continue;

            if (!pgByBatch.TryGetValue(b.Id, out var pgs) || pgs.Count == 0)
                continue;

            var pending = ResolvePendingPosition(pgs, b.CurrentGroupName, b.CurrentSectionName, b.CurrentSectionCompleted);
            if (pending == null || pending.PipelineDone || !pending.SectionSequence.HasValue)
                continue;

            // 待执行位置是否恰为「表检」：该组的表检工段序号 == 当前待执行序号
            var pendingGroup = pending.Group;
            var inspectionSeq = pendingGroup.GetSectionSequence(SectionKeys.Inspection);
            if (!inspectionSeq.HasValue || inspectionSeq.Value != pending.SectionSequence.Value)
                continue;

            // 产类以「待执行所在生产模式」判定
            var processKey = ProcessKeys.ToKey(pendingGroup.ProcessName) ?? pendingGroup.ProcessName;
            var productStatus = ProductStatusHelper.Calculate(
                processKey, pendingGroup.ManufacturingSpec, b.ManufacturingItem, pgs, b.Specification);

            var key = productStatus switch
            {
                ProductStatuses.RoughTube => BatchPlanSectionTabs.RoughTubeInspection,
                ProductStatuses.Finished => BatchPlanSectionTabs.FinishedInspection,
                _ => BatchPlanSectionTabs.InProcessInspection,
            };
            var cur = result[key];
            result[key] = (cur.Count + 1, cur.WeightKg + weight);
        }

        return result;
    }

    /// <summary>
    /// 段落三维匹配（配置驱动 3 类规则，口径与批次计划汇总 Tab 对齐）：
    /// 冷轧拔=生产模式直接命中（ParagraphKey 即生产模式 Key）且 工段=冷轧拔；
    /// 普通工段=工段命中（含其余 7 个检验项与普通入库；不再排除冷轧生产模式——冷轧拔段落已按工段限定，天然互斥）；
    /// 表检=仅「表检」工段按产类划分（荒管检=RoughTube、在制检=InProgress、成品检=Finished）。
    /// </summary>
    private static bool MatchesParagraph(SectionParagraphConfigDto paragraph, string processKey, string sectionKey, string productStatus)
    {
        switch (paragraph.CategoryType)
        {
            case ParagraphCategoryTypes.Cold:
                return string.Equals(paragraph.ParagraphKey, processKey, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(sectionKey, SectionKeys.ColdRolling, StringComparison.OrdinalIgnoreCase);
            case ParagraphCategoryTypes.Section:
                return string.Equals(paragraph.ParagraphKey, sectionKey, StringComparison.OrdinalIgnoreCase);
            case ParagraphCategoryTypes.Fixed:
                // 固定行只承接「表检」工段；其余 7 个检验项按普通工段参与，不得重复计入固定行
                if (!string.Equals(sectionKey, SectionKeys.Inspection, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (paragraph.ParagraphKey == BatchPlanSectionTabs.RoughTubeInspection)
                    return string.Equals(productStatus, ProductStatuses.RoughTube, StringComparison.OrdinalIgnoreCase);
                if (paragraph.ParagraphKey == BatchPlanSectionTabs.InProcessInspection)
                    return string.Equals(productStatus, ProductStatuses.InProgress, StringComparison.OrdinalIgnoreCase);
                if (paragraph.ParagraphKey == BatchPlanSectionTabs.FinishedInspection)
                    return string.Equals(productStatus, ProductStatuses.Finished, StringComparison.OrdinalIgnoreCase);
                return false;
            default:
                return false;
        }
    }

    /// <summary>批次「下一待执行工段」位置：工序组 + 工段序号；流水线走完时 PipelineDone = true</summary>
    private sealed record PendingPosition(ProcessGroup Group, int? SectionSequence, bool PipelineDone);

    /// <summary>
    /// 解析批次下一待执行工段：
    /// 当前工段未完成 → 当前工段；已完成 → 同组内下一工段；同组走完 → 下一工序组的首个工段；
    /// 未开始任何生产模式 → 流水线首个工序组的首个工段。
    /// </summary>
    private static PendingPosition? ResolvePendingPosition(
        List<ProcessGroup> pgs,
        string? currentGroupName,
        string? currentSectionName,
        bool? currentSectionCompleted)
    {
        if (pgs.Count == 0) return null;

        if (string.IsNullOrWhiteSpace(currentGroupName))
            return new PendingPosition(pgs[0], GetMinSectionSequence(pgs[0]), false);

        var currentPg = pgs.FirstOrDefault(pg => IsSameGroupName(pg.ProcessName, currentGroupName));
        if (currentPg == null)
            return new PendingPosition(pgs[0], GetMinSectionSequence(pgs[0]), false);

        var curSeq = currentPg.GetSectionSequence(currentSectionName);
        if (!curSeq.HasValue)
            return new PendingPosition(currentPg, null, false); // 无法定位当前工段：视为该组内待定

        if (currentSectionCompleted != true)
            return new PendingPosition(currentPg, curSeq.Value, false);

        var nextSeq = GetNextSectionSequence(currentPg, curSeq.Value);
        if (nextSeq.HasValue)
            return new PendingPosition(currentPg, nextSeq.Value, false);

        // 当前工序组已完成 → 进入下一个工序组的首个工段
        var nextGroup = pgs
            .Where(pg => pg.SequenceNumber > currentPg.SequenceNumber)
            .OrderBy(pg => pg.SequenceNumber)
            .FirstOrDefault();
        if (nextGroup == null)
            return new PendingPosition(currentPg, null, true); // 流水线已走完

        return new PendingPosition(nextGroup, GetMinSectionSequence(nextGroup), false);
    }

    /// <summary>两个工序组名称是否指向同一生产模式（英文 Key / 中文名归一后比对）</summary>
    private static bool IsSameGroupName(string? a, string? b)
    {
        var x = ProcessKeys.ToKey(a) ?? a;
        if (string.IsNullOrWhiteSpace(x)) return false;
        var y = ProcessKeys.ToKey(b) ?? b;
        return string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>工序组内最小的工段序号（首个待执行工段）；无任何工段时返回 null</summary>
    private static int? GetMinSectionSequence(ProcessGroup pg)
    {
        int? min = null;
        foreach (var s in pg.GetNonEmptySections())
            if (min == null || s.SequenceNumber < min.Value) min = s.SequenceNumber;
        return min;
    }

    /// <summary>工序组内大于指定序号的最小工段序号（下一工段）；无更晚工段时返回 null</summary>
    private static int? GetNextSectionSequence(ProcessGroup pg, int after)
    {
        int? next = null;
        foreach (var s in pg.GetNonEmptySections())
            if (s.SequenceNumber > after && (next == null || s.SequenceNumber < next.Value))
                next = s.SequenceNumber;
        return next;
    }
}
