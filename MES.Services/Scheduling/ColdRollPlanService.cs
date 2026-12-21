using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MES.Core.Constants;
using MES.Core.DTOs.Scheduling;
using MES.Core.Interfaces.Scheduling;
using MES.Data;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Scheduling;
using MES.Data.Entities.Configuration;
using MES.Services.Extensions;
using MES.Services.Helpers;

namespace MES.Services.Scheduling;

/// <summary>
/// 冷轧计划看板服务 — 按规格维度聚合生产批次的时间桶重量分布
/// </summary>
public class ColdRollPlanService : IColdRollPlanService
{
    private readonly AppDbContext _context;
    private readonly IProcessDefinitionService _processDefService;
    private readonly IMemoryCache _cache;
    private readonly IConfigParameterService? _configService;

    /// <summary>
    /// 排机估算缓存键。排程保存/产能档案保存/机台数配置保存·删除时主动失效（四处失效点）；
    /// 批次/生产数据无统一失效入口，采用短 TTL（60 秒）保证新鲜度，兼顾重复展开时的加载性能。
    /// </summary>
    public const string MachineEstimateCacheKey = CacheKeys.ColdRollPlanMachineEstimate;

    /// <summary>
    /// 排程建议缓存键。排程保存/产能档案保存/机台数配置保存·删除时主动失效（四处失效点）。
    /// </summary>
    public const string ScheduleSuggestionCacheKey = CacheKeys.ColdRollPlanScheduleSuggestion;

    /// <summary>
    /// 机台池缓存键（引擎运行时从「排程-产能均衡」表按 SubstituteByMode 归并冷轧模式池）。
    /// 段落配置/生产模式禁用保存后主动失效，短 TTL 60 秒双保险。
    /// </summary>
    public const string MachineGroupCacheKey = CacheKeys.ColdRollPlanMachineGroups;

    public ColdRollPlanService(AppDbContext context, IProcessDefinitionService processDefService, IMemoryCache cache,
        IConfigParameterService? configService = null)
    {
        _context = context;
        _processDefService = processDefService;
        _cache = cache;
        _configService = configService;
    }

    /// <summary>冷轧「近期」窗口天数(天)：读 SchedulingThreshold/ColdRollNearDays（默认 6）。</summary>
    private async Task<int> ResolveNearDaysAsync()
    {
        if (_configService == null) return SchedulingThresholdKeys.ResolveColdRollNearDays(null);
        var map = await _configService.GetConfigMapAsync(SchedulingThresholdKeys.Category);
        return SchedulingThresholdKeys.ResolveColdRollNearDays(
            map.TryGetValue(SchedulingThresholdKeys.ColdRollNearDaysKey, out var v) ? v : null);
    }

    /// <summary>
    /// 构建中间分配数据（主列表 GetPlanAsync 与排程汇总 GetScheduleSummaryAsync 共用）
    /// 批次 → 每个冷轧生产模式一行，含三档分类输入(IsUrgent/IsNormal/AttentionMatchesCurrentCR)与时间桶(PositionDiff)
    /// </summary>
    private async Task<List<BatchAllocation>> BuildAllocationsAsync(string? sectionFilter)
    {
        var crKeys = await _processDefService.GetColdRollOrDrawKeysAsync();
        var processAliasMap = await _processDefService.GetProcessKeyAliasMapAsync();
        // 1. 加载所有在产/待产批次（投影仅加载需要的字段，减少数据传输）
        var batchProjections = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => b.Status == BatchStatus.None || b.Status == BatchStatus.InProgress)
            .Select(b => new
            {
                b.WorkOrderNo,
                b.CurrentGroupName,
                b.CurrentSectionName,
                b.CurrentSectionCompleted,
                b.NextProcess,
                b.NextSectionName,
                b.Status,
                b.CurrentValidWeight,
                b.SourceSpecification,
                b.ManufacturingItem,
                b.Specification,
                b.CurrentEquipmentName,
                b.CurrentOutsource,
                ProcessGroups = b.ProcessGroups.Select(pg => new ProcessGroup
                {
                    Id = pg.Id,
                    ProductionBatchId = pg.ProductionBatchId,
                    SequenceNumber = pg.SequenceNumber,
                    ProcessName = pg.ProcessName,
                    ManufacturingSpec = pg.ManufacturingSpec,
                    ColdRolling = pg.ColdRolling,
                    OilPipeCut = pg.OilPipeCut,
                    Degrease = pg.Degrease,
                    EmulsionWash = pg.EmulsionWash,
                    UltrasonicWash = pg.UltrasonicWash,
                    ClothPolish = pg.ClothPolish,
                    BrightAnnealing = pg.BrightAnnealing,
                    Solution = pg.Solution,
                    Straighten = pg.Straighten,
                    CutToLength = pg.CutToLength,
                    ThicknessMeasure = pg.ThicknessMeasure,
                    Pickle = pg.Pickle,
                    OuterPolish = pg.OuterPolish,
                    InnerPolish = pg.InnerPolish,
                    InnerGrinding = pg.InnerGrinding,
                    OuterSpotGrinding = pg.OuterSpotGrinding,
                    SandBlasting = pg.SandBlasting,
                    ShotBlasting = pg.ShotBlasting,
                    Inspection = pg.Inspection,
                    WeldingHead = pg.WeldingHead,
                    Welding = pg.Welding,
                    Lubrication = pg.Lubrication,
                    Packing = pg.Packing,
                    Warehouse = pg.Warehouse,
                    Extra1 = pg.Extra1,
                    Extra2 = pg.Extra2,
                    // 6 个库内自定义工段（2026-09-27 提升为一等工段）
                    ColdDraw = pg.ColdDraw,
                    EndCutting = pg.EndCutting,
                    InspectionSpare1 = pg.InspectionSpare1,
                    InspectionSpare2 = pg.InspectionSpare2,
                    Chamfering = pg.Chamfering,
                    OtherDeformation = pg.OtherDeformation,
                }).ToList()
            })
            .ToListAsync();

        // 2. LEFT JOIN WorkOrderExecutionSummary（仅加载相关批次的内存字典）
        var workOrderNos = batchProjections
            .Where(b => !string.IsNullOrEmpty(b.WorkOrderNo))
            .Select(b => b.WorkOrderNo)
            .Distinct()
            .ToList();

        var summaryDict = await _context.Set<WorkOrderExecutionSummary>()
            .AsNoTracking()
            .Where(s => workOrderNos.Contains(s.WorkOrderNo))
            .ToDictionaryAsync(s => s.WorkOrderNo!);

        // 2a. 工单暂停（IsPaused）批次排除，不参与冷轧排程（与「生产执行计划」列表口径一致）
        // 内存比较一律 OrdinalIgnoreCase（SQL Server 大小写不敏感）
        var pausedWorkOrderNos = summaryDict.Values
            .Where(s => s.IsPaused && !string.IsNullOrEmpty(s.WorkOrderNo))
            .Select(s => s.WorkOrderNo!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 2b. 加载 WorkOrderPlan 薄表（按 WorkOrderId 索引）
        var workOrderIds = summaryDict.Values.Select(s => s.WorkOrderId).Distinct().ToList();
        var planDict = await _context.Set<WorkOrderPlan>()
            .AsNoTracking()
            .Where(p => workOrderIds.Contains(p.WorkOrderId))
            .ToDictionaryAsync(p => p.WorkOrderId);

        // 3. 逐批处理
        var intermediate = new List<BatchAllocation>();

        foreach (var batch in batchProjections)
        {
            // 工单暂停批次不参与冷轧排程（Skip 后不生成任何分配行，主列表/汇总/估算/建议口径一致）
            if (!string.IsNullOrEmpty(batch.WorkOrderNo) && pausedWorkOrderNos.Contains(batch.WorkOrderNo!))
                continue;

            var summary = summaryDict.GetValueOrDefault(batch.WorkOrderNo!);

            var sortedPgs = batch.ProcessGroups
                .OrderBy(pg => pg.SequenceNumber)
                .ToList();
            if (sortedPgs.Count == 0) continue;

            // 所有冷轧类生产模式
            var coldRollPgs = sortedPgs.Where(pg => crKeys.Contains(BatchPlanService.NormalizeProcessKey(pg.ProcessName, processAliasMap))).ToList();
            if (coldRollPgs.Count == 0) continue;

            // 确定批次当前所处的生产模式序号（CurrentGroupName 混存英文 Key 与显示名，按别名归一后比较）
            var currentGroupKey = BatchPlanService.NormalizeProcessKey(batch.CurrentGroupName, processAliasMap);
            int? currentPgSeq = sortedPgs
                .Where(pg => string.Equals(
                    BatchPlanService.NormalizeProcessKey(pg.ProcessName, processAliasMap),
                    currentGroupKey, StringComparison.OrdinalIgnoreCase))
                .Select(pg => (int?)pg.SequenceNumber)
                .FirstOrDefault();

            // ===== 构建全局"工作序"：按生产模式顺序累加实际非空工段数，得到每个工段在批次全流程中的执行序号 =====
            // 例：荒管处理 3 道工段(工作序 1-3) → 三辊冷轧冷轧拔为第 4 道(工作序 4) → 附加成检(5...)。
            // 目标冷轧拔工作序与批次当前执行工作序对比：当前已越过目标 → 批次已轧完此冷轧，非待轧。
            var sectionGlobalSeq = new Dictionary<(int GroupSeq, string SectionKey), int>();
            int currentGlobalExecSeq = 0;
            {
                int running = 0;
                foreach (var pg in sortedPgs)
                {
                    foreach (var (name, _) in pg.GetNonEmptySections())
                    {
                        running++;
                        var key = SectionKeys.ToKey(name) ?? name;
                        sectionGlobalSeq[(pg.SequenceNumber, key)] = running;
                    }
                    // 批次当前生产模式已确定但无当前工段 → 视为该组已完成，当前执行工作序 = 该组最后一道工段
                    if (currentPgSeq.HasValue && pg.SequenceNumber == currentPgSeq.Value
                        && string.IsNullOrEmpty(batch.CurrentSectionName))
                    {
                        currentGlobalExecSeq = running;
                    }
                }
                // 批次有当前工段 → 取其全局工作序（未投产或匹配不到时保持 0）
                if (currentPgSeq.HasValue && !string.IsNullOrEmpty(batch.CurrentSectionName))
                {
                    var currentKey = SectionKeys.ToKey(batch.CurrentSectionName) ?? batch.CurrentSectionName;
                    currentGlobalExecSeq = sectionGlobalSeq.GetValueOrDefault((currentPgSeq.Value, currentKey), 0);
                }
            }

            // ===== 每个冷轧生产模式都生成一行 =====
            // 生产模式追踪快照（仅排程建议方式B流转折算用，其余消费方只加不读）——每批次惰性构建一次，供其全部冷轧行共享，
            // 避免同一批次 N 个冷轧组重复物化同一份快照
            List<ProcessGroupTrace>? pgTrace = null;
            foreach (var crPg in coldRollPgs)
            {
                // 工段筛选（中文 Tab 名归一为 Key 后与生产模式 ProcessName 别名归一后匹配）
                if (!string.IsNullOrEmpty(sectionFilter)
                    && !string.Equals(
                        BatchPlanService.NormalizeProcessKey(crPg.ProcessName, processAliasMap),
                        BatchPlanService.NormalizeProcessKey(sectionFilter, processAliasMap),
                        StringComparison.OrdinalIgnoreCase))
                    continue;

                // 目标冷轧拔的全局工作序（该工段在批次全流程中的执行序号）
                int targetGlobalExecSeq = sectionGlobalSeq.GetValueOrDefault(
                    (crPg.SequenceNumber, SectionKeys.ColdRolling), 0);
                if (targetGlobalExecSeq <= 0) continue; // 该生产模式无冷轧拔工段

                // 批次当前就在目标冷轧生产模式内且无当前工段 → 本组已完成，视为已过此冷轧
                if (currentPgSeq.HasValue && crPg.SequenceNumber == currentPgSeq.Value)
                {
                    if (string.IsNullOrEmpty(batch.CurrentSectionName)) continue;
                    // 当前工段是冷轧拔且已完成 → 已过
                    if (batch.CurrentSectionName == SectionKeys.ColdRolling
                        && batch.CurrentSectionCompleted == true)
                        continue;
                }

                // 工作序对比：目标冷轧拔工作序 − 批次当前执行工作序（未投产=0）
                int diff = targetGlobalExecSeq - currentGlobalExecSeq;
                if (diff < 0) continue; // 批次当前执行工作序已越过目标冷轧拔工作序 → 已轧完，跳过

                // 判断是否正在此生产模式做冷轧拔（近日在轧）
                bool isProducing = batch.Status == BatchStatus.InProgress
                    && !string.IsNullOrEmpty(batch.CurrentSectionName)
                    && batch.CurrentSectionName == SectionKeys.ColdRolling
                    && batch.CurrentSectionCompleted == false
                    && currentPgSeq.HasValue
                    && crPg.SequenceNumber == currentPgSeq.Value;

                // 只有真正在此PG做冷轧拔才能占位0（近日在轧），否则即使 diff==0 也应归入待轧今日(positionDiff=1)
                int positionDiff = isProducing ? 0 : (diff == 0 ? 1 : diff);

                // 规格维度推导
                var rollingSpec = crPg.ManufacturingSpec ?? "";
                var billetSpec = GetBilletSpec(sortedPgs, crPg, batch.SourceSpecification);
                // 产类：与生产记录同源（ProductStatusHelper），四维之一兼排机估算在制/成品拆分口径
                var productStatus = ProductStatusHelper.Calculate(
                    crPg.ProcessName, crPg.ManufacturingSpec, batch.ManufacturingItem, sortedPgs, batch.Specification);

                var plan = summary != null ? planDict.GetValueOrDefault(summary.WorkOrderId) : null;
                var urgency = plan?.UrgencyLevel ?? summary?.UrgencyLevel;
                var productionFlowProperty = plan?.ProductionFlowProperty ?? summary?.ProductionFlowProperty;
                var attentionProcess = plan?.ProductionAttentionProcess ?? summary?.ProductionAttentionProcess;

                // Model B：三档分类器输入（不再使用 IsKeyBatch/IsGeneralKeyBatch）
                // isUrgent = UrgencyLevelKeys.IsUrgent(urgency)（与下方 IsUrgent 字段同源）
                // isNormal = 正常流转；attentionMatchesCurrentCR = 关注生产模式 == 当前冷轧排程行 ProcessType（ProcessKeys 归一）
                bool isNormal = productionFlowProperty == ProductionFlowKeys.Normal;
                bool attentionMatchesCurrentCR = false;
                if (!string.IsNullOrEmpty(attentionProcess))
                {
                    var attnKey = BatchPlanService.NormalizeProcessKey(attentionProcess, processAliasMap);
                    var pgKey = BatchPlanService.NormalizeProcessKey(crPg.ProcessName, processAliasMap);
                    attentionMatchesCurrentCR = string.Equals(attnKey, pgKey, StringComparison.OrdinalIgnoreCase);
                }

                intermediate.Add(new BatchAllocation
                {
                    WorkOrderNo = batch.WorkOrderNo ?? "",
                    // 稳定 Key：ColdRollSpecSchedule/机台组均以 ProcessKey 为键，ProcessGroup.ProcessName 可能是显示名（LG50 等）
                    ProcessType = BatchPlanService.NormalizeProcessKey(crPg.ProcessName, processAliasMap),
                    BilletSpec = billetSpec,
                    RollingSpec = rollingSpec,
                    IsUrgent = UrgencyLevelKeys.IsUrgent(urgency),
                    UrgencyLevel = urgency,
                    IsNormal = isNormal,
                    AttentionMatchesCurrentCR = attentionMatchesCurrentCR,
                    PositionDiff = positionDiff,
                    Weight = batch.CurrentValidWeight ?? 0m,
                    ProductStatus = productStatus,
                    // 在轧单位或设备：优先批次「委外单位」，为空再取「设备号」（实际后续基本只有委外单位）
                    MachineNo = isProducing ? (batch.CurrentOutsource ?? batch.CurrentEquipmentName) : null,
                    ShortDisplay = GetShortDisplay(billetSpec, rollingSpec),
                    // 是否批次当前所在生产模式（flowDemand 部分一 2030 本组批次判定：5060 批次的下游 30 组不属「2030 本组」）
                    IsCurrentGroup = currentPgSeq.HasValue && crPg.SequenceNumber == currentPgSeq.Value,
                    // 生产模式追踪快照（仅排程建议「在制品保底」下游延伸折算用，其余消费方只加不读）
                    ProcessGroups = pgTrace ??= sortedPgs.Select(pg => new ProcessGroupTrace
                    {
                        ProcessName = pg.ProcessName,
                        ManufacturingSpec = pg.ManufacturingSpec,
                        SequenceNumber = pg.SequenceNumber,
                        ProductStatus = ProductStatusHelper.Calculate(
                            pg.ProcessName, pg.ManufacturingSpec, batch.ManufacturingItem, sortedPgs, batch.Specification),
                    }).ToList(),
                });
            }
        }

        return intermediate;
    }

    public async Task<List<ColdRollPlanRowDto>> GetPlanAsync(string? sectionFilter)
    {
        var nearDays = await ResolveNearDaysAsync();
        var intermediate = await BuildAllocationsAsync(sectionFilter);

        // 排程设置（判定「在档」标记：实际批次是否命中在轧/待轧档位，客户端据此决定「在轧要求/待轧要求」是否显示）
        var scheduleDict = await _context.ColdRollSpecSchedules
            .AsNoTracking()
            .Select(s => new { s.ProcessType, s.BilletSpec, s.RollingSpec, s.ProductStatus, s.CompletionType, s.RollType })
            .ToDictionaryAsync(
                s => $"{s.ProcessType}|{s.BilletSpec}|{s.RollingSpec}|{s.ProductStatus}",
                s => new { s.CompletionType, s.RollType },
                StringComparer.OrdinalIgnoreCase);

        // 5. 聚合：按 (ProcessType, BilletSpec, RollingSpec, ProductStatus) 分组
        var result = intermediate
            .GroupBy(r => new { r.ProcessType, r.BilletSpec, r.RollingSpec, r.ProductStatus })
            .Select(g =>
            {
                var row = new ColdRollPlanRowDto
                {
                    ProcessType = g.Key.ProcessType,
                    BilletSpec = g.Key.BilletSpec,
                    RollingSpec = g.Key.RollingSpec,
                    ProductStatus = g.Key.ProductStatus,
                    BatchCount = g.Count(),
                };

                // 在档标记：仅当该规格存在「实际命中排程行档位」的在轧/待轧批次时才标记，客户端据此决定
                // 「在轧要求/待轧要求」是否显示。命中判定与排程建议「计划流转量」同口径（MatchesScheduleType）：
                // 批次急/流转属性须与排程行档位匹配，否则即使规格有待流转量、排程行也有档位，该规格也不属于
                // 本次排程计划内 → 留空，人工可区分哪些规格真正在本次排程建议中（如 67-48 规格虽有待流转量，
                // 但未设入本次流转计划，则「待轧要求」不显示档位）。
                var allocList = g.ToList();
                var inProdAlloc = allocList.Where(x => x.PositionDiff == 0).ToList();
                var inWaitAlloc = allocList.Where(x => x.PositionDiff >= 1 && x.PositionDiff <= nearDays).ToList();
                var schedKey = $"{g.Key.ProcessType}|{g.Key.BilletSpec}|{g.Key.RollingSpec}|{g.Key.ProductStatus}";
                if (scheduleDict.TryGetValue(schedKey, out var sched))
                {
                    row.ProdTierMatched = inProdAlloc.Any(a =>
                        !string.IsNullOrEmpty(sched.CompletionType)
                        && MatchesScheduleType(sched.CompletionType, a.IsUrgent, a.IsNormal, a.AttentionMatchesCurrentCR, a.UrgencyLevel));
                    row.WaitTierMatched = inWaitAlloc.Any(a =>
                        !string.IsNullOrEmpty(sched.RollType)
                        && MatchesScheduleType(sched.RollType, a.IsUrgent, a.IsNormal, a.AttentionMatchesCurrentCR, a.UrgencyLevel));
                }

                decimal waitOverflow = 0m;
                foreach (var item in g)
                {
                    if (item.PositionDiff == 0)
                    {
                        row.WeightProd += item.Weight;
                        if (item.IsUrgent && item.IsNormal && item.AttentionMatchesCurrentCR)
                            row.WeightProdUrgent += item.Weight;
                        else if (item.IsUrgent && item.IsNormal)
                            row.WeightProdUrgentSub += item.Weight;
                        else if (item.IsUrgent)
                            row.WeightProdUrgentOther += item.Weight;
                    }
                    else if (item.PositionDiff == 1)
                    {
                        row.WeightToday += item.Weight;
                        AccumulateWaitUrgent(row, item);
                    }
                    else if (item.PositionDiff == 2)
                    {
                        row.WeightTomorrow += item.Weight;
                        AccumulateWaitUrgent(row, item);
                    }
                    else if (item.PositionDiff == 3)
                    {
                        row.WeightDayAfter += item.Weight;
                        AccumulateWaitUrgent(row, item);
                    }
                    else if (item.PositionDiff == 4)
                    {
                        row.WeightExt3 += item.Weight;
                        AccumulateWaitUrgent(row, item);
                    }
                    else if (item.PositionDiff == 5)
                    {
                        row.WeightExt4 += item.Weight;
                        AccumulateWaitUrgent(row, item);
                    }
                    else if (item.PositionDiff == 6)
                    {
                        row.WeightExt5 += item.Weight;
                        AccumulateWaitUrgent(row, item);
                    }
                    else if (item.PositionDiff > 6)
                    {
                        if (item.PositionDiff <= nearDays) waitOverflow += item.Weight;
                        else row.WeightDistant += item.Weight;
                    }

                }

                // 计算展示字段：近 N 天窗口由 SchedulingThreshold/ColdRollNearDays 配置（默认 6）
                decimal[] waitByDay = { row.WeightToday, row.WeightTomorrow, row.WeightDayAfter, row.WeightExt3, row.WeightExt4, row.WeightExt5 };
                row.WeightWaitNear = waitOverflow;
                for (int d = 1; d <= 6; d++)
                {
                    if (d <= nearDays) row.WeightWaitNear += waitByDay[d - 1];
                    else row.WeightDistant += waitByDay[d - 1];
                }

                // 总量 = 近日在轧 + 近日待轧 + 远日量
                row.WeightTotal = row.WeightProd + row.WeightWaitNear + row.WeightDistant;

                row.MergeDisplay = $"{row.BilletSpec}×{row.RollingSpec}-{GetProductStatusText(row.ProductStatus)}";
                row.ShortDisplay = GetShortDisplay(row.BilletSpec, row.RollingSpec);

                // 在轧设备号：从近日在轧批次的设备字段聚合（去重）
                var prodMachineNos = g.Where(x => x.PositionDiff == 0 && !string.IsNullOrEmpty(x.MachineNo))
                    .Select(x => x.MachineNo)
                    .Distinct()
                    .ToList();
                if (prodMachineNos.Any())
                    row.MachineNo = string.Join("；", prodMachineNos);

                return row;
            })
            .OrderBy(r => r.ProcessType)
            .ThenBy(r => r.BilletSpec)
            .ThenBy(r => r.RollingSpec)
            .ToList();

        return result;
    }

    /// <summary>
    /// 冷轧排程汇总：复用主列表中间数据，按 (冷轧类型, 外径跨度) 聚合分档
    /// 在轧(PositionDiff==0) 与 待轧(PositionDiff 1~6) 均按三档分类器对称分档：
    ///   优先急 = IsUrgent ∧ 正常流转 ∧ 关注==当前冷轧；顺位急 = IsUrgent ∧ 正常流转 ∧ 关注≠当前冷轧；待料急 = IsUrgent ∧ 非正常流转
    /// 余量 = 该侧总量 − 优先急 − 顺位急 − 待料急
    /// 仅统计"排程设置"中按档位排程的批次：在轧侧按 CompletionType(在轧要求)、待轧侧按 RollType(待轧要求) 匹配档位，
    /// 档位不匹配的批次不计入（如要求=优先急，则只统计优先急档，顺位急/待料急/普通批次不显示）
    /// </summary>
    public async Task<List<ColdRollPlanSummaryDto>> GetScheduleSummaryAsync(string? sectionFilter, int? maxDiff = null)
    {
        var nearDays = await ResolveNearDaysAsync();
        var allocations = await BuildAllocationsAsync(sectionFilter);

        // 仅统计"排程设置"中按档位排程的批次：
        // 在轧侧(PositionDiff==0)按 CompletionType(在轧要求)、待轧侧按 RollType(待轧要求) 匹配档位。
        // 档位语义（与批次计划 BatchPlanScheduleService/BatchPlanDto 一致）：
        //   All/Subsequent → 该侧全部批次；CrOnly → 优先急(正常流转∧关注==当前冷轧)；
        //   Urgent/Partial1 → 优先急/顺位急(正常流转)；Partial2 → A+/A急(IsUrgent)；Partial3 → A+/A急 或 B顺；None/无排程记录 → 该侧不统计
        var scheduleDict = await _context.ColdRollSpecSchedules
            .AsNoTracking()
            .Select(s => new { s.ProcessType, s.BilletSpec, s.RollingSpec, s.ProductStatus, s.CompletionType, s.RollType })
            .ToDictionaryAsync(
                s => $"{s.ProcessType}|{s.BilletSpec}|{s.RollingSpec}|{s.ProductStatus}",
                s => new { s.CompletionType, s.RollType },
                StringComparer.OrdinalIgnoreCase);

        allocations = allocations
            .Where(a =>
            {
                if (!scheduleDict.TryGetValue($"{a.ProcessType}|{a.BilletSpec}|{a.RollingSpec}|{a.ProductStatus}", out var sched))
                    return false;
                return a.PositionDiff == 0
                    ? MatchesScheduleType(sched.CompletionType, a.IsUrgent, a.IsNormal, a.AttentionMatchesCurrentCR, a.UrgencyLevel)
                    : MatchesScheduleType(sched.RollType, a.IsUrgent, a.IsNormal, a.AttentionMatchesCurrentCR, a.UrgencyLevel);
            })
            .ToList();

        // maxDiff 过滤：在轧(0)恒包含；全部(null)=待轧近(1~N，N 由 SchedulingThreshold/ColdRollNearDays 配置，默认 6)；近2天=≤2；近4天=≤4
        allocations = maxDiff.HasValue
            ? allocations.Where(a => a.PositionDiff == 0 || a.PositionDiff <= maxDiff.Value).ToList()
            : allocations.Where(a => a.PositionDiff <= nearDays).ToList();

        if (allocations.Count == 0) return new List<ColdRollPlanSummaryDto>();

        var result = allocations
            .GroupBy(a => new { a.ProcessType, a.ShortDisplay })
            .Select(g =>
            {
                var inProd = g.Where(a => a.PositionDiff == 0).ToList();
                var inWait = g.Where(a => a.PositionDiff > 0).ToList();

                decimal prodTotal = inProd.Sum(a => a.Weight);
                decimal prodUrgent = inProd.Where(a => a.IsUrgent && a.IsNormal && a.AttentionMatchesCurrentCR).Sum(a => a.Weight);
                decimal prodUrgentSub = inProd.Where(a => a.IsUrgent && a.IsNormal && !a.AttentionMatchesCurrentCR).Sum(a => a.Weight);
                decimal prodOther = inProd.Where(a => a.IsUrgent && !a.IsNormal).Sum(a => a.Weight);

                decimal waitTotal = inWait.Sum(a => a.Weight);
                decimal waitUrgent = inWait.Where(a => a.IsUrgent && a.IsNormal && a.AttentionMatchesCurrentCR).Sum(a => a.Weight);
                decimal waitUrgentSub = inWait.Where(a => a.IsUrgent && a.IsNormal && !a.AttentionMatchesCurrentCR).Sum(a => a.Weight);
                decimal waitOther = inWait.Where(a => a.IsUrgent && !a.IsNormal).Sum(a => a.Weight);

                return new ColdRollPlanSummaryDto
                {
                    ProcessType = g.Key.ProcessType,
                    ShortDisplay = g.Key.ShortDisplay,
                    BatchCount = g.Count(),
                    TotalFlowWeight = prodTotal + waitTotal,

                    ProdTotalWeight = prodTotal,
                    ProdUrgentWeight = prodUrgent,
                    ProdUrgentSubWeight = prodUrgentSub,
                    ProdOtherWeight = prodOther,
                    ProdRestWeight = prodTotal - prodUrgent - prodUrgentSub - prodOther,

                    WaitTotalWeight = waitTotal,
                    WaitUrgentWeight = waitUrgent,
                    WaitUrgentSubWeight = waitUrgentSub,
                    WaitOtherWeight = waitOther,
                    WaitRestWeight = waitTotal - waitUrgent - waitUrgentSub - waitOther,
                };
            })
            .OrderBy(r => r.ProcessType)
            .ThenBy(r => r.ShortDisplay)
            .ToList();

        return result;
    }

    /// <summary>
    /// 获取冷轧排程排机估算：按轧机类型聚合（冷轧5060/冷轧2030/冷轧三辊/冷拔，机型池由段落配置 SubstituteByMode 归并）
    /// 口径与排程汇总一致：仅已排程且匹配档位的批次，近6天（在轧+待轧，PositionDiff≤6，不含远日）
    /// 在制品/成品按产类（ProductStatus，与生产记录同源）拆分：产类=成品记成品，其余记在制品，成品+在制=流转总量
    /// 流转总量再按轧制时间拆在轧（PositionDiff=0）与待轧（PositionDiff 1~6）
    /// 机台需求数 = Σ(规格流转量 ÷ 单机单日量) ÷ 6天，对总数四舍五入（AwayFromZero）得每日台数；单机单日量为空/≤0 的规格不计入
    /// </summary>
    public async Task<List<ColdRollMachineEstimateDto>> GetMachineEstimateAsync()
    {
        // 缓存 60 秒：排程保存会主动失效（见 ColdRollSpecScheduleService.SaveAllAsync），批次/生产数据靠短 TTL 保新鲜
        return await _cache.GetOrCreateAsync(MachineEstimateCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
            return await GetMachineEstimateCoreAsync();
        }) ?? new List<ColdRollMachineEstimateDto>();
    }

    private async Task<List<ColdRollMachineEstimateDto>> GetMachineEstimateCoreAsync()
    {
        var nearDays = await ResolveNearDaysAsync();
        var allocations = await BuildAllocationsAsync(null);

        // 加载排程设置（含档位 + 兜底单机单日量），键 = ProcessType|BilletSpec|RollingSpec|ProductStatus
        var scheduleDict = await _context.ColdRollSpecSchedules
            .AsNoTracking()
            .Select(s => new { s.ProcessType, s.BilletSpec, s.RollingSpec, s.ProductStatus, s.CompletionType, s.RollType, s.DailyOutput })
            .ToDictionaryAsync(
                s => $"{s.ProcessType}|{s.BilletSpec}|{s.RollingSpec}|{s.ProductStatus}",
                s => new { s.CompletionType, s.RollType, s.DailyOutput },
                StringComparer.OrdinalIgnoreCase);

        // 产能档案（参数表）优先：单机单日量的权威来源（排程保存反哺 + 手工调整，双向同步）
        var capacityDict = await _context.ColdRollCapacities
            .AsNoTracking()
            .ToDictionaryAsync(
                c => $"{c.ProcessType}|{c.BilletSpec}|{c.RollingSpec}|{c.ProductStatus}",
                c => c.DailyOutput,
                StringComparer.OrdinalIgnoreCase);

        // 机台数配置（按单冷轧类型）：单机单日量第三级兜底（估算单机日产）
        var machineConfigDict = (await _context.ColdRollMachineConfigs.AsNoTracking().ToListAsync())
            .ToDictionary(c => c.ProcessType, StringComparer.OrdinalIgnoreCase);

        // 档位过滤 + 近期窗口（在轧0恒包含，待轧1~nearDays，不含远日；窗口由 SchedulingThreshold/ColdRollNearDays 配置）——与排程汇总 GetScheduleSummaryAsync 一致
        var scheduled = allocations
            .Where(a =>
            {
                if (!scheduleDict.TryGetValue($"{a.ProcessType}|{a.BilletSpec}|{a.RollingSpec}|{a.ProductStatus}", out var sched))
                    return false;
                return a.PositionDiff == 0
                    ? MatchesScheduleType(sched.CompletionType, a.IsUrgent, a.IsNormal, a.AttentionMatchesCurrentCR, a.UrgencyLevel)
                    : MatchesScheduleType(sched.RollType, a.IsUrgent, a.IsNormal, a.AttentionMatchesCurrentCR, a.UrgencyLevel);
            })
            .Where(a => a.PositionDiff <= nearDays)
            .ToList();

        // 轧机类型归并（ProcessType 英文 Key，机台组定义配置表驱动：LoadMachineGroupsAsync）
        var machineTypeGroups = await LoadMachineGroupsAsync();

        var result = new List<ColdRollMachineEstimateDto>();
        foreach (var group in machineTypeGroups)
        {
            var groupAlloc = scheduled.Where(a => group.ContainsKey(a.ProcessType)).ToList();

            decimal flowTotal = groupAlloc.Sum(a => a.Weight);
            // 在制/成品按产类拆分（ProductStatusHelper 计算，与生产记录同源；冷轧行产类仅可能为在制/成品）
            decimal finished = groupAlloc.Where(a => ProductStatuses.IsFinished(a.ProductStatus)).Sum(a => a.Weight);
            decimal inProcess = flowTotal - finished;
            // 流转总量按轧制时间拆：在轧(PositionDiff=0) + 待轧(PositionDiff 1~6)
            decimal inRoll = groupAlloc.Where(a => a.PositionDiff == 0).Sum(a => a.Weight);
            decimal waitRoll = flowTotal - inRoll;

            // 机台需求：Σ(规格流转量 ÷ 单机单日量) ÷ 6天，四舍五入；单机单日量为空/≤0 的规格贡献 0
            // 单机单日量取值：产能档案（参数表）→ 排程小表 → 机台数配置估算单机日产（按冷轧类型兜底）
            int MachineCountOf(IEnumerable<BatchAllocation> allocs)
            {
                decimal machineDays = 0m;
                foreach (var a in allocs)
                {
                    var key = $"{a.ProcessType}|{a.BilletSpec}|{a.RollingSpec}|{a.ProductStatus}";
                    capacityDict.TryGetValue(key, out var capOutput);
                    decimal? schedOutput = scheduleDict.TryGetValue(key, out var sched) ? sched.DailyOutput : null;
                    var dailyOutput = PickDailyOutput(capOutput, schedOutput, a.ProcessType, machineConfigDict);

                    if (dailyOutput.HasValue)
                        machineDays += a.Weight / (dailyOutput.Value * nearDays);
                }
                return (int)Math.Round(machineDays, MidpointRounding.AwayFromZero);
            }

            var machineCount = MachineCountOf(groupAlloc);

            result.Add(new ColdRollMachineEstimateDto
            {
                MachineType = group.Display,
                FlowTotalWeight = flowTotal,
                InRollWeight = inRoll,
                WaitRollWeight = waitRoll,
                InProcessWeight = inProcess,
                FinishedWeight = finished,
                MachineCount = machineCount,
                // 日产流转量 = 近期流转总量 ÷ nearDays（日均处理量，与机台需求数同口径）
                DailyFlowWeight = flowTotal / nearDays,
            });
        }

        return result;
    }

    /// <summary>
    /// 获取冷轧排程建议（半自动）：机台类型组级 优先急锁定 → 流转保底 → 产能平衡 三步决策。
    /// 只读不写，矛盾（A/A'/B）标注交人；一键采用由前端走既有 save-all 通道回填小表。
    /// </summary>
    public async Task<List<ColdRollScheduleSuggestionDto>> GetScheduleSuggestionAsync()
    {
        // 缓存 60 秒：排程保存/产能档案保存/机台数配置保存·删除会主动失效（四处失效点）
        return await _cache.GetOrCreateAsync(ScheduleSuggestionCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
            return await BuildScheduleSuggestionCoreAsync();
        }) ?? new List<ColdRollScheduleSuggestionDto>();
    }

    private async Task<List<ColdRollScheduleSuggestionDto>> BuildScheduleSuggestionCoreAsync()
    {
        var nearDays = await ResolveNearDaysAsync();
        var allocations = await BuildAllocationsAsync(null);
        var processAliasMap = await _processDefService.GetProcessKeyAliasMapAsync();

        // 排程设置（含档位 + 单机单日量 + 机台/备注），键 = ProcessType|BilletSpec|RollingSpec|ProductStatus
        var scheduleDict = await _context.ColdRollSpecSchedules
            .AsNoTracking()
            .Select(s => new { s.ProcessType, s.BilletSpec, s.RollingSpec, s.ProductStatus, s.CompletionType, s.RollType, s.DailyOutput, s.MachineNo, s.MergeDisplay, s.Remark })
            .ToDictionaryAsync(
                s => $"{s.ProcessType}|{s.BilletSpec}|{s.RollingSpec}|{s.ProductStatus}",
                s => new ScheduleRow
                {
                    CompletionType = s.CompletionType,
                    RollType = s.RollType,
                    DailyOutput = s.DailyOutput,
                    MachineNo = s.MachineNo,
                    MergeDisplay = s.MergeDisplay,
                    Remark = s.Remark,
                },
                StringComparer.OrdinalIgnoreCase);

        // 产能档案（参数表）优先：单机单日量的权威来源（排程保存反哺 + 手工调整，双向同步）
        var capacityDict = await _context.ColdRollCapacities
            .AsNoTracking()
            .ToDictionaryAsync(
                c => $"{c.ProcessType}|{c.BilletSpec}|{c.RollingSpec}|{c.ProductStatus}",
                c => c.DailyOutput,
                StringComparer.OrdinalIgnoreCase);

        // 机台数配置（按单冷轧类型）
        var machineConfigDict = (await _context.ColdRollMachineConfigs.AsNoTracking().ToListAsync())
            .ToDictionary(c => c.ProcessType, StringComparer.OrdinalIgnoreCase);

        // 轧机类型归并（覆盖关系：60 可干 50、30 覆盖 20，机台需求按组聚合；组定义配置表驱动：LoadMachineGroupsAsync）
        var machineTypeGroups = await LoadMachineGroupsAsync();

        // 四维 key 合并：scheduleDict 现有行必保（save-all 按 incoming 删僵尸）+ allocations 新维度必提（尤其优先急行）
        var allKeys = scheduleDict.Keys
            .Concat(allocations.Select(a => KeyOf(a)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // 目标池（30/20）：在制品保底的承接方；不存在则不启用保底
        var targetPool = FindTargetPool(machineTypeGroups);

        var result = new List<ColdRollScheduleSuggestionDto>();
        foreach (var group in machineTypeGroups)
        {
            var groupAlloc = allocations.Where(a => group.ContainsKey(a.ProcessType)).ToList();
            var groupKeys = allKeys
                .Where(k => group.ContainsKey(ProcessTypeOf(k)))
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // 组内机型配置之和（无配置机型=0）
            int minMachines = group.Keys.Sum(k => machineConfigDict.GetValueOrDefault(k)?.MinMachines ?? 0);
            int maxMachines = group.Keys.Sum(k => machineConfigDict.GetValueOrDefault(k)?.MaxMachines ?? 0);

            // 组近期可流转量（全部批次，不论是否排程；窗口 SchedulingThreshold/ColdRollNearDays）/ 在制量（展示）
            // 「本次计划流转量」在行级建议构建后按建议档位求和（= 明细行计划量之和，见 result.Add 处 PlannedFlowWeight）
            var groupNear = groupAlloc.Where(a => a.PositionDiff <= nearDays).ToList();
            decimal flowTotalWeight = groupNear.Sum(a => a.Weight);
            decimal inProcessWeight = groupNear.Where(a => a.PositionDiff == 0).Sum(a => a.Weight);

            // 当前档位（组内有排程行的最宽档；无则 "-"）与现状机台数
            string currentTier = ComputeCurrentTier(groupKeys, scheduleDict);
            int currentCount = CountAtCurrentTiers(groupAlloc, scheduleDict, capacityDict, machineConfigDict, nearDays);

            // 产能平衡最小目标 = 本组最小机台数（在制品保底在下方按目标池另行处理）
            int minTarget = minMachines;

            // ===== 档位决策：默认「优先急/顺位急/待料急」起步，双向调整（产能平衡）=====
            string suggestedTier;
            string status = "OK";
            var conflicts = new List<string>();
            string? inProdTier = null;      // 供给池（60/50）：在制品行（产类=在制）档位
            string? finishedTier = null;    // 供给池（60/50）：成品行（产类=成品）档位

            if (groupKeys.Count == 0)
            {
                suggestedTier = "-"; // 无排程行无批次，无可建议
            }
            else if (maxMachines <= 0)
            {
                // 未配置机台数上限：无区间约束，保持默认原始档（优先急锁定在行级仍生效）
                suggestedTier = "Partial2";
            }
            else
            {
                // 统一产能平衡：凡配了 MaxMachines 的组都受机台数上限约束——超上限向窄收、不足向宽放，
                // 收窄/放宽均无达标档则标注矛盾 A/A'（A 全量不足 / A' 优先急超上限）。
                var chosen = ChooseTierBidirectional(group.Display, groupAlloc, minTarget, maxMachines, scheduleDict, capacityDict, machineConfigDict, nearDays);
                suggestedTier = chosen.tier;
                status = chosen.status;
                conflicts.AddRange(chosen.conflicts);
            }

            // ===== 在制品保底（仅供给池 60/50 → 目标池 30/20）=====
            // 目标值 = 目标池(30/20)最小机台数之和；供给 = 本池「产类=在制品」且排程后下一冷轧落在目标池的料，
            // 按目标池单机单日量折算的机台需求。先只在制品档位喂饱目标，再压成品档位保证本组不超上限。
            if (suggestedTier != "-" && targetPool != null && IsSupplierPool(group))
            {
                int targetMin = targetPool.Keys.Sum(k => machineConfigDict.GetValueOrDefault(k)?.MinMachines ?? 0);
                var inProdAlloc = groupAlloc.Where(a => !ProductStatuses.IsFinished(a.ProductStatus)).ToList();
                var finishedAlloc = groupAlloc.Where(a => ProductStatuses.IsFinished(a.ProductStatus)).ToList();
                if (inProdAlloc.Count > 0 && targetMin > 0)
                {
                    inProdTier = suggestedTier;
                    finishedTier = suggestedTier;

                    // 阶段1：只放宽在制品档位，直到折算供给 ≥ 目标池最小机台数 或 放宽到 All
                    int guard1 = 0;
                    while (CountInProdSupplyToTarget(inProdAlloc, inProdTier, capacityDict, scheduleDict, machineConfigDict, group, targetPool, nearDays, processAliasMap) < targetMin
                        && inProdTier != "All" && guard1++ < 5)
                    {
                        var nextIn = TierStepWide(inProdTier);
                        if (nextIn == null) break;
                        inProdTier = nextIn;
                    }
                    int supplyMax = CountInProdSupplyToTarget(inProdAlloc, inProdTier, capacityDict, scheduleDict, machineConfigDict, group, targetPool, nearDays, processAliasMap);
                    if (supplyMax < targetMin)
                    {
                        status = status == "OK" ? "B" : status + ",B";
                        conflicts.Add($"{group.Display}：在制品全量排程折算可供给 {targetPool.Display} 仅 {supplyMax} 台 < {targetPool.Display} 最小机台数 {targetMin} 台，请人工补料或放宽产能");
                    }

                    // 阶段2：放宽后若本组总机台（在制+成品）超出组上限 → 压缩成品档位让路
                    int guard2 = 0;
                    while (CountAtTier(inProdAlloc, inProdTier, scheduleDict, capacityDict, machineConfigDict, nearDays)
                            + CountAtTier(finishedAlloc, finishedTier, scheduleDict, capacityDict, machineConfigDict, nearDays) > maxMachines
                        && finishedTier != "CrOnly" && guard2++ < 5)
                    {
                        var nextFin = TierStepNarrow(finishedTier);
                        if (nextFin == null) break;
                        finishedTier = nextFin;
                    }
                    int totalAfter = CountAtTier(inProdAlloc, inProdTier, scheduleDict, capacityDict, machineConfigDict, nearDays)
                                   + CountAtTier(finishedAlloc, finishedTier, scheduleDict, capacityDict, machineConfigDict, nearDays);
                    if (totalAfter > maxMachines)
                    {
                        status = status == "OK" ? "A'" : status + ",A'";
                        conflicts.Add($"{group.Display}：在制品保底放宽后总机台 {totalAfter} 台仍超最大 {maxMachines} 台（成品已压至最窄），请人工调整产能档案或机台配置");
                    }
                }
            }

            // 行级建议（按决策对象回填：三辊/冷拔→Partial2；目标池→组档；供给池→在制/成品档；矛盾→null 仅优先急锁定）
            var items = groupKeys
                .Select(k =>
                {
                    string? itemTier = null;
                    if (suggestedTier != "-")
                    {
                        if (inProdTier != null && finishedTier != null)
                        {
                            bool isFin = string.Equals(k.Split('|')[3], ProductStatuses.Finished, StringComparison.OrdinalIgnoreCase);
                            itemTier = isFin ? finishedTier : inProdTier;
                        }
                        else
                        {
                            itemTier = suggestedTier;
                        }
                    }
                    return BuildSuggestionItem(k, scheduleDict, allocations, itemTier, nearDays);
                })
                .ToList();

            bool tierChanged = suggestedTier != "-"
                && !string.Equals(suggestedTier, currentTier, StringComparison.OrdinalIgnoreCase);

            // 档位显示名：CurrentTier=最宽档名；SuggestedTier=建议档名（始终显示档位名，不显示"保持"——与当前一致时档位名即建议值，避免语义不清）
            string currentTierDisplay = currentTier == "-" ? "-" : TierDisplay(currentTier);
            string suggestedTierDisplay = suggestedTier == "-" ? "-" : TierDisplay(suggestedTier);

            // 组机台数：供给池 60/50 拆档后 = 在制档 + 成品档 机台之和；其余 = 组档下机台
            int machineCount = currentCount;
            if (suggestedTier != "-")
            {
                if (inProdTier != null && finishedTier != null)
                {
                    var inProdAlloc = groupAlloc.Where(a => !ProductStatuses.IsFinished(a.ProductStatus)).ToList();
                    var finishedAlloc = groupAlloc.Where(a => ProductStatuses.IsFinished(a.ProductStatus)).ToList();
                    machineCount = CountAtTier(inProdAlloc, inProdTier, scheduleDict, capacityDict, machineConfigDict, nearDays)
                                 + CountAtTier(finishedAlloc, finishedTier, scheduleDict, capacityDict, machineConfigDict, nearDays);
                }
                else
                {
                    machineCount = CountAtTier(groupAlloc, suggestedTier, scheduleDict, capacityDict, machineConfigDict, nearDays);
                }
            }

            result.Add(new ColdRollScheduleSuggestionDto
            {
                MachineType = group.Display,
                MemberProcessTypes = group.Keys,
                MinMachines = minMachines,
                MaxMachines = maxMachines,
                MachineCount = machineCount,
                CurrentTier = currentTierDisplay,
                SuggestedTier = suggestedTierDisplay,
                TierChanged = tierChanged,
                HasUrgentPlus = groupAlloc.Any(a => a.IsUrgent && a.IsNormal && a.AttentionMatchesCurrentCR),
                Status = status,
                Conflicts = conflicts,
                FlowTotalWeight = flowTotalWeight,
                // 本次计划流转量 = 明细行计划量之和（按建议档位命中，与行级「计划在轧量+计划待轧量」口径一致）
                PlannedFlowWeight = items.Sum(i => i.PlannedInProdWeight + i.PlannedInWaitWeight),
                InProcessWeight = inProcessWeight,
                InProdTier = inProdTier,
                FinishedTier = finishedTier,
                Items = items,
            });
        }

        return result;
    }

    // ========== 机台池（「排程-产能均衡」冷轧行按替代关系归并驱动） ==========

    /// <summary>机台组定义（引擎归组运行时内存模型）：Key/Display/Keys[]。组由产能均衡配置冷轧行的替代关系动态建池。</summary>
    internal sealed class MachineGroupDef
    {
        public string Key { get; init; } = "";
        public string Display { get; init; } = "";
        public string[] Keys { get; init; } = Array.Empty<string>();

        /// <summary>组内生产模式判定（OrdinalIgnoreCase：SQL 大小写不敏感，内存比较须忽略大小写）</summary>
        public bool ContainsKey(string? processType)
            => !string.IsNullOrEmpty(processType)
               && Keys.Any(k => string.Equals(k, processType, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 加载机台组定义（按产能均衡配置冷轧行 + 替代关系建池，缓存 60 秒）。
    /// 每个可替代池（如 LG60→LG50、LG30→LG20）为一个组，其余生产模式各自独立成组。
    /// 段落表由 SectionParagraphConfigService 同步维护，此处直读表快照；短 TTL 双保险。
    /// </summary>
    private async Task<List<MachineGroupDef>> LoadMachineGroupsAsync()
    {
        return await _cache.GetOrCreateAsync(MachineGroupCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);

            var rows = await _context.SectionParagraphConfigs
                .AsNoTracking()
                .Where(p => p.CategoryType == ParagraphCategoryTypes.Cold && p.ParagraphKey != null)
                .OrderBy(p => p.DisplayOrder).ThenBy(p => p.Id)
                .ToListAsync();
            if (rows.Count == 0) return new List<MachineGroupDef>();

            // 并查集：被替代方依据 SubstituteByMode 指向替代方，将两者并入同一池
            var byKey = rows.ToDictionary(p => p.ParagraphKey!, StringComparer.OrdinalIgnoreCase);
            var parent = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in rows) parent[p.ParagraphKey!] = p.ParagraphKey!;
            string Find(string x)
            {
                while (!string.Equals(parent[x], x, StringComparison.OrdinalIgnoreCase)) x = parent[x];
                return x;
            }
            void Union(string a, string b)
            {
                var ra = Find(a); var rb = Find(b);
                if (!string.Equals(ra, rb, StringComparison.OrdinalIgnoreCase)) parent[ra] = rb;
            }
            foreach (var p in rows)
            {
                if (!string.IsNullOrEmpty(p.SubstituteByMode) && byKey.ContainsKey(p.SubstituteByMode))
                    Union(p.ParagraphKey!, p.SubstituteByMode);
            }

            var groups = new List<MachineGroupDef>();
            foreach (var g in rows.GroupBy(p => Find(p.ParagraphKey!), StringComparer.OrdinalIgnoreCase))
            {
                var members = g.ToList();
                // 替代方（被他人 SubstituteByMode 指向者）排最前，其余按 DisplayOrder
                var substitutorKey = members
                    .Select(m => m.SubstituteByMode)
                    .FirstOrDefault(k => !string.IsNullOrEmpty(k) && byKey.ContainsKey(k!));
                members = members
                    .OrderByDescending(m => string.Equals(m.ParagraphKey, substitutorKey, StringComparison.OrdinalIgnoreCase))
                    .ThenBy(m => m.DisplayOrder).ThenBy(m => m.Id)
                    .ToList();
                var keys = members.Select(m => m.ParagraphKey!).ToArray();
                groups.Add(new MachineGroupDef
                {
                    Key = keys[0],
                    Display = string.Join("/", members.Select(m => m.ParagraphName)),
                    Keys = keys,
                });
            }
            return groups;
        }) ?? new List<MachineGroupDef>();
    }

    // ========== 私有方法 ==========

    /// <summary>
    /// 排程要求档位是否匹配批次（与批次计划 BatchPlanDto._trigger 档位语义一致，Model B）：
    /// All/Subsequent=该侧全部；CrOnly=优先急(正常流转∧关注==当前冷轧)；Urgent/Partial1=优先急/顺位急(正常流转)；
    /// Partial2=A+/A急(IsUrgent)；Partial3=A+/A急 或 B顺；None/未知=不匹配
    /// </summary>
    private static bool MatchesScheduleType(string? scheduleType, bool isUrgent, bool isNormal, bool attentionMatchesThisCR, string? urgencyLevel)
        => ScheduleTierMatcher.Matches(scheduleType, isUrgent, isNormal, attentionMatchesThisCR, urgencyLevel);

    /// <summary>
    /// 获取轧坯规格：冷轧生产模式的前一个生产模式的制造规格
    /// </summary>
    private static string GetBilletSpec(
        List<ProcessGroup> pgList, ProcessGroup targetPg, string? sourceSpec)
    {
        var prevPg = pgList
            .Where(pg => pg.SequenceNumber < targetPg.SequenceNumber)
            .OrderByDescending(pg => pg.SequenceNumber)
            .FirstOrDefault();
        return prevPg?.ManufacturingSpec ?? sourceSpec ?? "";
    }

    /// <summary>
    /// 从规格中提取外径部分，生成简化显示
    /// </summary>
    private static string GetShortDisplay(string billetSpec, string rollingSpec)
    {
        var outer1 = billetSpec.Split('*', '×').FirstOrDefault()?.Trim() ?? "";
        var outer2 = rollingSpec.Split('*', '×').FirstOrDefault()?.Trim() ?? "";
        return string.IsNullOrEmpty(outer1) || string.IsNullOrEmpty(outer2) ? "" : $"{outer1}-{outer2}";
    }

    /// <summary>产类 Key → 显示文本（成品/在制品/成品+在制）</summary>
    private static string GetProductStatusText(string status) => status switch
    {
        ProductStatuses.Finished => "成品",
        ProductStatuses.InProgress => "在制品",
        _ => "成品+在制",
    };

    /// <summary>
    /// 待轧紧急批次三层拆分累加（三档分类器）：
    /// 优先急 = 正常流转 ∧ 关注==当前冷轧（关注生产模式==当前冷轧行 ProcessType）
    /// 顺位急 = 正常流转 ∧ 关注≠当前冷轧（含非冷轧关注/无关注）
    /// 待料急 = 非正常流转
    /// </summary>
    private static void AccumulateWaitUrgent(ColdRollPlanRowDto row, BatchAllocation item)
    {
        if (!item.IsUrgent) return;

        if (item.IsNormal && item.AttentionMatchesCurrentCR)
            row.WeightWaitNearUrgent += item.Weight;
        else if (item.IsNormal)
            row.WeightWaitNearBackUrgent += item.Weight;
        else
            row.WeightWaitNearOtherUrgent += item.Weight;
    }

    // ========== 排程建议私有方法 ==========

    /// <summary>档位放宽阶梯（窄 → 宽，机台需求单调不减）</summary>
    private static readonly string[] TierLadder = { "CrOnly", "Urgent", "Partial2", "Partial3", "All" };

    /// <summary>供给池生产模式（60/50）：其「产类=在制品」向下游 30/20 供给</summary>
    private static readonly string[] SupplierPoolProcessTypes = { ProcessKeys.ColdRoll60, ProcessKeys.ColdRoll50 };

    /// <summary>目标池生产模式（30/20）：在制品保底的承接方，最小机台数之和为目标值</summary>
    private static readonly string[] TargetPoolProcessTypes = { ProcessKeys.ColdRoll30, ProcessKeys.ColdRoll20 };

    /// <summary>是否供给池（60/50 归属的机台组）</summary>
    private static bool IsSupplierPool(MachineGroupDef group)
        => SupplierPoolProcessTypes.Any(group.ContainsKey);

    /// <summary>查找目标池（30/20 归属的机台组）；不存在返回 null（不启用保底）</summary>
    private static MachineGroupDef? FindTargetPool(List<MachineGroupDef> groups)
        => groups.FirstOrDefault(g => TargetPoolProcessTypes.Any(g.ContainsKey));

    /// <summary>四维 key（ProcessType|BilletSpec|RollingSpec|ProductStatus，OrdinalIgnoreCase）</summary>
    private static string KeyOf(BatchAllocation a)
        => $"{a.ProcessType}|{a.BilletSpec}|{a.RollingSpec}|{a.ProductStatus}";

    private static string KeyOf(string processType, string billetSpec, string rollingSpec, string productStatus)
        => $"{processType}|{billetSpec}|{rollingSpec}|{productStatus}";

    private static string ProcessTypeOf(string key)
        => key.Split('|')[0];

    /// <summary>存储档位规范化：Partial1→Urgent、Subsequent→All</summary>
    private static string NormalizeTier(string? tier) => tier switch
    {
        "Partial1" => "Urgent",
        "Subsequent" => "All",
        _ => tier ?? "None",
    };

    /// <summary>档位宽度（越宽值越大；None/-= -1 无档）</summary>
    private static int TierWidth(string? tier) => NormalizeTier(tier) switch
    {
        "CrOnly" => 0,
        "Urgent" => 1,
        "Partial2" => 2,
        "Partial3" => 3,
        "All" => 4,
        _ => -1,
    };

    /// <summary>档位显示名（存储值→中文）</summary>
    private static string TierDisplay(string? tier) => NormalizeTier(tier) switch
    {
        "CrOnly" => "优先急",
        "Urgent" => "优先急/顺位急",
        "Partial2" => "优先急/顺位急/待料急",
        "Partial3" => "优先急/顺位急/待料急/顺",
        "All" => "全量",
        _ => "-",
    };

    /// <summary>档位往宽走一步（CrOnly→...→All；已是 All 返回 null）</summary>
    private static string? TierStepWide(string? tier)
    {
        int idx = Array.IndexOf(TierLadder, NormalizeTier(tier));
        return idx >= 0 && idx < TierLadder.Length - 1 ? TierLadder[idx + 1] : null;
    }

    /// <summary>档位往窄走一步（All→...→CrOnly；已是 CrOnly 返回 null）</summary>
    private static string? TierStepNarrow(string? tier)
    {
        int idx = Array.IndexOf(TierLadder, NormalizeTier(tier));
        return idx > 0 ? TierLadder[idx - 1] : null;
    }

    /// <summary>
    /// v2 产能平衡：默认「优先急/顺位急/待料急」起步双向调整。
    /// 需求&gt;上限 → 向窄收（优先急/顺位急 → 优先急）；需求&lt;下限 → 向宽放（加顺 → 全量）；区间内保持默认档。
    /// 收窄/放宽均无达标档 → 矛盾标注交人（A 全量不足 / A' 优先急超上限 / 跨区间）。
    /// </summary>
    private static (string tier, string status, List<string> conflicts) ChooseTierBidirectional(
        string groupDisplay,
        List<BatchAllocation> groupAlloc,
        int minTarget,
        int maxMachines,
        IReadOnlyDictionary<string, ScheduleRow> scheduleDict,
        IReadOnlyDictionary<string, decimal?> capacityDict,
        IReadOnlyDictionary<string, ColdRollMachineConfig> machineConfigDict,
        int nearDays)
    {
        var conflicts = new List<string>();
        int cPartial2 = CountAtTier(groupAlloc, "Partial2", scheduleDict, capacityDict, machineConfigDict, nearDays);

        if (cPartial2 > maxMachines)
        {
            // 过度 → 向窄收：Urgent → CrOnly
            foreach (var t in new[] { "Urgent", "CrOnly" })
            {
                int c = CountAtTier(groupAlloc, t, scheduleDict, capacityDict, machineConfigDict, nearDays);
                if (c <= maxMachines)
                {
                    if (c >= minTarget) return (t, "OK", conflicts);
                    conflicts.Add($"冷轧{groupDisplay}：产能平衡无法在最大 {maxMachines} 台内兼顾最小需求 {minTarget} 台（收窄到「{TierDisplay(t)}」后仅 {c} 台），请人工调整产能档案或机台配置");
                    return ("-", "A", conflicts);
                }
            }
            int crOnlyCount = CountAtTier(groupAlloc, "CrOnly", scheduleDict, capacityDict, machineConfigDict, nearDays);
            conflicts.Add($"冷轧{groupDisplay}：优先急锁定已超最大机台数（{crOnlyCount} 台 > 最大 {maxMachines} 台），请人工决策加急/转外协");
            return ("-", "A'", conflicts);
        }

        if (cPartial2 < minTarget)
        {
            // 过少 → 向宽放：Partial3 → All
            foreach (var t in new[] { "Partial3", "All" })
            {
                int c = CountAtTier(groupAlloc, t, scheduleDict, capacityDict, machineConfigDict, nearDays);
                if (c >= minTarget)
                {
                    if (c <= maxMachines) return (t, "OK", conflicts);
                    conflicts.Add($"冷轧{groupDisplay}：产能平衡无法在最大 {maxMachines} 台内满足最小需求 {minTarget} 台（放宽到「{TierDisplay(t)}」后 {c} 台超上限），请人工调整产能档案或机台配置");
                    return ("-", "A", conflicts);
                }
            }
            int allCount = CountAtTier(groupAlloc, "All", scheduleDict, capacityDict, machineConfigDict, nearDays);
            conflicts.Add($"冷轧{groupDisplay}：全量排程仍不足机台需求（需求 {minTarget} 台，全量仅 {allCount} 台），请人工调整产能档案或机台配置");
            return ("-", "A", conflicts);
        }

        // 区间内 → 保持默认原始档
        return ("Partial2", "OK", conflicts);
    }

    /// <summary>
    /// 当前档位：组内有排程行的最宽档（在轧 CompletionType / 待轧 RollType 各自 Normalize 后取宽）；无则 "-"
    /// </summary>
    private static string ComputeCurrentTier(IEnumerable<string> groupKeys, IReadOnlyDictionary<string, ScheduleRow> scheduleDict)
    {
        string current = "-";
        foreach (var key in groupKeys)
        {
            if (!scheduleDict.TryGetValue(key, out var sched)) continue;
            var comp = NormalizeTier(sched.CompletionType);
            var roll = NormalizeTier(sched.RollType);
            if (TierWidth(comp) > TierWidth(current)) current = comp;
            if (TierWidth(roll) > TierWidth(current)) current = roll;
        }
        return current;
    }

    /// <summary>现状机台数：每行按自身现有档位（在轧 CompletionType/待轧 RollType）分侧匹配</summary>
    private static int CountAtCurrentTiers(
        List<BatchAllocation> groupAlloc,
        IReadOnlyDictionary<string, ScheduleRow> scheduleDict,
        IReadOnlyDictionary<string, decimal?> capacityDict,
        IReadOnlyDictionary<string, ColdRollMachineConfig> machineConfigDict,
        int nearDays)
    {
        var matched = groupAlloc.Where(a =>
        {
            if (a.PositionDiff > nearDays) return false;
            if (!scheduleDict.TryGetValue(KeyOf(a), out var sched)) return false;
            var type = a.PositionDiff == 0 ? sched.CompletionType : sched.RollType;
            return MatchesScheduleType(type, a.IsUrgent, a.IsNormal, a.AttentionMatchesCurrentCR, a.UrgencyLevel);
        }).ToList();
        return ComputeMachineCount(matched, scheduleDict, capacityDict, machineConfigDict, nearDays);
    }

    /// <summary>统一档位下机台数：组内 PositionDiff≤nearDays 且已排程按该档位匹配（在轧/待轧同档位，与 GetMachineEstimateCoreAsync 同公式）</summary>
    private static int CountAtTier(
        List<BatchAllocation> groupAlloc,
        string tier,
        IReadOnlyDictionary<string, ScheduleRow> scheduleDict,
        IReadOnlyDictionary<string, decimal?> capacityDict,
        IReadOnlyDictionary<string, ColdRollMachineConfig> machineConfigDict,
        int nearDays)
    {
        var matched = groupAlloc.Where(a =>
            a.PositionDiff <= nearDays
            && scheduleDict.ContainsKey(KeyOf(a))
            && MatchesScheduleType(tier, a.IsUrgent, a.IsNormal, a.AttentionMatchesCurrentCR, a.UrgencyLevel)).ToList();
        return ComputeMachineCount(matched, scheduleDict, capacityDict, machineConfigDict, nearDays);
    }

    /// <summary>
    /// 单机单日量三级兜底：产能档案(>0) → 排程小表 DailyOutput(>0) → 机台数配置 EstimatedDailyOutput（按冷轧类型 ProcessType）(>0)；
    /// 均无有效值返回 null（该规格机台贡献 0）。
    /// </summary>
    private static decimal? PickDailyOutput(
        decimal? capacityOutput,
        decimal? scheduleOutput,
        string? processType,
        IReadOnlyDictionary<string, ColdRollMachineConfig>? machineConfigDict)
    {
        if (capacityOutput.HasValue && capacityOutput.Value > 0) return capacityOutput;
        if (scheduleOutput.HasValue && scheduleOutput.Value > 0) return scheduleOutput;
        if (!string.IsNullOrEmpty(processType)
            && machineConfigDict != null
            && machineConfigDict.TryGetValue(processType, out var cfg)
            && cfg.EstimatedDailyOutput.HasValue && cfg.EstimatedDailyOutput.Value > 0)
            return cfg.EstimatedDailyOutput;
        return null;
    }

    /// <summary>机台需求数：Σ(规格流转量 ÷ 单机单日量) ÷ nearDays，四舍五入（AwayFromZero）；单机单日量为空/≤0 贡献 0</summary>
    private static int ComputeMachineCount(
        List<BatchAllocation> matched,
        IReadOnlyDictionary<string, ScheduleRow> scheduleDict,
        IReadOnlyDictionary<string, decimal?> capacityDict,
        IReadOnlyDictionary<string, ColdRollMachineConfig> machineConfigDict,
        int nearDays)
    {
        decimal machineDays = 0m;
        foreach (var a in matched)
        {
            var key = KeyOf(a);
            capacityDict.TryGetValue(key, out var capOutput);
            decimal? schedOutput = scheduleDict.TryGetValue(key, out var sched) ? sched.DailyOutput : null;
            var dailyOutput = PickDailyOutput(capOutput, schedOutput, a.ProcessType, machineConfigDict);
            if (dailyOutput.HasValue)
                machineDays += a.Weight / (dailyOutput.Value * nearDays);
        }
        return (int)Math.Round(machineDays, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 在制品保底折算供给机台（供给池 60/50 → 目标池 30/20）：
    /// 在制品堆（产类=在制品，调用处已过滤）按档位匹配后，经 ProcessGroups 追踪下一个冷轧/冷拔生产模式，
    /// 若其属于目标池，则用目标池规格单机单日量（产能档案 → 排程小表 → 机台数配置估算单机日产）折算供给机台数；PositionDiff≤6 同窗口。
    /// 无目标池延伸的批次贡献 0。
    /// </summary>
    private static int CountInProdSupplyToTarget(
        List<BatchAllocation> inProdAlloc,
        string tier,
        IReadOnlyDictionary<string, decimal?> capacityDict,
        IReadOnlyDictionary<string, ScheduleRow> scheduleDict,
        IReadOnlyDictionary<string, ColdRollMachineConfig> machineConfigDict,
        MachineGroupDef supplierGroup,
        MachineGroupDef targetGroup,
        int nearDays,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        decimal machineDays = 0m;
        foreach (var a in inProdAlloc)
        {
            if (a.PositionDiff > nearDays) continue;
            if (!MatchesScheduleType(tier, a.IsUrgent, a.IsNormal, a.AttentionMatchesCurrentCR, a.UrgencyLevel)) continue;

            var sourceKey = BatchPlanService.NormalizeProcessKey(a.ProcessType, processAliasMap);
            if (!supplierGroup.ContainsKey(sourceKey)) continue;

            var pgs = a.ProcessGroups.OrderBy(pg => pg.SequenceNumber).ToList();
            if (pgs.Count == 0) continue;
            int idx = -1;
            for (int i = 0; i < pgs.Count; i++)
            {
                var k = BatchPlanService.NormalizeProcessKey(pgs[i].ProcessName, processAliasMap);
                if (string.Equals(k, sourceKey, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
            }
            if (idx < 0) continue;

            ProcessGroupTrace? next = null;
            for (int i = idx + 1; i < pgs.Count; i++)
            {
                var k = BatchPlanService.NormalizeProcessKey(pgs[i].ProcessName, processAliasMap);
                if (ProcessKeys.IsColdRollOrColdDraw(k)) { next = pgs[i]; break; }
            }
            if (next == null) continue;

            var nextKey = BatchPlanService.NormalizeProcessKey(next.ProcessName, processAliasMap);
            if (!targetGroup.ContainsKey(nextKey)) continue;

            var key = KeyOf(nextKey, a.RollingSpec, next.ManufacturingSpec ?? "", next.ProductStatus);

            capacityDict.TryGetValue(key, out var capOutput);
            decimal? schedOutput = scheduleDict.TryGetValue(key, out var sched) ? sched.DailyOutput : null;
            var daily = PickDailyOutput(capOutput, schedOutput, nextKey, machineConfigDict);

            if (daily.HasValue)
                machineDays += a.Weight / (daily.Value * nearDays);
        }
        return (int)Math.Round(machineDays, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 四维行级建议（v2）：itemTier = 决策对象档位（三辊/冷拔=Partial2；2030=组档；5060=在制/成品档；null=矛盾仅优先急锁定）。
    /// 自动分配不考虑人工已设档位；优先急锁定（有优先急批次 → 恒 ≥ CrOnly，天然满足）标记"锁定"；有批次无排程行 → 新增行。
    /// </summary>
    private static ColdRollScheduleSuggestionItemDto BuildSuggestionItem(
        string key,
        IReadOnlyDictionary<string, ScheduleRow> scheduleDict,
        List<BatchAllocation> allocations,
        string? itemTier,
        int nearDays)
    {
        var parts = key.Split('|');
        var processType = parts[0];
        var billetSpec = parts[1];
        var rollingSpec = parts[2];
        var productStatus = parts[3];

        var existing = scheduleDict.GetValueOrDefault(key);

        // 行内批次（四维匹配，OrdinalIgnoreCase）
        var rowAlloc = allocations.Where(a =>
            string.Equals(a.ProcessType, processType, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.BilletSpec, billetSpec, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.RollingSpec, rollingSpec, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.ProductStatus, productStatus, StringComparison.OrdinalIgnoreCase)).ToList();
        var inProd = rowAlloc.Where(a => a.PositionDiff == 0).ToList();
        var inWait = rowAlloc.Where(a => a.PositionDiff >= 1 && a.PositionDiff <= nearDays).ToList();
        bool hasUrgentPlus = rowAlloc.Any(a => a.IsUrgent && a.IsNormal && a.AttentionMatchesCurrentCR);

        var item = new ColdRollScheduleSuggestionItemDto
        {
            ProcessType = processType,
            BilletSpec = billetSpec,
            RollingSpec = rollingSpec,
            ProductStatus = productStatus,
            ShortDisplay = GetShortDisplay(billetSpec, rollingSpec),
            MergeDisplay = existing?.MergeDisplay ?? $"{billetSpec}×{rollingSpec}-{GetProductStatusText(productStatus)}",
            HasUrgentPlus = hasUrgentPlus,
            InProdExists = inProd.Count > 0,
            InWaitExists = inWait.Count > 0,
            DailyOutput = existing?.DailyOutput,
            MachineNo = existing?.MachineNo,
            Remark = existing?.Remark,
        };

        // v2 档位建议：itemTier = 决策对象档位（三辊/冷拔=Partial2；2030=组档；5060=在制/成品档；null=矛盾仅优先急锁定）
        string suggestedCompletion;
        string suggestedRoll;
        string currentCompletion = existing?.CompletionType ?? "None";
        string currentRoll = existing?.RollType ?? "None";
        if (itemTier == null)
        {
            // 无组建议（矛盾/无批次维度）：仅优先急锁定硬约束，其余保持现状
            if (hasUrgentPlus)
            {
                suggestedCompletion = NormalizeTier(currentCompletion) == "None" ? "CrOnly" : currentCompletion;
                suggestedRoll = NormalizeTier(currentRoll) == "None" ? "CrOnly" : currentRoll;
                item.RowStatus = "锁定";
            }
            else
            {
                suggestedCompletion = currentCompletion;
                suggestedRoll = currentRoll;
            }
        }
        else
        {
            // 决策对象档位直接作为建议（自动分配不考虑人工已设档位）；优先急行天然满足 ≥ CrOnly，标记锁定
            suggestedCompletion = itemTier;
            suggestedRoll = itemTier;
            if (hasUrgentPlus) item.RowStatus = "锁定";
        }

        item.SuggestedCompletionType = suggestedCompletion;
        item.SuggestedRollType = suggestedRoll;

        // 新增行标注：无排程行但有批次 → 新增（优先急锁定行保留「锁定」）
        if (existing == null && item.RowStatus != "锁定") item.RowStatus = "新增";

        // 计划在轧/待轧量 = 该侧批次中命中「建议档位」的重量（本次计划流转分侧展开，与建议引擎「计划流转量」同口径）
        item.PlannedInProdWeight = inProd
            .Where(a => MatchesScheduleType(suggestedCompletion, a.IsUrgent, a.IsNormal, a.AttentionMatchesCurrentCR, a.UrgencyLevel))
            .Sum(a => a.Weight);
        item.PlannedInWaitWeight = inWait
            .Where(a => MatchesScheduleType(suggestedRoll, a.IsUrgent, a.IsNormal, a.AttentionMatchesCurrentCR, a.UrgencyLevel))
            .Sum(a => a.Weight);

        // 实际流转档（一键采用写入排程设置的最终值）：锁定行强制两侧按建议填入（均非空）；
        // 其余按「对应侧计划量>0 才设档」——计划量=0 侧留空（该规格不在本次流转计划，不写入档位）
        if (item.RowStatus == "锁定")
        {
            item.ActualCompletionTier = suggestedCompletion;
            item.ActualRollTier = suggestedRoll;
        }
        else
        {
            item.ActualCompletionTier = item.PlannedInProdWeight > 0 ? suggestedCompletion : "";
            item.ActualRollTier = item.PlannedInWaitWeight > 0 ? suggestedRoll : "";
        }

        return item;
    }

    /// <summary>排程设置行快照（建议引擎用）</summary>
    /// <summary>
    /// 打印冷轧排程列表（打印选中：前端按当前可见列组装 Items，直接返回 PDF 文件）
    /// </summary>
    public Task<byte[]> PrintColdRollPlanListAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        return Task.FromResult(TablePrintHelper.GeneratePdf(
            string.IsNullOrWhiteSpace(title) ? "冷轧排程" : title,
            items,
            columns ?? [],
            autoWidth: true,
            alignCenter: true,
            headerMaxLines: 0));
    }

    private class ScheduleRow
    {
        public string? CompletionType { get; set; }
        public string? RollType { get; set; }
        public decimal? DailyOutput { get; set; }
        public string? MachineNo { get; set; }
        public string? MergeDisplay { get; set; }
        public string? Remark { get; set; }
    }

    /// <summary>
    /// 批次分配中间结构（分组前）
    /// </summary>
    private class BatchAllocation
    {
        public string WorkOrderNo { get; set; } = "";
        public string ProcessType { get; set; } = "";
        public string BilletSpec { get; set; } = "";
        public string RollingSpec { get; set; } = "";
        public bool IsUrgent { get; set; }          // (A+急/A急)
        public string? UrgencyLevel { get; set; }   // 批次紧急性（B顺判定用）
        public bool IsNormal { get; set; }          // ProductionFlowProperty==正常
        public bool AttentionMatchesCurrentCR { get; set; } // 关注生产模式==当前冷轧行 ProcessType
        public string ShortDisplay { get; set; } = ""; // 外径跨度
        public int PositionDiff { get; set; }
        /// <summary>该分配对应的生产模式是否为批次当前所在生产模式（区分「本组批次」与下游延伸组，flowDemand 部分一 2030 本组判定用）</summary>
        public bool IsCurrentGroup { get; set; }
        public decimal Weight { get; set; }
        /// <summary>该冷轧拔行的产类英文 Key（荒管/在制/成品，由 ProductStatusHelper 按生产模式结构计算；排机估算在制/成品拆分用）</summary>
        public string ProductStatus { get; set; } = ProductStatuses.InProgress;
        /// <summary>在产设备的设备名（仅 PositionDiff==0 时有值）</summary>
        public string? MachineNo { get; set; }
        /// <summary>批次全生产模式追踪（排程建议方式B流转折算用，仅建议引擎读取）</summary>
        public List<ProcessGroupTrace> ProcessGroups { get; set; } = new();
    }

    /// <summary>
    /// 生产模式追踪快照（仅排程建议方式B流转折算用：5060 在制批次向下游延伸 2030 规格）
    /// </summary>
    private class ProcessGroupTrace
    {
        public string ProcessName { get; set; } = "";
        public string? ManufacturingSpec { get; set; }
        public int SequenceNumber { get; set; }
        /// <summary>该生产模式下的产类英文 Key（由 ProductStatusHelper 按生产模式结构计算；折算目标池规格产能用）</summary>
        public string ProductStatus { get; set; } = ProductStatuses.InProgress;
    }
}
