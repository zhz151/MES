using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Auth;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Infrastructure;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.StandardRegister;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Scheduling;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Enums;
using MES.Core.Constants;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.DataExchange;
using MES.Core.Interfaces.Equipment;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.Order;
using MES.Core.Interfaces.StandardRegister;
using MES.Core.Interfaces.Quality;
using MES.Core.Interfaces.Scheduling;
using MES.Core.Interfaces.Warehouse;
using MES.Core.Interfaces.WorkOrder;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Scheduling;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Batch;
using MES.Core.Helpers;
using MES.Services.Helpers;

namespace MES.Services.Scheduling;

/// <summary>
/// 产检负荷总览服务 — 生产执行计划页顶部卡片数据源
/// </summary>
public class ProductionOverviewService : IProductionOverviewService
{
    private readonly AppDbContext _context;
    private readonly ISectionParagraphConfigService _paragraphService;
    private readonly IProcessDefinitionService _processDefinitionService;

    public ProductionOverviewService(
        AppDbContext context,
        ISectionParagraphConfigService paragraphService,
        IProcessDefinitionService processDefinitionService)
    {
        _context = context;
        _paragraphService = paragraphService;
        _processDefinitionService = processDefinitionService;
    }

    /// <summary>
    /// 产检负荷总览 — 生产执行计划页顶部卡片。
    /// 行 = ProcessDefinitions 启用项（按 DisplayOrder），成检（附加成检，主工段=包装入库）自然为一行。
    /// 列：当前快照（批次/重量 + 6 档紧急性）、主工段待在产、累加待在产、预产天数。
    /// </summary>
    public async Task<ProductionInspectionLoadDto> GetInspectionLoadAsync()
    {
        var now = DateTime.Today;
        var defs = await _processDefinitionService.GetEnabledProcessesAsync();
        var paragraphs = await _paragraphService.GetSettingsAsync();

        // 日产字典：冷轧/冷拔按 ProcessKey 查 Cold 段落；其它生产模式按主工段查 Section 段落（成检 = 包装入库）
        var coldDaily = paragraphs
            .Where(p => p.CategoryType == ParagraphCategoryTypes.Cold && !string.IsNullOrEmpty(p.ParagraphKey))
            .GroupBy(p => p.ParagraphKey!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().DailyFlowTarget ?? 0m, StringComparer.OrdinalIgnoreCase);
        var sectionDaily = paragraphs
            .Where(p => p.CategoryType == ParagraphCategoryTypes.Section && !string.IsNullOrEmpty(p.ParagraphKey))
            .GroupBy(p => p.ParagraphKey!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().DailyFlowTarget ?? 0m, StringComparer.OrdinalIgnoreCase);
        // 合并产能池：冷轧「本模式可被上位模式承担」（如 50→60、20→30）
        var substituteEdges = paragraphs
            .Where(p => p.CategoryType == ParagraphCategoryTypes.Cold
                        && !string.IsNullOrEmpty(p.ParagraphKey)
                        && !string.IsNullOrEmpty(p.SubstituteByMode))
            .Select(p => (Lower: p.ParagraphKey!, Upper: p.SubstituteByMode!))
            .ToList();

        // 批次：全部未完成批次（在产 / 未开始 / 成检中），三类统一参与快照与主工段判定
        var batches = await _context.Set<ProductionBatch>()
            .AsNoTracking()
            .Where(b => b.Status == BatchStatus.InProgress
                        || b.Status == BatchStatus.None
                        || b.Status == BatchStatus.InFinalInspection)
            .Select(b => new
            {
                b.Id,
                b.WorkOrderNo,
                b.Status,
                b.CurrentValidWeight,
                b.TheoreticalOutputWeight,
                b.CurrentGroupName,
                b.CurrentSectionName,
                b.CurrentSectionCompleted
            })
            .ToListAsync();

        var groupsByBatch = new Dictionary<int, List<ProcessGroupInfo>>();
        var batchIds = batches.Select(b => b.Id).ToList();
        if (batchIds.Count > 0)
        {
            var processGroups = await LoadProcessGroupInfosAsync(batchIds);
            groupsByBatch = processGroups
                .GroupBy(pg => pg.ProductionBatchId)
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.SequenceNumber).ToList());
        }

        // 预计算每个批次的「下一待执行工段」——主工段待在产以它为唯一判据
        var pendingPositions = new Dictionary<int, PendingPosition?>();
        foreach (var b in batches)
        {
            pendingPositions[b.Id] = groupsByBatch.TryGetValue(b.Id, out var pgs) && pgs.Count > 0
                ? ResolvePendingPosition(pgs, b.CurrentGroupName, b.CurrentSectionName, b.CurrentSectionCompleted)
                : null;
        }

        // 工单号 → 紧急性（英文 Key）
        var woNos = batches
            .Select(b => b.WorkOrderNo)
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var urgencyByWo = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (woNos.Count > 0)
        {
            var urgencyRows = await _context.Set<WorkOrderExecutionSummary>()
                .AsNoTracking()
                .Where(s => woNos.Contains(s.WorkOrderNo))
                .Select(s => new { s.WorkOrderNo, s.UrgencyLevel })
                .ToListAsync();
            foreach (var s in urgencyRows)
                urgencyByWo[s.WorkOrderNo] = UrgencyLevelKeys.ToKey(s.UrgencyLevel);
        }

        decimal BatchWeight(int? currentValidWeight, int? theoreticalOutputWeight)
            => (decimal)(currentValidWeight ?? theoreticalOutputWeight ?? 0);

        var drafts = new List<InspectionLoadRowDto>();
        var dailyByMode = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var cumulativeByMode = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        foreach (var def in defs)
        {
            var daily = coldDaily.TryGetValue(def.ProcessKey, out var cd)
                ? cd
                : (sectionDaily.TryGetValue(def.MainSection, out var sd) ? sd : 0m);
            dailyByMode[def.ProcessKey] = daily;

            var row = new InspectionLoadRowDto
            {
                ModeKey = def.ProcessKey,
                ModeName = def.ProcessName
            };

            foreach (var b in batches)
            {
                var w = BatchWeight(b.CurrentValidWeight, b.TheoreticalOutputWeight);
                if (w <= 0) continue;

                var atMode = IsCurrentAtMode(b.CurrentGroupName, def.ProcessKey, def.ProcessName);

                // 当前快照：批次当前实际执行该生产模式
                if (atMode)
                {
                    row.CurrentBatchCount++;
                    row.CurrentWeightKg += w;
                    AddUrgencyCell(row, b.WorkOrderNo, w, urgencyByWo);
                }

                if (!groupsByBatch.TryGetValue(b.Id, out var pgs) || pgs.Count == 0) continue;

                var pending = pendingPositions.GetValueOrDefault(b.Id);

                // 主工段待在产：批次「下一待执行工段」正好是该生产模式的主工段
                // （当前工段在主工段之前、主工段之前完成 → 下一工段可能正是主工段；
                //  上一个生产模式完成 → 下一模式的第一个工段若为主工段同样计入）
                if (IsPendingAtMainSection(pending, def.ProcessKey, def.ProcessName, def.MainSection))
                {
                    row.MainSectionPendingCount++;
                    row.MainSectionPendingKg += w;
                }

                // 累加待在产：批次流水线中该生产模式的主工段尚未完成
                // （含尚未到达该模式的批次；成检因此覆盖所有仍需成检的在制批次）
                var targets = pgs
                    .Where(pg => IsModeMatch(pg.ProcessName, def.ProcessKey, def.ProcessName))
                    .ToList();
                if (targets.Count > 0
                    && StillNeedsMainSection(targets, pending, def.MainSection))
                {
                    row.CumulativePendingCount++;
                    row.CumulativePendingKg += w;
                }
            }

            cumulativeByMode[def.ProcessKey] = row.CumulativePendingKg;
            drafts.Add(row);
        }

        // 预产天数：按合并产能池计算（50↔60、20↔30 两行同值）
        foreach (var row in drafts)
        {
            var pool = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { row.ModeKey };
            foreach (var (lower, upper) in substituteEdges)
            {
                if (string.Equals(row.ModeKey, lower, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(row.ModeKey, upper, StringComparison.OrdinalIgnoreCase))
                {
                    pool.Add(lower);
                    pool.Add(upper);
                }
            }

            var poolKg = pool.Sum(m => cumulativeByMode.GetValueOrDefault(m));
            var poolDaily = pool.Sum(m => dailyByMode.GetValueOrDefault(m));
            row.EstDays = poolDaily > 0
                ? (int)Math.Ceiling(poolKg / (poolDaily * 1000m))
                : 0;
        }

        // 无当前批次且无待在产的行隐藏，随后重排行号
        var rows = drafts
            .Where(r => r.CurrentBatchCount > 0 || r.CumulativePendingKg > 0m)
            .ToList();
        for (int i = 0; i < rows.Count; i++) rows[i].RowNo = i + 1;

        return new ProductionInspectionLoadDto
        {
            Rows = rows,
            GeneratedTime = DateTime.Now
        };
    }

    /// <summary>累加当前快照的紧急性分档（无工单/无紧急性值计入「无紧急性」档）</summary>
    private static void AddUrgencyCell(
        InspectionLoadRowDto row, string? workOrderNo, decimal weight,
        Dictionary<string, string?> urgencyByWo)
    {
        string? key = null;
        if (!string.IsNullOrWhiteSpace(workOrderNo))
            urgencyByWo.TryGetValue(workOrderNo, out key);
        if (!UrgencyLevelKeys.IsKey(key))
        {
            row.NoUrgencyCount++;
            row.NoUrgencyWeightKg += weight;
            return;
        }

        if (!row.UrgencyCells.TryGetValue(key!, out var cell))
        {
            cell = new InspectionLoadUrgencyCellDto();
            row.UrgencyCells[key!] = cell;
        }
        cell.Count++;
        cell.WeightKg += weight;
    }

    /// <summary>生产模式名归一为稳定 Key（英文 Key / 中文名 → Key，未知原样返回）</summary>
    private static string NormalizeModeKey(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : (ProcessKeys.ToKey(value) ?? value);

    /// <summary>
    /// 生产模式名匹配：兼容英文 Key、配置显示名与规范中文
    /// （标准 9 模式可经 ProcessKeys 归一；配置表扩展模式无 Key 映射，须按显示名原样比对）。
    /// </summary>
    private static bool IsModeMatch(string? value, string processKey, string? processName)
    {
        var v = NormalizeModeKey(value);
        if (v.Length == 0) return false;
        if (string.Equals(v, NormalizeModeKey(processKey), StringComparison.OrdinalIgnoreCase))
            return true;
        return processName != null
               && string.Equals(v, NormalizeModeKey(processName), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>批次当前是否实际执行指定生产模式</summary>
    private static bool IsCurrentAtMode(string? currentGroupName, string processKey, string? processName)
        => IsModeMatch(currentGroupName, processKey, processName);

    /// <summary>两个工序组名称是否指向同一生产模式（英文 Key / 中文名归一后比对）</summary>
    private static bool IsSameGroupName(string? a, string? b)
    {
        var x = NormalizeModeKey(a);
        return x.Length > 0
               && string.Equals(x, NormalizeModeKey(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>批次「下一待执行工段」位置：工序组 + 工段序号；流水线走完时 PipelineDone = true</summary>
    private sealed record PendingPosition(ProcessGroupInfo Group, int? SectionSequence, bool PipelineDone);

    /// <summary>
    /// 解析批次下一待执行工段：
    /// 当前工段未完成 → 当前工段；已完成 → 同组内下一工段；同组走完 → 下一工序组的首个工段；
    /// 未开始任何生产模式 → 流水线首个工序组的首个工段。
    /// </summary>
    private static PendingPosition? ResolvePendingPosition(
        List<ProcessGroupInfo> pgs,
        string? currentGroupName,
        string? currentSectionName,
        bool? currentSectionCompleted)
    {
        if (pgs.Count == 0) return null;

        if (string.IsNullOrWhiteSpace(currentGroupName))
            return new PendingPosition(pgs[0], pgs[0].GetMinSectionSequence(), false);

        var currentPg = pgs.FirstOrDefault(pg => IsSameGroupName(pg.ProcessName, currentGroupName));
        if (currentPg == null)
            return new PendingPosition(pgs[0], pgs[0].GetMinSectionSequence(), false);

        var curSeq = currentPg.GetSectionSequence(currentSectionName);
        if (!curSeq.HasValue)
            return new PendingPosition(currentPg, null, false); // 无法定位当前工段：视为该组内待定

        if (currentSectionCompleted != true)
            return new PendingPosition(currentPg, curSeq.Value, false);

        var nextSeq = currentPg.GetNextSectionSequence(curSeq.Value);
        if (nextSeq.HasValue)
            return new PendingPosition(currentPg, nextSeq.Value, false);

        // 当前工序组已完成 → 进入下一个工序组的首个工段
        var nextGroup = pgs
            .Where(pg => pg.SequenceNumber > currentPg.SequenceNumber)
            .OrderBy(pg => pg.SequenceNumber)
            .FirstOrDefault();
        if (nextGroup == null)
            return new PendingPosition(currentPg, null, true); // 流水线已走完

        return new PendingPosition(nextGroup, nextGroup.GetMinSectionSequence(), false);
    }

    /// <summary>下一待执行工段是否正好是该生产模式的主工段（主工段待在产判据）</summary>
    private static bool IsPendingAtMainSection(
        PendingPosition? pending,
        string processKey,
        string? processName,
        string mainSection)
    {
        if (pending == null || pending.PipelineDone || !pending.SectionSequence.HasValue) return false;
        if (!IsModeMatch(pending.Group.ProcessName, processKey, processName)) return false;
        var mainSeq = pending.Group.GetSectionSequence(mainSection);
        return mainSeq.HasValue && mainSeq.Value == pending.SectionSequence.Value;
    }

    /// <summary>
    /// 批次是否仍需经过本生产模式的主工段（累加待在产判据）：
    /// 目标道次晚于当前待执行位置 → 需要；更早 → 已完成；同一道次 → 待执行工段 ≤ 主工段。
    /// </summary>
    private static bool StillNeedsMainSection(
        List<ProcessGroupInfo> targets,
        PendingPosition? pending,
        string mainSection)
    {
        if (pending == null) return true;   // 无法定位：保守计入
        if (pending.PipelineDone) return false;

        return targets.Any(t =>
        {
            if (t.SequenceNumber > pending.Group.SequenceNumber) return true;  // 后续道次尚未开始
            if (t.SequenceNumber < pending.Group.SequenceNumber) return false; // 该道次已完成
            var mainSeq = t.GetSectionSequence(mainSection);
            if (!mainSeq.HasValue) return false;
            return !pending.SectionSequence.HasValue || pending.SectionSequence.Value <= mainSeq.Value;
        });
    }

    /// <summary>查询指定批次的工序组（含各工段序号列），供在产节点待量/主工段判定</summary>
    private async Task<List<ProcessGroupInfo>> LoadProcessGroupInfosAsync(List<int> batchIds)
    {
        return await _context.Set<ProcessGroup>()
            .AsNoTracking()
            .Where(pg => batchIds.Contains(pg.ProductionBatchId))
            .OrderBy(pg => pg.ProductionBatchId)
            .ThenBy(pg => pg.SequenceNumber)
            .Select(pg => new ProcessGroupInfo(
                pg.ProductionBatchId,
                pg.SequenceNumber,
                pg.ProcessName,
                pg.ManufacturingSpec,
                pg.ColdRolling, pg.OilPipeCut, pg.Degrease, pg.EmulsionWash, pg.UltrasonicWash, pg.ClothPolish,
                pg.BrightAnnealing, pg.Solution, pg.Straighten, pg.CutToLength, pg.ThicknessMeasure, pg.Pickle,
                pg.OuterPolish, pg.InnerPolish, pg.InnerGrinding, pg.OuterSpotGrinding, pg.SandBlasting,
                pg.ShotBlasting, pg.Inspection, pg.WeldingHead, pg.Welding, pg.Lubrication, pg.Packing,
                pg.Warehouse, pg.Extra1, pg.Extra2,
                pg.ColdDraw, pg.EndCutting, pg.InspectionSpare1, pg.InspectionSpare2, pg.Chamfering, pg.OtherDeformation,
                pg.PMIInspection, pg.Endoscopy, pg.HydrostaticPressure, pg.UnderwaterPneumatic,
                pg.EddyCurrent, pg.Ultrasonic, pg.PortColoring))
            .ToListAsync();
    }

    private record ProcessGroupInfo(
        int ProductionBatchId,
        int SequenceNumber,
        string ProcessName,
        string? ManufacturingSpec,
        int? ColdRolling, int? OilPipeCut, int? Degrease, int? EmulsionWash, int? UltrasonicWash, int? ClothPolish,
        int? BrightAnnealing, int? Solution, int? Straighten, int? CutToLength, int? ThicknessMeasure, int? Pickle,
        int? OuterPolish, int? InnerPolish, int? InnerGrinding, int? OuterSpotGrinding, int? SandBlasting,
        int? ShotBlasting, int? Inspection, int? WeldingHead, int? Welding, int? Lubrication, int? Packing,
        int? Warehouse, int? Extra1, int? Extra2,
        int? ColdDraw, int? EndCutting, int? InspectionSpare1, int? InspectionSpare2, int? Chamfering, int? OtherDeformation,
        int? PMIInspection, int? Endoscopy, int? HydrostaticPressure, int? UnderwaterPneumatic,
        int? EddyCurrent, int? Ultrasonic, int? PortColoring)
    {
        /// <summary>获取指定工段名称在此生产模式中的执行序号，null 表示此生产模式不含该工段</summary>
        public int? GetSectionSequence(string? sectionName)
        {
            var key = SectionKeys.ToKey(sectionName);
            if (key == null) return null;
            return key switch
            {
                SectionKeys.ColdRolling => ColdRolling,
                SectionKeys.OilPipeCut => OilPipeCut,
                SectionKeys.Degrease => Degrease,
                SectionKeys.EmulsionWash => EmulsionWash,
                SectionKeys.UltrasonicWash => UltrasonicWash,
                SectionKeys.ClothPolish => ClothPolish,
                SectionKeys.BrightAnnealing => BrightAnnealing,
                SectionKeys.Solution => Solution,
                SectionKeys.Straighten => Straighten,
                SectionKeys.CutToLength => CutToLength,
                SectionKeys.ThicknessMeasure => ThicknessMeasure,
                SectionKeys.Pickle => Pickle,
                SectionKeys.OuterPolish => OuterPolish,
                SectionKeys.InnerPolish => InnerPolish,
                SectionKeys.InnerGrinding => InnerGrinding,
                SectionKeys.OuterSpotGrinding => OuterSpotGrinding,
                SectionKeys.SandBlasting => SandBlasting,
                SectionKeys.ShotBlasting => ShotBlasting,
                SectionKeys.Inspection => Inspection,
                SectionKeys.WeldingHead => WeldingHead,
                SectionKeys.Welding => Welding,
                SectionKeys.Lubrication => Lubrication,
                SectionKeys.Packing => Packing,
                SectionKeys.Warehouse => Warehouse,
                SectionKeys.Extra1 => Extra1,
                SectionKeys.Extra2 => Extra2,
                // 6 个库内自定义工段（2026-09-27 提升为一等工段）
                SectionKeys.ColdDraw => ColdDraw,
                SectionKeys.EndCutting => EndCutting,
                SectionKeys.InspectionSpare1 => InspectionSpare1,
                SectionKeys.InspectionSpare2 => InspectionSpare2,
                SectionKeys.Chamfering => Chamfering,
                SectionKeys.OtherDeformation => OtherDeformation,
                SectionKeys.PMIInspection => PMIInspection,
                SectionKeys.Endoscopy => Endoscopy,
                SectionKeys.HydrostaticPressure => HydrostaticPressure,
                SectionKeys.UnderwaterPneumatic => UnderwaterPneumatic,
                SectionKeys.EddyCurrent => EddyCurrent,
                SectionKeys.Ultrasonic => Ultrasonic,
                SectionKeys.PortColoring => PortColoring,
                _ => null
            };
        }

        /// <summary>本工序组内最小的工段序号（首个待执行工段）；无任何工段时返回 null</summary>
        public int? GetMinSectionSequence()
        {
            int? min = null;
            foreach (var v in AllSectionSequences())
                if (v.HasValue && (min == null || v.Value < min.Value)) min = v;
            return min;
        }

        /// <summary>本工序组内大于指定序号的最小工段序号（下一工段）；无更晚工段时返回 null</summary>
        public int? GetNextSectionSequence(int after)
        {
            int? next = null;
            foreach (var v in AllSectionSequences())
                if (v.HasValue && v.Value > after && (next == null || v.Value < next.Value)) next = v;
            return next;
        }

        private IEnumerable<int?> AllSectionSequences()
        {
            yield return ColdRolling; yield return OilPipeCut; yield return Degrease; yield return EmulsionWash;
            yield return UltrasonicWash; yield return ClothPolish; yield return BrightAnnealing; yield return Solution;
            yield return Straighten; yield return CutToLength; yield return ThicknessMeasure; yield return Pickle;
            yield return OuterPolish; yield return InnerPolish; yield return InnerGrinding; yield return OuterSpotGrinding;
            yield return SandBlasting; yield return ShotBlasting; yield return Inspection; yield return WeldingHead;
            yield return Welding; yield return Lubrication; yield return Packing; yield return Warehouse;
            yield return Extra1; yield return Extra2; yield return ColdDraw; yield return EndCutting;
            yield return InspectionSpare1; yield return InspectionSpare2; yield return Chamfering; yield return OtherDeformation;
            yield return PMIInspection; yield return Endoscopy; yield return HydrostaticPressure; yield return UnderwaterPneumatic;
            yield return EddyCurrent; yield return Ultrasonic; yield return PortColoring;
        }
    }

}
