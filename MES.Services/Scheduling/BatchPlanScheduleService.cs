using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Scheduling;
using MES.Core.Exceptions;
using MES.Core.Interfaces.Scheduling;
using MES.Data;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Scheduling;
using MES.Services.Extensions;

namespace MES.Services.Scheduling;

/// <summary>
/// 批次计划薄表服务 — 单条保存 + 批量计划安排（全量计划 / 进度调整保留计划）
/// </summary>
public class BatchPlanScheduleService : IBatchPlanScheduleService
{
    private readonly AppDbContext _context;
    private readonly IProcessDefinitionService _processDefService;

    public BatchPlanScheduleService(AppDbContext context, IProcessDefinitionService processDefService)
    {
        _context = context;
        _processDefService = processDefService;
    }

    /// <summary>
    /// 规则(1′) 重点生产模式的关注白名单（6 个 ProcessKey）：
    /// 荒抛检(RoughTubeProcessing) / 在制检(InProcessRepair) / 成检(AdditionalFinalInspection) / 弯管 / 打波 / 打翅。
    /// 重点生产批次且关注生产模式归一命中该白名单 → 按「工单计划」口径直接流转（等级=1 优先急、抢单=是）。
    /// </summary>
    private static readonly HashSet<string> PriorityAttentionProcessKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ProcessKeys.RoughTubeProcessing,
        ProcessKeys.InProcessRepair,
        ProcessKeys.AdditionalFinalInspection,
        ProcessKeys.PipeBending,
        ProcessKeys.PipeCorrugating,
        ProcessKeys.PipeFinning,
    };

    /// <summary>关注生产模式归一（配置表别名 → ProcessKey）后是否命中重点白名单（6 个）。</summary>
    internal static bool IsPriorityAttentionProcess(string? attentionProcess, IReadOnlyDictionary<string, string>? processAliasMap)
        => !string.IsNullOrWhiteSpace(attentionProcess)
           && PriorityAttentionProcessKeys.Contains(BatchPlanService.NormalizeProcessKey(attentionProcess, processAliasMap));

    /// <summary>按关注生产模式取配置表主工段（MainSection，工段 Key）；未配置返回 null。</summary>
    private static string? ResolveMainSection(
        string? attentionProcess,
        IReadOnlyDictionary<string, string>? mainSectionMap,
        IReadOnlyDictionary<string, string>? processAliasMap)
    {
        if (string.IsNullOrWhiteSpace(attentionProcess) || mainSectionMap == null) return null;
        if (mainSectionMap.TryGetValue(attentionProcess, out var section) && !string.IsNullOrWhiteSpace(section))
            return section;
        var attentionKey = BatchPlanService.NormalizeProcessKey(attentionProcess, processAliasMap);
        if (mainSectionMap.TryGetValue(attentionKey, out section) && !string.IsNullOrWhiteSpace(section))
            return section;
        foreach (var kvp in mainSectionMap)
        {
            if (!string.IsNullOrWhiteSpace(kvp.Value)
                && string.Equals(
                    BatchPlanService.NormalizeProcessKey(kvp.Key, processAliasMap),
                    attentionKey,
                    StringComparison.OrdinalIgnoreCase))
                return kvp.Value;
        }
        return null;
    }

    /// <summary>按关注生产模式在批次生产模式列表中定位目标行（原文匹配优先，否则归一 ProcessKey 匹配）。</summary>
    private static ProcessGroup? ResolveAttentionTargetPg(
        List<ProcessGroup>? pgs,
        string? attentionProcess,
        IReadOnlyDictionary<string, string>? processAliasMap)
    {
        if (pgs == null || pgs.Count == 0 || string.IsNullOrWhiteSpace(attentionProcess)) return null;
        var attentionKey = BatchPlanService.NormalizeProcessKey(attentionProcess, processAliasMap);
        return pgs.FirstOrDefault(pg => string.Equals(pg.ProcessName, attentionProcess, StringComparison.OrdinalIgnoreCase))
            ?? pgs.FirstOrDefault(pg => string.Equals(
                BatchPlanService.NormalizeProcessKey(pg.ProcessName, processAliasMap),
                attentionKey,
                StringComparison.OrdinalIgnoreCase));
    }

    public async Task<List<BatchPlanScheduleDto>> GetAllAsync()
    {
        return await _context.BatchPlanSchedules
            .AsNoTracking()
            .OrderBy(b => b.Id)
            .Select(b => ToDto(b))
            .ToListAsync();
    }

    public async Task<bool> SaveAsync(BatchPlanScheduleDto dto)
    {
        var existing = await _context.BatchPlanSchedules
            .FirstOrDefaultAsync(b => b.BatchId == dto.BatchId);

        // 自动计划上下文：供目标组合校验/派生重算 + 手工标记比对
        var autoContext = await LoadAutoContextAsync(dto.BatchId);

        if (existing != null)
        {
            // 只持久化手工编辑字段。流转字段（IsFlow/FlowLevel/工段/目标序等）由计划安排 PlanAllAsync 生成维护，
            // 此处不写——前端传入的流转字段是读模型展示值，若写入会破坏自动维护的流转字段。
            existing.IsPaused = dto.IsPaused;
            existing.IsGrabOrder = dto.IsGrabOrder;
            existing.PlanRemark = dto.PlanRemark;

            // 目标组（目标道次/目标工段/完工目标）：读取侧不再有「暂停读时覆盖」，暂停批次照常展示真实目标；
            // 目标组未变化时跳过（避免仅改暂停/抢单/备注时对既有自动目标做组合校验或重算），变化则应用手工目标并连带重算派生字段。
            if (!IsSameTarget(existing, dto))
                ApplyManualTarget(existing, dto, autoContext);

            existing.IsManualAdjusted = ComputeIsManualAdjusted(existing, autoContext.Auto);
        }
        else
        {
            var entity = new BatchPlanSchedule
            {
                BatchId = dto.BatchId,
                IsPaused = dto.IsPaused,
                IsFlow = dto.IsFlow,
                FlowLevel = dto.FlowLevel,
                FlowSection = dto.FlowSection,
                FlowCRType = dto.FlowCRType,
                PlanOuterDiameterSpan = dto.PlanOuterDiameterSpan,
                FlowExecSpec = dto.FlowExecSpec,
                TargetSequence = dto.TargetSequence,
                ExecutionSequence = dto.ExecutionSequence,
                CompletionGoal = dto.CompletionGoal,
                IsGrabOrder = dto.IsGrabOrder,
                PlanRemark = dto.PlanRemark,
            };

            ApplyManualTarget(entity, dto, autoContext);

            entity.IsManualAdjusted = ComputeIsManualAdjusted(entity, autoContext.Auto);
            _context.BatchPlanSchedules.Add(entity);
        }

        await _context.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// 实时排程档位 → 薄表等级（V5.28 五档映射）：
    /// 优先急→1 优先急 / 顺位急→2 顺位急 / 待料急→3 待料急 / 顺·带→4 一般 / 略→5 略
    /// </summary>
    private static int MapScheduleTierToPlanLevel(int tier) => tier switch
    {
        1 => 1, // 优先急
        2 => 2, // 顺位急
        3 => 3, // 待料急
        4 => 4, // 顺 → 一般
        5 => 4, // 带 → 一般
        _ => 5, // 略
    };

    /// <summary>全量计划：重置覆盖（不看手工标记，目标组/流转/等级/目标序/执行序/备注/抢单/暂停全部按三规则默认重置〔暂停=工单暂停；抢单=等级=优先急〕，清手工标记）</summary>
    public Task<bool> PlanAllAsync(string? sectionTab)
        => PlanCoreAsync(sectionTab, keepManualAdjustments: false);

    /// <summary>进度调整保留计划：手工调整行的目标组+备注+抢单+暂停保留（目标序/执行规格/外径跨度按目标组重算保持自洽），
    /// 自动行照常按三规则刷新（含备注重置、抢单/暂停按自动默认重置）；流转/等级/执行序全量按三规则刷新</summary>
    public Task<bool> PlanKeepAdjustmentAsync(string? sectionTab)
        => PlanCoreAsync(sectionTab, keepManualAdjustments: true);

    /// <summary>单批重算（自动行刷新 + G11 薄表快照同步；手工行保留语义同「进度调整保留计划」）</summary>
    public Task<bool> RefreshBatchAsync(int batchId)
        => RefreshBatchesAsync(new[] { batchId });

    /// <summary>批量重算指定批次（批次/报工/委外/需求调整等写路径调用）；已删除/已完成/无法定位的批次同步清理两表孤儿行。</summary>
    public async Task<bool> RefreshBatchesAsync(IReadOnlyCollection<int> batchIds)
    {
        if (batchIds == null || batchIds.Count == 0) return false;
        var ids = batchIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0) return false;
        var changed = false;
        foreach (var chunk in ids.Chunk(1000))
        {
            if (await PlanCoreAsync(null, keepManualAdjustments: true, filterBatchIds: chunk))
                changed = true;
        }
        return changed;
    }

    /// <summary>按工单号批量重算（工单排程/需求调整/工单执行读模型刷新后调用，仅取活跃批次）。</summary>
    public async Task<bool> RefreshByWorkOrderNosAsync(IEnumerable<string> workOrderNos)
    {
        var nos = workOrderNos?
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? new List<string>();
        if (nos.Count == 0) return false;
        var ids = new List<int>();
        foreach (var chunk in nos.Chunk(1000))
        {
            var chunkIds = await _context.ProductionBatches.AsNoTracking()
                .Where(b => b.WorkOrderNo != null && chunk.Contains(b.WorkOrderNo) && b.Status != BatchStatus.Completed)
                .Select(b => b.Id)
                .ToListAsync();
            ids.AddRange(chunkIds);
        }
        return await RefreshBatchesAsync(ids);
    }

    /// <summary>全量活跃批次重算（冷轧排程小表保存后调用）。</summary>
    public Task<bool> RefreshAllActiveAsync()
        => PlanCoreAsync(null, keepManualAdjustments: true, filterBatchIds: null);

    private async Task<bool> PlanCoreAsync(string? sectionTab, bool keepManualAdjustments, IReadOnlyCollection<int>? filterBatchIds = null)
    {
        // 中文 Tab 名归一为 Key（生产模式/工段），表检固定档（荒管检/在制检/成品检）保持中文
        // 与 BatchPlanService 列表共用同一归一方法，避免「在制检」被 ProcessKeys 归一成 InProcessRepair 等漂移
        sectionTab = BatchPlanService.NormalizeSectionTab(sectionTab);

        var crKeys = await _processDefService.GetColdRollOrDrawKeysAsync();
        var mainSectionMap = await _processDefService.GetMainSectionMapAsync();
        var processAliasMap = await _processDefService.GetProcessKeyAliasMapAsync();
        // 冷轧/冷拔 Tab：SQL 粗过滤按「别名集合」匹配（CurrentGroupName 混存英文 Key 与显示名，如 ColdRoll50 / LG50）
        var tabAliases = string.IsNullOrEmpty(sectionTab)
            ? new List<string>()
            : new List<string> { sectionTab };
        if (!string.IsNullOrEmpty(sectionTab))
        {
            foreach (var kvp in processAliasMap)
            {
                if (string.Equals(kvp.Value, sectionTab, StringComparison.OrdinalIgnoreCase))
                    tabAliases.Add(kvp.Key);
            }
            tabAliases = tabAliases.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        // 1. 查询活跃批次（与列表同口径：只要不是"已完成"即计入，含成检 InFinalInspection 批次；工单暂停批次不隐藏，照常参与计划）
        var batchQuery = _context.ProductionBatches.AsNoTracking()
            .Where(b => b.Status != BatchStatus.Completed);
        // 写路径单批/批量刷新：只处理指定批次（已删除/已完成批次不命中 → 末尾按孤儿清理）
        if (filterBatchIds != null)
        {
            var requestedIds = filterBatchIds.Distinct().ToList();
            batchQuery = batchQuery.Where(b => requestedIds.Contains(b.Id));
        }

        // 孤儿清理：
        // 1) 指定刷新（写路径）：未命中活跃集（已删除/已完成/不匹配当前筛选）→ 删除其两表薄表行
        // 2) 全量路径（filterBatchIds == null）：清理两表中批次已 Completed 或已删除的遗留行（活跃批次不清理，避免工段筛选误删）
        var processedBatchIds = new HashSet<int>();
        async Task CleanupOrphansAsync()
        {
            List<int> orphanIds;
            if (filterBatchIds == null)
            {
                var orphanScheduleIds = await _context.BatchPlanSchedules.AsNoTracking()
                    .Where(x => !_context.ProductionBatches.Any(b => b.Id == x.BatchId && b.Status != BatchStatus.Completed))
                    .Select(x => x.BatchId)
                    .ToListAsync();
                var orphanColdIds = await _context.BatchColdRollPlans.AsNoTracking()
                    .Where(x => !_context.ProductionBatches.Any(b => b.Id == x.BatchId && b.Status != BatchStatus.Completed))
                    .Select(x => x.BatchId)
                    .ToListAsync();
                orphanIds = orphanScheduleIds.Union(orphanColdIds).ToList();
            }
            else
            {
                orphanIds = filterBatchIds.Distinct().Where(id => !processedBatchIds.Contains(id)).ToList();
            }
            if (orphanIds.Count == 0) return;
            var orphanSchedules = await _context.BatchPlanSchedules.Where(x => orphanIds.Contains(x.BatchId)).ToListAsync();
            if (orphanSchedules.Count > 0) _context.BatchPlanSchedules.RemoveRange(orphanSchedules);
            var orphanColds = await _context.BatchColdRollPlans.Where(x => orphanIds.Contains(x.BatchId)).ToListAsync();
            if (orphanColds.Count > 0) _context.BatchColdRollPlans.RemoveRange(orphanColds);
            await _context.SaveChangesAsync();
        }

        var summaryQuery = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();
        var planQuery = _context.Set<WorkOrderPlan>().AsNoTracking();

        var joined = from b in batchQuery
                     join s in summaryQuery on b.WorkOrderNo equals s.WorkOrderNo into sj
                     from s in sj.DefaultIfEmpty()
                     join plan in planQuery on s.WorkOrderId equals plan.WorkOrderId into planj
                     from plan in planj.DefaultIfEmpty()
                     select new { b, s, plan };

        // 2. 工段筛选（与 BatchPlanService.GetPagedAsync 完全同口径，避免「列表能看到但计划安排漏掉」）
        if (!string.IsNullOrEmpty(sectionTab))
        {
            if (crKeys.Contains(sectionTab))
            {
                // 冷轧/冷拔类：在产 = 当前模式=Tab 且当前工段为冷轧/冷拔；待产 = 下一工段为冷轧/冷拔（内存再按所属模式精过滤）
                joined = joined.Where(x =>
                    (x.b.CurrentSectionCompleted == false &&
                     x.b.CurrentGroupName != null && tabAliases.Contains(x.b.CurrentGroupName) &&
                     (x.b.CurrentSectionName == SectionKeys.ColdRolling || x.b.CurrentSectionName == SectionKeys.ColdDraw)) ||
                    (x.b.CurrentSectionCompleted != false &&
                     (x.b.NextSectionName == SectionKeys.ColdRolling || x.b.NextSectionName == SectionKeys.ColdDraw)));
            }
            else if (sectionTab == BatchPlanSectionTabs.RoughTubeInspection
                     || sectionTab == BatchPlanSectionTabs.InProcessInspection
                     || sectionTab == BatchPlanSectionTabs.FinishedInspection)
            {
                // 表检固定档（荒管/在制/成品）：只认「表检」工段，产类精过滤在加载生产模式后内存判定
                joined = joined.Where(x =>
                    (x.b.CurrentSectionCompleted == false && x.b.CurrentSectionName == SectionKeys.Inspection) ||
                    (x.b.CurrentSectionCompleted != false && x.b.NextSectionName == SectionKeys.Inspection));
            }
            else
            {
                // 其它：待在产执行工段=Tab名（精确匹配英文 Key / 兼容存量中文，避免「定尺」→「CutToLength」子串误匹配「EndCutting」）
                var tabKey = sectionTab;
                var tabCn = SectionKeys.ToChinese(sectionTab);
                joined = joined.Where(x =>
                    (x.b.CurrentSectionCompleted == false &&
                     x.b.CurrentSectionName != null &&
                     (x.b.CurrentSectionName == tabKey || x.b.CurrentSectionName == tabCn)) ||
                    (x.b.CurrentSectionCompleted != false &&
                     x.b.NextSectionName != null &&
                     (x.b.NextSectionName == tabKey || x.b.NextSectionName == tabCn)));
            }
        }

        var batchData = await joined.Select(x => new
        {
            x.b.Id,
            x.b.CurrentSectionCompleted,
            x.b.CurrentGroupName,
            x.b.NextProcess,
            x.b.CurrentSectionName,
            x.b.NextSectionName,
            x.b.ManufacturingItem,
            x.b.CurrentSpec,
            x.b.CorrespondingSpec,
            x.b.CurrentEquipmentName,
            x.b.CurrentOutsource,
            UrgencyLevel = x.plan != null && x.plan.UrgencyLevel != null ? x.plan.UrgencyLevel : (x.s != null ? x.s.UrgencyLevel : null),
            // G4（COALESCE：工单计划薄表优先，无覆盖则回退系统值；summary 关注状态 5 档映射到排程 4 档：0/1→0 完成、2→1 原料锁定、3→2 生产执行、4→3 成品检验）
            ScheduleStage = x.plan != null && x.plan.ScheduleStage != null
                ? x.plan.ScheduleStage.Value
                : (x.s != null
                    ? (x.s.ScheduleStage == 0 || x.s.ScheduleStage == 1 ? 0
                        : x.s.ScheduleStage == 2 ? 1
                        : x.s.ScheduleStage == 3 ? 2
                        : x.s.ScheduleStage == 4 ? 3
                        : x.s.ScheduleStage)
                    : 0),
            AttentionProcess = x.plan != null && x.plan.ProductionAttentionProcess != null ? x.plan.ProductionAttentionProcess : (x.s != null ? x.s.ProductionAttentionProcess : null),
            ProductionFlowProperty = x.plan != null && x.plan.ProductionFlowProperty != null ? x.plan.ProductionFlowProperty : (x.s != null ? x.s.ProductionFlowProperty : null),
            IsUrging = x.s != null && x.s.IsUrging,
            IsBatchDelivery = x.s != null && x.s.IsBatchDelivery,
            IsPaused = x.s != null && x.s.IsPaused,
            x.b.PlantGrade,
            x.b.Specification,
            x.b.MinLength,
            x.b.MaxLength,
            x.b.CurrentValidWeight,
        }).ToListAsync();

        if (batchData.Count == 0)
        {
            await CleanupOrphansAsync();
            return false;
        }

        // 3. 加载 ProcessGroups
        var batchIds = batchData.Select(x => x.Id).ToList();
        var allPgs = await _context.Set<ProcessGroup>()
            .AsNoTracking()
            .Where(pg => batchIds.Contains(pg.ProductionBatchId))
            .OrderBy(pg => pg.ProductionBatchId)
            .ThenBy(pg => pg.SequenceNumber)
            .ToListAsync();
        var pgLookup = allPgs.GroupBy(pg => pg.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // 表检固定档（荒管/在制/成品）按产类、冷轧拔类按「待产工段所属生产模式」——均需批次全部生产模式内存精过滤；
        // 与 BatchPlanService.GetPagedAsync 完全同口径（替代旧版用 NextProcess 判产类的漂移写法）。
        var isInspectionTab = sectionTab == BatchPlanSectionTabs.RoughTubeInspection
            || sectionTab == BatchPlanSectionTabs.InProcessInspection
            || sectionTab == BatchPlanSectionTabs.FinishedInspection;
        var isColdTab = !string.IsNullOrEmpty(sectionTab) && crKeys.Contains(sectionTab);
        if (isInspectionTab || isColdTab)
        {
            var expectedStatus = sectionTab == BatchPlanSectionTabs.RoughTubeInspection ? ProductStatuses.RoughTube
                : sectionTab == BatchPlanSectionTabs.FinishedInspection ? ProductStatuses.Finished
                : ProductStatuses.InProgress;
            batchData = batchData.Where(b =>
            {
                if (!pgLookup.TryGetValue(b.Id, out var pgs) || pgs.Count == 0) return false;

                if (isInspectionTab)
                {
                    var pendingProcess = b.CurrentSectionCompleted == false
                        ? b.CurrentGroupName
                        : BatchPlanService.ResolveOwningModeOfNextSection(pgs, b.CurrentGroupName, b.CurrentSectionName, b.NextSectionName, processAliasMap);
                    return BatchPlanService.ComputePendingProductStatus(
                        pendingProcess, b.ManufacturingItem, pgs, b.Specification, processAliasMap) == expectedStatus;
                }

                // 冷轧/冷拔：在产已在 SQL 命中当前模式；待产按下一工段所属模式精确归属
                if (b.CurrentSectionCompleted == false) return true;
                var owningMode = BatchPlanService.ResolveOwningModeOfNextSection(pgs, b.CurrentGroupName, b.CurrentSectionName, b.NextSectionName, processAliasMap);
                return owningMode != null && ProcessKeyEquals(owningMode, sectionTab, processAliasMap);
            }).ToList();
            if (batchData.Count == 0)
            {
                await CleanupOrphansAsync();
                return false;
            }
        }

        // 防御去重：WorkOrderExecutionSummary.WorkOrderNo 只是普通索引（唯一的是 WorkOrderId），
        // 理论上同工单号多行会让 joined 出现重复批次；薄表 UK_BPS_BatchId 唯一，重复 Add 会撞唯一索引。
        // 按 BatchId 保留首条，确保每个批次只处理一次。
        if (batchData.Count > 1)
            batchData = batchData.GroupBy(x => x.Id).Select(g => g.First()).ToList();

        // 4. 加载冷轧排程小表
        var scheduleAll = await _context.ColdRollSpecSchedules
            .AsNoTracking()
            .ToListAsync();
        var scheduleLookup = scheduleAll.ToDictionary(
            s => $"{s.ProcessType}|{s.BilletSpec}|{s.RollingSpec}|{s.ProductStatus}",
            StringComparer.OrdinalIgnoreCase);

        // 5. 加载已有计划记录（G13「生产计划」薄表 + G11「关联冷轧排程」薄表快照）
        var existingPlans = await _context.BatchPlanSchedules
            .Where(bp => batchIds.Contains(bp.BatchId))
            .ToListAsync();
        var existingLookup = existingPlans.ToDictionary(bp => bp.BatchId);
        var existingColdPlans = await _context.BatchColdRollPlans
            .Where(cp => batchIds.Contains(cp.BatchId))
            .ToListAsync();
        var existingColdLookup = existingColdPlans.ToDictionary(cp => cp.BatchId);

        // 6. 计算并 Upsert（G13 规则1′ 重点生产模式工单计划优先 → 规则2′ 关联冷轧排程口径 → 降级；
        //    G11 薄表快照同批 upsert，固化实时计算口径）
        foreach (var b in batchData)
        {
            // 构造 G11 计算属性辅助对象（ComputeColdRollDimensions 内部推导 IsFlow/ScheduleTier/TargetSequence
            // 并反套 TargetProcessType/TargetSection/TargetExecSpec；FlowTarget/FlowCRType 为内部推导输入）
            var dto = new BatchPlanDto
            {
                BatchId = b.Id,
                CurrentSectionCompleted = b.CurrentSectionCompleted,
                CurrentGroupName = b.CurrentGroupName,
                CurrentSectionName = b.CurrentSectionName,
                CurrentSpec = b.CurrentSpec,
                CorrespondingSpec = b.CorrespondingSpec,
                // 产类推导（待轧匹配键 ProductStatus）必须与 G11 实时口径一致：成品判定依赖制造规格==批次规格 + 制造物品
                ManufacturingItem = b.ManufacturingItem,
                Specification = b.Specification,
                CurrentEquipmentName = b.CurrentEquipmentName,
                CurrentOutsource = b.CurrentOutsource,
                NextProcess = b.NextProcess,
                NextSectionName = b.NextSectionName,
                UrgencyLevel = b.UrgencyLevel,
                ProductionFlowProperty = b.ProductionFlowProperty,
                AttentionProcess = b.AttentionProcess,
                IsUrging = b.IsUrging,
                IsPaused = b.IsPaused,
            };

            // 判定字段（未产/无生产模式批次也纳入，执行序由当前生产模式推导）
            List<ProcessGroup>? pgs = null;
            if (pgLookup.TryGetValue(b.Id, out var pgList) && pgList.Count > 0)
                pgs = pgList;

            ComputeAutoFields(dto, pgs, scheduleLookup, crKeys, mainSectionMap, processAliasMap);
            var auto = AutoPlanFields.From(dto, pgs, mainSectionMap, processAliasMap);

            // G11「关联冷轧排程」薄表快照（与 G13 自动行同批 upsert，手工行也刷新；无手工编辑）
            var coldTier = dto.IsFlow ? dto.ScheduleTier : 6;
            if (existingColdLookup.TryGetValue(b.Id, out var existingCold))
            {
                existingCold.IsFlow = dto.IsFlow;
                existingCold.ScheduleTier = coldTier;
                existingCold.TargetProcessType = dto.TargetProcessType;
                existingCold.TargetSection = dto.TargetSection;
                existingCold.TargetExecSpec = dto.TargetExecSpec;
                existingCold.TargetSequence = dto.TargetSequence;
                existingCold.CompletionGoal = dto.CompletionGoal;
                existingCold.OuterDiameterSpan = dto.OuterDiameterSpan;
            }
            else
            {
                _context.BatchColdRollPlans.Add(new BatchColdRollPlan
                {
                    BatchId = b.Id,
                    IsFlow = dto.IsFlow,
                    ScheduleTier = coldTier,
                    TargetProcessType = dto.TargetProcessType,
                    TargetSection = dto.TargetSection,
                    TargetExecSpec = dto.TargetExecSpec,
                    TargetSequence = dto.TargetSequence,
                    CompletionGoal = dto.CompletionGoal,
                    OuterDiameterSpan = dto.OuterDiameterSpan,
                });
            }
            processedBatchIds.Add(b.Id);

            if (existingLookup.TryGetValue(b.Id, out var existing))
            {
                if (keepManualAdjustments && existing.IsManualAdjusted)
                {
                    // 进度调整保留计划 · 手工调整行：保留手工目标组 + 手工备注（备注不计入手工判定，但保留计划不重置它），
                    // 目标序/执行规格/外径跨度按保留的目标组重算保持自洽（组合无法解析则保留原快照）；
                    // 流转/等级/执行序仍按三规则刷新；手工标记保持 true；暂停/抢单不动（手工暂停/抢单保留）。
                    existing.IsFlow = auto.IsFlow;
                    existing.FlowLevel = auto.FlowLevel;
                    existing.ExecutionSequence = auto.ExecutionSequence;

                    if (pgs != null && pgs.Count > 0)
                        ReapplyTargetSnapshot(existing, pgs, crKeys, processAliasMap);

                    existing.IsManualAdjusted = true;
                }
                else
                {
                    // 全量计划 / 进度调整保留计划 · 自动行：全部自动字段按三规则重置覆盖（含暂停/抢单默认），手工标记清零
                    existing.IsFlow = auto.IsFlow;
                    existing.FlowLevel = auto.FlowLevel;
                    existing.FlowSection = auto.FlowSection;
                    existing.FlowCRType = auto.FlowCRType;
                    existing.PlanOuterDiameterSpan = auto.OuterDiameterSpan;
                    existing.FlowExecSpec = auto.FlowExecSpec;
                    existing.TargetSequence = auto.TargetSequence;
                    existing.ExecutionSequence = auto.ExecutionSequence;
                    existing.CompletionGoal = auto.CompletionGoal;
                    existing.IsGrabOrder = auto.IsGrabOrder;
                    existing.IsPaused = auto.IsPaused;
                    // 计划备注 = 关联冷轧排程的待轧设备号（重置：先清空再填充；手工更改仅在未点计划安排或保留计划的手工行时保留）
                    existing.PlanRemark = auto.PlanRemark;
                    existing.IsManualAdjusted = false;
                }
            }
            else
            {
                _context.BatchPlanSchedules.Add(new BatchPlanSchedule
                {
                    BatchId = b.Id,
                    IsFlow = auto.IsFlow,
                    FlowLevel = auto.FlowLevel,
                    FlowSection = auto.FlowSection,
                    FlowCRType = auto.FlowCRType,
                    PlanOuterDiameterSpan = auto.OuterDiameterSpan,
                    FlowExecSpec = auto.FlowExecSpec,
                    TargetSequence = auto.TargetSequence,
                    ExecutionSequence = auto.ExecutionSequence,
                    CompletionGoal = auto.CompletionGoal,
                    IsGrabOrder = auto.IsGrabOrder,
                    IsPaused = auto.IsPaused,
                    PlanRemark = auto.PlanRemark,
                    IsManualAdjusted = false,
                });
            }
        }

        await CleanupOrphansAsync();
        await _context.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// 三规则自动计算共用出口：执行序（全局工位号）→ 相应工段序 → 冷轧排程维度推导 + 小表匹配 + 重点兜底 + 目标反套 → 重点批次判定。
    /// 与列表页实时 G11 口径同源（BatchPlanService 共享方法）。
    /// </summary>
    internal static void ComputeAutoFields(
        BatchPlanDto dto,
        List<ProcessGroup>? pgs,
        IReadOnlyDictionary<string, ColdRollSpecSchedule> scheduleLookup,
        HashSet<string> crKeys,
        IReadOnlyDictionary<string, string> mainSectionMap,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        if (pgs != null && pgs.Count > 0)
        {
            var currentPg = pgs.FirstOrDefault(pg => ProcessKeyEquals(pg.ProcessName, dto.CurrentGroupName, processAliasMap));
            // 执行序 = 全局工位号（跨生产模式可比较；与 TargetSequence/AttentionProcessSectionSequence 同尺度）
            // 半档：工段完工=是→N，=否（生产中）→N-0.5；未产/无当前生产模式保持 null
            if (currentPg == null)
            {
                dto.ExecutionSequence = null;
            }
            else
            {
                var execSeq = pgs.BuildGlobalSectionSequenceMap()
                    .GetGlobalSectionSequence(currentPg.Id, dto.CurrentSectionName);
                dto.ExecutionSequence = execSeq is int s
                    ? (dto.CurrentSectionCompleted == false ? s - 0.5m : s)
                    : null;
            }
            dto.AttentionProcessSectionSequence = BatchPlanService.ComputeAttentionProcessSectionSequence(pgs, dto.AttentionProcess, mainSectionMap, processAliasMap);
            BatchPlanService.ComputeColdRollDimensions(dto, pgs, scheduleLookup, crKeys, processAliasMap);
        }
        dto.IsKeyBatch = BatchPlanService.ComputeIsKeyBatch(dto, crKeys, processAliasMap);
    }

    /// <summary>薄表自动计划字段快照（三规则计算产物；手工标记比对与重置覆盖共用；BatchPlanService G13 无行兜底亦复用）</summary>
    internal sealed class AutoPlanFields
    {
        public bool IsFlow { get; init; }
        public int FlowLevel { get; init; }
        public string? FlowSection { get; init; }
        public string? FlowCRType { get; init; }
        public string? OuterDiameterSpan { get; init; }
        public string? FlowExecSpec { get; init; }
        public decimal? TargetSequence { get; init; }
        public decimal? ExecutionSequence { get; init; }
        public bool? CompletionGoal { get; init; }
        public bool IsGrabOrder { get; init; }
        public bool IsPaused { get; init; }
        public string? PlanRemark { get; init; }

        public static AutoPlanFields From(
            BatchPlanDto dto,
            List<ProcessGroup>? pgs = null,
            IReadOnlyDictionary<string, string>? mainSectionMap = null,
            IReadOnlyDictionary<string, string>? processAliasMap = null)
        {
            // 规则(1′) 重点生产批次 + 关注生产模式 ∈ 白名单（荒抛检/在制检/成检/弯管/打波/打翅）：
            // 按「工单计划」口径直接流转 —— 流转=是 / 等级=1 优先急 / 目标道次=关注的生产模式 /
            // 目标工段=配置表主工段 / 目标序=该关注模式主工段的全局工位号 / 完工目标=完工 / 执行规格=目标模式制造规格 /
            // 外径跨度=null / 执行序=现状 / 计划备注=null / 抢单=是 / 暂停=工单暂停。
            if (dto.IsKeyBatch && IsPriorityAttentionProcess(dto.AttentionProcess, processAliasMap))
            {
                var targetPg = ResolveAttentionTargetPg(pgs, dto.AttentionProcess, processAliasMap);
                return new AutoPlanFields
                {
                    IsFlow = true,
                    FlowLevel = 1,
                    FlowSection = ResolveMainSection(dto.AttentionProcess, mainSectionMap, processAliasMap),
                    FlowCRType = targetPg?.ProcessName ?? dto.AttentionProcess?.Trim(),
                    OuterDiameterSpan = null,
                    FlowExecSpec = targetPg?.ManufacturingSpec,
                    TargetSequence = dto.AttentionProcessSectionSequence,
                    ExecutionSequence = dto.ExecutionSequence,
                    CompletionGoal = true,
                    IsGrabOrder = true,
                    IsPaused = dto.IsPaused,
                    PlanRemark = null,
                };
            }

            // 规则(2′) 余下所有批次（含冷轧类关注的重点批次）：按「关联冷轧排程」口径填入。
            // 计划备注 = 关联冷轧排程的待轧设备号
            var planRemark = string.IsNullOrEmpty(dto.CR_SchedMachineNo) ? null : dto.CR_SchedMachineNo;
            if (dto.IsFlow)
            {
                var flowLevel = MapScheduleTierToPlanLevel(dto.ScheduleTier);
                return new AutoPlanFields
                {
                    IsFlow = true,
                    FlowLevel = flowLevel,
                    FlowSection = dto.TargetSection,
                    FlowCRType = dto.TargetProcessType,
                    OuterDiameterSpan = dto.OuterDiameterSpan,
                    FlowExecSpec = dto.TargetExecSpec,
                    TargetSequence = dto.TargetSequence,
                    ExecutionSequence = dto.ExecutionSequence,
                    CompletionGoal = dto.CompletionGoal, // 待轧=生产中(false) / 完工冷轧·重点兜底=完工(true)
                    // 抢单统一：仅等级=优先急（FlowLevel=1）→ 是；不再看催单
                    IsGrabOrder = flowLevel == 1,
                    // 暂停默认 = 工单暂停（是/否 按工单需求调整的暂停字段）
                    IsPaused = dto.IsPaused,
                    PlanRemark = planRemark,
                };
            }
            // 规则(3) 降级（执行序仍按状态跟踪"现执行序"填入；流转=否）
            return new AutoPlanFields
            {
                IsFlow = false,
                FlowLevel = 5, // 略
                FlowSection = null,
                FlowCRType = null,
                OuterDiameterSpan = null,
                FlowExecSpec = null,
                TargetSequence = 0,
                ExecutionSequence = dto.ExecutionSequence,
                CompletionGoal = null, // 不流转无完工目标
                IsGrabOrder = false, // 抢单统一：仅等级=优先急才抢单 → 降级恒否
                IsPaused = dto.IsPaused,
                PlanRemark = planRemark,
            };
        }
    }

    /// <summary>自动计划上下文（SaveAsync 用：目标校验/派生重算 + 手工标记比对）</summary>
    private sealed class BatchAutoContext
    {
        public AutoPlanFields Auto { get; init; } = new();
        public List<ProcessGroup>? ProcessGroups { get; init; }
        public HashSet<string> CrKeys { get; init; } = new();
        public IReadOnlyDictionary<string, string>? ProcessAliasMap { get; init; }
    }

    /// <summary>
    /// 加载单批次的三规则自动计划值（与 PlanAllAsync 完全同口径），供 SaveAsync 校验目标组合与判定手工标记。
    /// </summary>
    private async Task<BatchAutoContext> LoadAutoContextAsync(int batchId)
    {
        var crKeys = await _processDefService.GetColdRollOrDrawKeysAsync();
        var mainSectionMap = await _processDefService.GetMainSectionMapAsync();
        var processAliasMap = await _processDefService.GetProcessKeyAliasMapAsync();

        var pgs = await _context.Set<ProcessGroup>()
            .AsNoTracking()
            .Where(pg => pg.ProductionBatchId == batchId)
            .OrderBy(pg => pg.ProductionBatchId)
            .ThenBy(pg => pg.SequenceNumber)
            .ToListAsync();

        var scheduleAll = await _context.ColdRollSpecSchedules
            .AsNoTracking()
            .ToListAsync();
        var scheduleLookup = scheduleAll.ToDictionary(
            s => $"{s.ProcessType}|{s.BilletSpec}|{s.RollingSpec}|{s.ProductStatus}",
            StringComparer.OrdinalIgnoreCase);

        var summaryQuery = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();
        var planQuery = _context.Set<WorkOrderPlan>().AsNoTracking();

        var batchQuery = _context.ProductionBatches.AsNoTracking().Where(b => b.Id == batchId);
        var joined = from b in batchQuery
                     join s in summaryQuery on b.WorkOrderNo equals s.WorkOrderNo into sj
                     from s in sj.DefaultIfEmpty()
                     join plan in planQuery on s.WorkOrderId equals plan.WorkOrderId into planj
                     from plan in planj.DefaultIfEmpty()
                     select new { b, s, plan };

        var data = await joined.Select(x => new
        {
            x.b.Id,
            x.b.CurrentSectionCompleted,
            x.b.CurrentGroupName,
            x.b.NextProcess,
            x.b.CurrentSectionName,
            x.b.NextSectionName,
            x.b.ManufacturingItem,
            x.b.CurrentSpec,
            x.b.CorrespondingSpec,
            x.b.CurrentEquipmentName,
            x.b.CurrentOutsource,
            UrgencyLevel = x.plan != null && x.plan.UrgencyLevel != null ? x.plan.UrgencyLevel : (x.s != null ? x.s.UrgencyLevel : null),
            AttentionProcess = x.plan != null && x.plan.ProductionAttentionProcess != null ? x.plan.ProductionAttentionProcess : (x.s != null ? x.s.ProductionAttentionProcess : null),
            ProductionFlowProperty = x.plan != null && x.plan.ProductionFlowProperty != null ? x.plan.ProductionFlowProperty : (x.s != null ? x.s.ProductionFlowProperty : null),
            IsUrging = x.s != null && x.s.IsUrging,
            IsPaused = x.s != null && x.s.IsPaused,
            x.b.PlantGrade,
            x.b.Specification,
        }).FirstOrDefaultAsync();

        if (data == null)
        {
            return new BatchAutoContext
            {
                Auto = AutoPlanFields.From(new BatchPlanDto()),
                ProcessGroups = pgs,
                CrKeys = crKeys,
                ProcessAliasMap = processAliasMap,
            };
        }

        var dto = new BatchPlanDto
        {
            BatchId = data.Id,
            CurrentSectionCompleted = data.CurrentSectionCompleted,
            CurrentGroupName = data.CurrentGroupName,
            CurrentSectionName = data.CurrentSectionName,
            CurrentSpec = data.CurrentSpec,
            CorrespondingSpec = data.CorrespondingSpec,
            ManufacturingItem = data.ManufacturingItem,
            Specification = data.Specification,
            CurrentEquipmentName = data.CurrentEquipmentName,
            CurrentOutsource = data.CurrentOutsource,
            NextProcess = data.NextProcess,
            NextSectionName = data.NextSectionName,
            UrgencyLevel = data.UrgencyLevel,
            ProductionFlowProperty = data.ProductionFlowProperty,
            AttentionProcess = data.AttentionProcess,
            PlantGrade = data.PlantGrade ?? string.Empty,
            IsUrging = data.IsUrging,
            IsPaused = data.IsPaused,
        };

        ComputeAutoFields(dto, pgs, scheduleLookup, crKeys, mainSectionMap, processAliasMap);

        return new BatchAutoContext
        {
            Auto = AutoPlanFields.From(dto, pgs, mainSectionMap, processAliasMap),
            ProcessGroups = pgs,
            CrKeys = crKeys,
            ProcessAliasMap = processAliasMap,
        };
    }

    /// <summary>
    /// 手工调整判定：5 个手工字段（目标道次 + 目标工段 + 完工目标 + 暂停 + 抢单）与系统自动值比对，
    /// 任一不一致 = 手工调整；全部一致（含"调错后在表上回退到系统自动值"）= 自动。备注不计入。
    /// </summary>
    private static bool ComputeIsManualAdjusted(BatchPlanSchedule entity, AutoPlanFields auto)
    {
        // 暂停自动默认 = 工单暂停（见 AutoPlanFields.From），与自动默认不一致 = 手工调整
        if (entity.IsPaused != auto.IsPaused) return true;
        // 抢单自动默认 = 等级=优先急（规则1′ 或 规则2′ FlowLevel=1），与自动默认不一致 = 手工调整
        if (entity.IsGrabOrder != auto.IsGrabOrder) return true;
        if (!string.Equals(entity.FlowCRType, auto.FlowCRType, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.Equals(entity.FlowSection, auto.FlowSection, StringComparison.OrdinalIgnoreCase)) return true;
        if (entity.CompletionGoal != auto.CompletionGoal) return true;
        return false;
    }

    /// <summary>入库目标组是否与请求一致（空/空白归一为 null，字符串 OrdinalIgnoreCase）。</summary>
    private static bool IsSameTarget(BatchPlanSchedule entity, BatchPlanScheduleDto dto)
    {
        var flowCRType = string.IsNullOrWhiteSpace(dto.FlowCRType) ? null : dto.FlowCRType.Trim();
        var flowSection = string.IsNullOrWhiteSpace(dto.FlowSection) ? null : dto.FlowSection.Trim();
        return string.Equals(entity.FlowCRType, flowCRType, StringComparison.OrdinalIgnoreCase)
            && string.Equals(entity.FlowSection, flowSection, StringComparison.OrdinalIgnoreCase)
            && entity.CompletionGoal == dto.CompletionGoal;
    }

    /// <summary>
    /// 应用手工目标组（目标道次 / 目标工段 / 完工目标）并连带重算派生字段（目标序 / 执行规格 / 外径跨度）保持自洽。
    /// 三项目标全空 = 清空目标；道次与工段半套 / 组合非法 → BusinessException。
    /// </summary>
    private static void ApplyManualTarget(BatchPlanSchedule entity, BatchPlanScheduleDto dto, BatchAutoContext ctx)
    {
        var flowCRType = string.IsNullOrWhiteSpace(dto.FlowCRType) ? null : dto.FlowCRType.Trim();
        var flowSection = string.IsNullOrWhiteSpace(dto.FlowSection) ? null : dto.FlowSection.Trim();
        var goal = dto.CompletionGoal;

        // 三项目标全空 = 清空目标（恢复无目标）
        if (flowCRType == null && flowSection == null && goal == null)
        {
            entity.FlowCRType = null;
            entity.FlowSection = null;
            entity.CompletionGoal = null;
            entity.TargetSequence = null;
            entity.FlowExecSpec = null;
            entity.PlanOuterDiameterSpan = null;
            return;
        }

        if (flowCRType == null)
            throw new BusinessException("请先选择目标道次");
        if (flowSection == null)
            throw new BusinessException("请先选择目标工段");

        var pgs = ctx.ProcessGroups;
        if (!TryResolveTarget(flowCRType, flowSection, pgs, ctx.ProcessAliasMap, out var pg, out var sectionKey))
        {
            var modeExists = pgs != null && pgs.Any(p => ProcessKeyEquals(p.ProcessName, flowCRType, ctx.ProcessAliasMap));
            if (!modeExists)
                throw new BusinessException($"该批次不存在目标道次「{ProcessKeys.ToChinese(flowCRType)}」");
            throw new BusinessException($"目标道次「{ProcessKeys.ToChinese(flowCRType)}」不存在目标工段「{SectionKeys.ToChinese(flowSection)}」");
        }

        // 只有变形三工段（冷轧/冷拔/其它变形）+ 去油/酸洗存在「生产中」状态，其余工段一律「完工」
        if (goal == false && !SectionInProgressHelper.SupportsInProgress(sectionKey))
            throw new BusinessException($"目标工段「{SectionKeys.ToChinese(sectionKey)}」不存在「生产中」状态，请改选「完工」");

        var seq = pgs!.BuildGlobalSectionSequenceMap().GetGlobalSectionSequence(pg!.Id, sectionKey);
        if (seq == null)
            throw new BusinessException("目标工段无法换算目标序");

        entity.FlowCRType = pg.ProcessName;
        entity.FlowSection = sectionKey;
        entity.CompletionGoal = goal;
        // 半档：完工目标=完工→N，=生产中→N-0.5
        entity.TargetSequence = goal == false ? seq.Value - 0.5m : seq.Value;
        entity.FlowExecSpec = pg.ManufacturingSpec;
        entity.PlanOuterDiameterSpan = ComputeOuterDiameterSpan(pgs!, pg, ctx.CrKeys, ctx.ProcessAliasMap);
    }

    /// <summary>
    /// 按保留的目标组合重算目标序/执行规格/外径跨度（进度调整保留计划用）；
    /// 无目标或组合无法解析（生产模式/工段变化）时保留原快照值不动。
    /// </summary>
    private static void ReapplyTargetSnapshot(BatchPlanSchedule entity, List<ProcessGroup> pgs, HashSet<string> crKeys, IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        if (string.IsNullOrWhiteSpace(entity.FlowCRType) || string.IsNullOrWhiteSpace(entity.FlowSection))
            return;
        if (!TryResolveTarget(entity.FlowCRType, entity.FlowSection, pgs, processAliasMap, out var pg, out var sectionKey))
            return;

        var seq = pgs.BuildGlobalSectionSequenceMap().GetGlobalSectionSequence(pg!.Id, sectionKey);
        if (seq == null) return;

        entity.FlowCRType = pg.ProcessName;
        entity.FlowSection = sectionKey;
        // 半档：完工目标=完工→N，=生产中→N-0.5
        entity.TargetSequence = entity.CompletionGoal == false ? seq.Value - 0.5m : seq.Value;
        entity.FlowExecSpec = pg.ManufacturingSpec;
        entity.PlanOuterDiameterSpan = ComputeOuterDiameterSpan(pgs, pg, crKeys, processAliasMap);
    }

    /// <summary>解析目标组合：道次 = 批次某生产模式 ProcessName，工段 = 该生产模式非空工段 Key（均 OrdinalIgnoreCase，别名归一后比较）。</summary>
    private static bool TryResolveTarget(
        string? flowCRType,
        string? flowSection,
        List<ProcessGroup>? pgs,
        IReadOnlyDictionary<string, string>? processAliasMap,
        out ProcessGroup? pg,
        out string sectionKey)
    {
        pg = null;
        sectionKey = string.Empty;
        if (string.IsNullOrWhiteSpace(flowCRType) || string.IsNullOrWhiteSpace(flowSection) || pgs == null || pgs.Count == 0)
            return false;

        pg = pgs.FirstOrDefault(p => ProcessKeyEquals(p.ProcessName, flowCRType.Trim(), processAliasMap));
        if (pg == null) return false;

        var normalized = SectionKeys.ToKey(flowSection.Trim()) ?? flowSection.Trim();
        foreach (var (key, _) in pg.GetNonEmptySectionKeys())
        {
            if (string.Equals(key, normalized, StringComparison.OrdinalIgnoreCase))
            {
                sectionKey = key;
                return true;
            }
        }
        return false;
    }

    /// <summary>流程名归一比较：先把英文 Key / 显示名统一归一为稳定 ProcessKey 再比较（忽略大小写）。</summary>
    private static bool ProcessKeyEquals(string? a, string? b, IReadOnlyDictionary<string, string>? processAliasMap)
        => string.Equals(
            BatchPlanService.NormalizeProcessKey(a, processAliasMap),
            BatchPlanService.NormalizeProcessKey(b, processAliasMap),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 目标工段对应的外径跨度（坯料外径-轧制外径，如 "110-89"）：
    /// 仅冷轧/冷拔类目标模式计算（坯料规格 = 目标生产模式前一行的制造规格，与自动口径一致），其余 null。
    /// </summary>
    private static string? ComputeOuterDiameterSpan(List<ProcessGroup> pgs, ProcessGroup targetPg, HashSet<string> crKeys, IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        var key = BatchPlanService.NormalizeProcessKey(targetPg.ProcessName, processAliasMap);
        if (!crKeys.Contains(key)) return null;
        var idx = pgs.FindIndex(p => p.Id == targetPg.Id);
        var billetSpec = idx > 0 ? pgs[idx - 1].ManufacturingSpec : null;
        return GetShortDisplay(billetSpec, targetPg.ManufacturingSpec);
    }

    private static string? GetShortDisplay(string? billetSpec, string? rollingSpec)
    {
        var outer1 = billetSpec?.Split('*', '×').FirstOrDefault()?.Trim() ?? "";
        var outer2 = rollingSpec?.Split('*', '×').FirstOrDefault()?.Trim() ?? "";
        return string.IsNullOrEmpty(outer1) || string.IsNullOrEmpty(outer2) ? null : $"{outer1}-{outer2}";
    }

    private static BatchPlanScheduleDto ToDto(BatchPlanSchedule entity)
    {
        return new BatchPlanScheduleDto
        {
            Id = entity.Id,
            BatchId = entity.BatchId,
            IsPaused = entity.IsPaused,
            IsFlow = entity.IsFlow,
            FlowLevel = entity.FlowLevel,
            FlowSection = entity.FlowSection,
            FlowCRType = entity.FlowCRType,
            PlanOuterDiameterSpan = entity.PlanOuterDiameterSpan,
            FlowExecSpec = entity.FlowExecSpec,
            TargetSequence = entity.TargetSequence,
            ExecutionSequence = entity.ExecutionSequence,
            CompletionGoal = entity.CompletionGoal,
            IsGrabOrder = entity.IsGrabOrder,
            PlanRemark = entity.PlanRemark,
            IsManualAdjusted = entity.IsManualAdjusted,
        };
    }

}
