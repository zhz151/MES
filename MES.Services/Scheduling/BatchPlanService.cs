using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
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
using MES.Core.Helpers;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Data.Entities.Order;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Auth;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Scheduling;
using MES.Services.Extensions;
using MES.Services.Helpers;
using MES.Services.Printing;

namespace MES.Services.Scheduling;

/// <summary>
/// 在产明细计划服务 — ProductionBatch LEFT JOIN WorkOrderExecutionSummary + WorkOrderPlan
///
/// CROSS-MODULE: reads WorkOrder.WorkOrderExecutionSummary + WorkOrderPlan via direct DbContext
/// (read-only queries, no business rules bypassed). See docs/04_开发规范.md §9.5.
/// </summary>
public class BatchPlanService : IBatchPlanService
{
    /// <summary>
    /// 计划状态哨兵：批次本身不归属任何工单（WorkOrderNo=「非工单」）。
    /// ⚠️ 取 -2 而非 4：4 已被计划覆盖档位占用（4=工单暂停），不得复用。
    /// </summary>
    private const int PlanStageNotWorkOrder = -2;

    private readonly AppDbContext _context;
    private readonly IProcessDefinitionService _processDefService;
    private readonly IStandardWorkDayService _standardWorkDayService;
    private readonly IProductionSummaryQueryService _productionSummary;

    public BatchPlanService(
        AppDbContext context,
        IProcessDefinitionService processDefService,
        IStandardWorkDayService standardWorkDayService,
        IProductionSummaryQueryService productionSummary)
    {
        _context = context;
        _processDefService = processDefService;
        _standardWorkDayService = standardWorkDayService;
        _productionSummary = productionSummary;
    }

    /// <summary>
    /// 配置驱动组装工段筛选 Tab 选项 + 委外在产列排序所需映射（Display→序 / 显示名 Map）。
    /// 冷轧冷拔类 = ProcessDefinitions 启用生产模式；普通工段 = StandardWorkDays 启用工段（仅扣冷轧拔/表检，含其余 7 个检验项与普通入库）；
    /// 末尾固定「表检-荒管」「表检-在制」「表检-成品」（Key 仍为稳定常量）。每次调用独立构建（依赖 5 分钟缓存，无实例状态，避免并发污染）。
    /// </summary>
    private async Task<(List<BatchPlanSectionTabDto> Tabs, Dictionary<string, int> Index,
        IReadOnlyDictionary<string, string> SectionDisplay,
        IReadOnlyDictionary<string, string> ProcessDisplay,
        HashSet<string> ColdRollKeys)> BuildSectionTabOptionsAsync()
    {
        var coldRollOptions = await _processDefService.GetColdRollOrDrawOptionsAsync();
        var enabledSections = await _standardWorkDayService.GetEnabledSectionsAsync();

        var tabs = new List<BatchPlanSectionTabDto>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var processDisplay = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sectionDisplay = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var coldRollKeys = new HashSet<string>(StringComparer.Ordinal);

        var seq = 0;
        // 冷轧冷拔类：启用生产模式（Key=ProcessKey、Display=ProcessName）
        foreach (var o in coldRollOptions)
        {
            coldRollKeys.Add(o.ProcessKey);
            processDisplay[o.ProcessKey] = o.ProcessName;
            tabs.Add(new BatchPlanSectionTabDto { Key = o.ProcessKey, Display = o.ProcessName, Group = "cold" });
            index[o.ProcessName] = seq++;
        }
        // 普通工段：启用工段，仅扣除冷轧/冷拔（已由上方冷轧拔选项按生产模式承接）与表检（由末尾 3 个产类固定行承接）；
        // 其余 7 个检验项（PMI/内窥/水压/气压/涡流/超声波/渗透）与普通入库均属于普通工段，照常列出
        foreach (var s in enabledSections)
        {
            if (s.SectionKey == SectionKeys.ColdRolling
                || s.SectionKey == SectionKeys.ColdDraw
                || s.SectionKey == SectionKeys.Inspection)
                continue;
            sectionDisplay[s.SectionKey] = s.SectionName;
            tabs.Add(new BatchPlanSectionTabDto { Key = s.SectionKey, Display = s.SectionName, Group = "section" });
            index[s.SectionName] = seq++;
        }
        // 固定表检：按 3 产类（荒管 / 在制 / 成品）—— Key 沿用稳定常量（查询按其匹配模型），显示名区分产类
        foreach (var (fixedKey, fixedDisplay) in new[]
                 {
                     (BatchPlanSectionTabs.RoughTubeInspection, $"{SectionDefs.Inspection}-荒管"),
                     (BatchPlanSectionTabs.InProcessInspection, $"{SectionDefs.Inspection}-在制"),
                     (BatchPlanSectionTabs.FinishedInspection, $"{SectionDefs.Inspection}-成品"),
                 })
        {
            tabs.Add(new BatchPlanSectionTabDto { Key = fixedKey, Display = fixedDisplay, Group = "fixed" });
            index[fixedDisplay] = seq++;
        }
        return (tabs, index, sectionDisplay, processDisplay, coldRollKeys);
    }

    public async Task<List<BatchPlanSectionTabDto>> GetSectionTabOptionsAsync()
    {
        var (tabs, _, _, _, _) = await BuildSectionTabOptionsAsync();
        return tabs;
    }

    /// <summary>
    /// 批次/记录 (生产模式, 工段) → 委外在产数据列名：
    /// 冷轧类按生产模式显示名（配置 ProcessName 优先，兜底规范中文）、普通按工段显示名（配置 SectionName 优先，
    /// 兜底规范中文，内抛/内修磨拆分独立）、无对应列返回 null。
    /// </summary>
    private static string? ResolveSummaryTabName(string? processName, string? sectionName,
        HashSet<string> coldRollKeys,
        IReadOnlyDictionary<string, string> processDisplay,
        IReadOnlyDictionary<string, string> sectionDisplay)
    {
        var pKey = ProcessKeys.ToKey(processName);
        if (pKey != null && coldRollKeys.Contains(pKey))
            return processDisplay.TryGetValue(pKey, out var pcn) ? pcn : ProcessKeys.ToChinese(pKey);
        var sKey = SectionKeys.ToKey(sectionName);
        if (sKey == null) return null;
        return sectionDisplay.TryGetValue(sKey, out var scn) ? scn : SectionKeys.ToChinese(sKey) ?? sKey;
    }

    /// <summary>调度工段 Tab 归一：中文 Tab 名 → 稳定 Key（生产模式优先，工段次之）；表检固定档特殊 Tab 名保持中文。</summary>
    internal static string? NormalizeSectionTab(string? sectionTab)
    {
        if (string.IsNullOrEmpty(sectionTab)) return sectionTab;
        // 固定档「荒管检/在制检/成品检」为产类维度，须先于枚举归一：ProcessKeys 里存在同名中文「在制检」（InProcessRepair），
        // 若先归一会被映射成 InProcessRepair，导致固定档分支永远进不去（恒 0）。
        if (sectionTab == BatchPlanSectionTabs.RoughTubeInspection
            || sectionTab == BatchPlanSectionTabs.InProcessInspection
            || sectionTab == BatchPlanSectionTabs.FinishedInspection)
            return sectionTab;
        return ProcessKeys.ToKey(sectionTab) ?? SectionKeys.ToKey(sectionTab) ?? sectionTab;
    }

    /// <summary>
    /// 求「待产工段（下一工段）所属生产模式的 ProcessName」。
    /// <para>
    /// 依据：批次当前工段在全局工位序中的位置 + 1 反查所属生产模式（与生产记录里 NextSectionName 的口径一致）。
    /// 不能用 ProductionBatch.NextProcess —— 它已改为「序号严格 +1 的下一生产模式」，不是「下一工段所在生产模式」。
    /// 同一工段可能出现在多个生产模式中（如「表检」），仅按工段名取首个会错配，故必须按全局位置定位。
    /// </para>
    /// </summary>
    internal static string? ResolveOwningModeOfNextSection(
        List<ProcessGroup> pgs, string? currentGroupName, string? currentSectionName, string? nextSectionName)
    {
        if (pgs == null || pgs.Count == 0) return null;

        var currentPg = pgs.FirstOrDefault(pg =>
            string.Equals(pg.ProcessName, currentGroupName, StringComparison.OrdinalIgnoreCase));
        if (currentPg != null)
        {
            var map = pgs.BuildGlobalSectionSequenceMap();
            var currentSeq = map.GetGlobalSectionSequence(currentPg.Id, currentSectionName);
            if (currentSeq.HasValue)
            {
                var resolved = map.ResolveByGlobalSequence(currentSeq.Value + 1);
                if (resolved.HasValue)
                {
                    var owner = pgs.FirstOrDefault(pg => pg.Id == resolved.Value.ProcessGroupId);
                    if (owner != null) return owner.ProcessName;
                }
            }
        }

        // 兜底：按工段名找第一个包含该工段的生产模式
        var key = SectionKeys.ToKey(nextSectionName);
        if (key != null)
        {
            foreach (var pg in pgs.OrderBy(p => p.SequenceNumber).ThenBy(p => p.Id))
                if (pg.GetSectionSequence(key).HasValue) return pg.ProcessName;
        }
        return null;
    }

    public async Task<PagedResult<BatchPlanDto>> GetPagedAsync(QueryParams query)
    {
        // 预加载冷轧/冷拔类 Key 集合（配置表驱动，替代硬编码 IsColdRollOrDraw）
        var crKeys = await _processDefService.GetColdRollOrDrawKeysAsync();
        // 关注生产模式 → 主工段映射（相应工段序按配置表推导，替代硬编码）
        var mainSectionMap = await _processDefService.GetMainSectionMapAsync();

        // 口径：只要不是"已完成"即计入（含成检批次），覆盖生产执行计划的全部未完成批次
        var batchQuery = _context.ProductionBatches.AsNoTracking()
            .Where(b => b.Status != BatchStatus.Completed);

        var summaryQuery = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();
        var planQuery = _context.Set<WorkOrderPlan>().AsNoTracking();
        var workOrderQuery = _context.Set<MES.Data.Entities.WorkOrder.WorkOrder>().AsNoTracking();

        // ========== 提取并移除工段筛选（__SectionTab），在实体层应用特殊逻辑 ==========
        string? sectionTab = null;
        if (query.Filters != null)
        {
            var sf = query.Filters.FirstOrDefault(f => f.Field == "__SectionTab");
            if (sf != null)
            {
                sectionTab = sf.Value;
                query.Filters.Remove(sf);
            }
        }
        // 中文 Tab 名归一为 Key（生产模式/工段），检验类特殊 Tab 名保持中文
        sectionTab = NormalizeSectionTab(sectionTab);

        var joined = from b in batchQuery
                     join wo in workOrderQuery on b.WorkOrderNo equals wo.WorkOrderNo into woj
                     from wo in woj.DefaultIfEmpty()
                     join s in summaryQuery on b.WorkOrderNo equals s.WorkOrderNo into sj
                     from s in sj.DefaultIfEmpty()
                     join plan in planQuery on s.WorkOrderId equals plan.WorkOrderId into planj
                     from plan in planj.DefaultIfEmpty()
                     select new { b, wo, s, plan };

        // 工单暂停（IsPaused）批次排除，不参与批次计划
        joined = joined.Where(x => x.s == null || !x.s.IsPaused);

        // 关键词搜索
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            joined = joined.Where(x =>
                x.b.ProductionBatchNo.Contains(kw) ||
                (x.b.TagNo != null && x.b.TagNo.Contains(kw)) ||
                x.b.PlantGrade.Contains(kw) ||
                x.b.WorkOrderNo.Contains(kw) ||
                (x.b.Salesman != null && x.b.Salesman.Contains(kw)) ||
                x.b.Specification.Contains(kw) ||
                (x.b.ProductionType != null && x.b.ProductionType.Contains(kw)) ||
                (x.b.ManufacturingStatus != null && x.b.ManufacturingStatus.Contains(kw)) ||
                (x.wo != null && x.wo.SalesOrderNo != null && x.wo.SalesOrderNo.Contains(kw)) ||
                (x.wo != null && x.wo.CustomerShortName != null && x.wo.CustomerShortName.Contains(kw)) ||
                (x.b.CurrentGroupName != null && x.b.CurrentGroupName.Contains(kw)) ||
                (x.b.CurrentSectionName != null && x.b.CurrentSectionName.Contains(kw)) ||
                (x.b.NextProcess != null && x.b.NextProcess.Contains(kw)) ||
                (x.b.NextSectionName != null && x.b.NextSectionName.Contains(kw)) ||
                (x.s.UrgencyLevel != null && x.s.UrgencyLevel.Contains(kw)));
        }

        // ========== 工段筛选（特殊逻辑） ==========
        if (!string.IsNullOrEmpty(sectionTab))
        {
            if (crKeys.Contains(sectionTab))
            {
                // 冷轧/冷拔类：在产 = 当前模式=Tab 且当前工段为冷轧/冷拔；待产 = 下一工段为冷轧/冷拔。
                // 待产需按「下一工段所属生产模式」精确归属（同一工段可能出现在多模式），SQL 不可翻译 → 仅按工段粗过滤，ToList 后内存精过滤。
                joined = joined.Where(x =>
                    (x.b.CurrentSectionCompleted == false &&
                     x.b.CurrentGroupName != null && x.b.CurrentGroupName.Contains(sectionTab) &&
                     (x.b.CurrentSectionName == SectionKeys.ColdRolling || x.b.CurrentSectionName == SectionKeys.ColdDraw)) ||
                    (x.b.CurrentSectionCompleted != false &&
                     (x.b.NextSectionName == SectionKeys.ColdRolling || x.b.NextSectionName == SectionKeys.ColdDraw)));
            }
            else if (sectionTab == BatchPlanSectionTabs.RoughTubeInspection
                     || sectionTab == BatchPlanSectionTabs.InProcessInspection
                     || sectionTab == BatchPlanSectionTabs.FinishedInspection)
            {
                // 表检固定档：只认「表检」工段（其余 7 个检验项已作普通工段页签，不在此重复承接）。
                // 产类（荒管/在制/成品）需批次全部生产模式内存计算，SQL 不可翻译 →
                // 此处只粗过滤"待在产执行工段为表检"缩小候选范围，ToList 后按产类精过滤。
                joined = joined.Where(x =>
                    (x.b.CurrentSectionCompleted == false && x.b.CurrentSectionName == SectionKeys.Inspection) ||
                    (x.b.CurrentSectionCompleted != false && x.b.NextSectionName == SectionKeys.Inspection));
            }
            else
            {
                // 其它：待在产执行工段=Tab名（精确匹配英文 Key / 兼容存量中文，避免 "定尺"→"CutToLength" 子串误匹配 "EndCutting"）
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

        // 投影到 DTO
        var q = joined.Select(x => new BatchPlanDto
        {
            // Internal
            BatchId = x.b.Id,

            // G1
            ProductionBatchNo = x.b.ProductionBatchNo,
            TagNo = x.b.TagNo,
            PlantGrade = x.b.PlantGrade,
            CurrentValidWeight = x.b.CurrentValidWeight,

            // G2
            WorkOrderNo = x.b.WorkOrderNo,
            SalesOrderNo = x.wo != null ? x.wo.SalesOrderNo : null,
            CustomerShortName = x.wo != null ? x.wo.CustomerShortName : null,
            Salesman = x.b.Salesman,
            DeliveryDate = x.b.DeliveryDate,
            DeliveryState = string.IsNullOrEmpty(x.b.DeliveryState) ? null : Enum.Parse<DeliveryState>(x.b.DeliveryState),
            Specification = x.b.Specification,
            ManufacturingItem = x.b.ManufacturingItem,
            ProductionType = x.b.ProductionType,
            ManufacturingStatus = x.b.ManufacturingStatus,
            LengthStatus = string.IsNullOrEmpty(x.b.LengthStatus) ? null : Enum.Parse<LengthStatus>(x.b.LengthStatus),
            MinLength = x.b.MinLength,
            MaxLength = x.b.MaxLength,

            // G3
            CurrentExecDate = x.b.CurrentExecDate,
            CurrentSectionCompleted = x.b.CurrentSectionCompleted,
            CurrentGroupName = x.b.CurrentGroupName,
            CurrentSectionName = x.b.CurrentSectionName,
            CurrentSpec = x.b.CurrentSpec,
            CurrentEquipmentName = x.b.CurrentEquipmentName,
            CurrentOutsource = x.b.CurrentOutsource,
            NextSectionName = x.b.NextSectionName,
            NextProcess = x.b.NextProcess,
            CorrespondingSpec = x.b.CorrespondingSpec,

            // G4（COALESCE：工单计划薄表优先，无覆盖则回退系统值）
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
                    : (x.b.WorkOrderNo == WorkOrderNoSentinel.NotWorkOrder ? PlanStageNotWorkOrder : -1)),
            AttentionProcess = x.plan != null && x.plan.ProductionAttentionProcess != null ? x.plan.ProductionAttentionProcess : (x.s != null ? x.s.ProductionAttentionProcess : null),
            ProductionFlowProperty = x.plan != null && x.plan.ProductionFlowProperty != null ? x.plan.ProductionFlowProperty : (x.s != null ? x.s.ProductionFlowProperty : (x.b.WorkOrderNo == WorkOrderNoSentinel.NotWorkOrder ? ProductionFlowKeys.Skip : ProductionFlowKeys.Doubt)),

            // G6（直接从 WorkOrderExecutionSummary 实体读取，无需额外 JOIN）
            IsUrging = x.s != null && x.s.IsUrging,
            IsBatchDelivery = x.s != null && x.s.IsBatchDelivery,
            IsPaused = x.s != null && x.s.IsPaused,
            AdjustmentRemark = x.s != null ? x.s.AdjustmentRemark : null,
        });

        // 通用列筛选
        q = q.ApplyFilters(query.Filters);

        // 排序
        q = ApplySorting(q, query.SortBy, query.IsDescending);

        // ========== 计算 Tab 汇总（全量筛选后的聚合，分页前） ==========
        var aggQuery = q.Select(x => new
        {
            x.BatchId,
            x.CurrentValidWeight,
            x.ScheduleStage,
            x.UrgencyLevel,
            x.AttentionProcess,
            x.ProductionFlowProperty,
            x.CurrentSectionCompleted,
            x.CurrentGroupName,
            x.CurrentSectionName,
            x.NextProcess,
            x.NextSectionName,
            x.ManufacturingItem,
            x.Specification,
            x.IsUrging,
            x.IsBatchDelivery,
        });
        var aggData = await aggQuery.ToListAsync();

        // 表检固定档（荒管/在制/成品）按产类、冷轧拔类按「待产工段所属生产模式」——均需批次全部生产模式内存判定。
        // SQL 层已按工段粗过滤，此处对全量候选加载生产模式精过滤，保证分页/汇总口径准确。
        var isInspectionTab = sectionTab == BatchPlanSectionTabs.RoughTubeInspection
            || sectionTab == BatchPlanSectionTabs.InProcessInspection
            || sectionTab == BatchPlanSectionTabs.FinishedInspection;
        var isColdTab = !string.IsNullOrEmpty(sectionTab) && crKeys.Contains(sectionTab);
        HashSet<int>? sectionFilteredIds = null;
        if (isInspectionTab || isColdTab)
        {
            var expectedStatus = sectionTab == BatchPlanSectionTabs.RoughTubeInspection ? ProductStatuses.RoughTube
                : sectionTab == BatchPlanSectionTabs.FinishedInspection ? ProductStatuses.Finished
                : ProductStatuses.InProgress;
            var candidateIds = aggData.Select(x => x.BatchId).Distinct().ToList();
            var candidatePgs = await _context.Set<ProcessGroup>()
                .AsNoTracking()
                .Where(pg => candidateIds.Contains(pg.ProductionBatchId))
                .ToListAsync();
            var candidateLookup = candidatePgs.GroupBy(pg => pg.ProductionBatchId)
                .ToDictionary(g => g.Key, g => g.ToList());
            sectionFilteredIds = new HashSet<int>();
            foreach (var x in aggData)
            {
                if (!candidateLookup.TryGetValue(x.BatchId, out var pgs) || pgs.Count == 0) continue;

                if (isInspectionTab)
                {
                    var pendingProcess = x.CurrentSectionCompleted == false
                        ? x.CurrentGroupName
                        : ResolveOwningModeOfNextSection(pgs, x.CurrentGroupName, x.CurrentSectionName, x.NextSectionName);
                    if (ComputePendingProductStatus(pendingProcess, x.ManufacturingItem, pgs, x.Specification) == expectedStatus)
                        sectionFilteredIds.Add(x.BatchId);
                }
                else // 冷轧/冷拔：在产已在 SQL 命中当前模式；待产按下一工段所属模式精确归属
                {
                    if (x.CurrentSectionCompleted == false)
                    {
                        sectionFilteredIds.Add(x.BatchId);
                    }
                    else
                    {
                        var owningMode = ResolveOwningModeOfNextSection(pgs, x.CurrentGroupName, x.CurrentSectionName, x.NextSectionName);
                        if (owningMode != null && owningMode.Contains(sectionTab!))
                            sectionFilteredIds.Add(x.BatchId);
                    }
                }
            }
            aggData = aggData.Where(x => sectionFilteredIds.Contains(x.BatchId)).ToList();
        }

        var batchCount = aggData.Count;
        var totalWeight = aggData.Sum(x => x.CurrentValidWeight ?? 0m);

        var keyBatches = aggData.Where(x =>
            (x.UrgencyLevel == UrgencyLevelKeys.APlusUrgent || x.UrgencyLevel == UrgencyLevelKeys.AUrgent) &&
            x.ProductionFlowProperty == ProductionFlowKeys.Normal &&
            !string.IsNullOrEmpty(x.AttentionProcess)
        ).ToList();
        var keyBatchCount = keyBatches.Count;
        var keyBatchWeight = keyBatches.Sum(x => x.CurrentValidWeight ?? 0m);

        // 分页（荒管检/在制检按产类、冷轧拔按「待产工段所属模式」内存精过滤后仅取匹配批次）
        var totalCount = aggData.Count;
        var items = await q
            .Where(x => sectionFilteredIds == null || sectionFilteredIds.Contains(x.BatchId))
            .Skip((query.PageIndex - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync();

        // ========== 冷轧排程维度推导 + 小表匹配 ==========
        if (items.Count > 0)
        {
            var batchIds = items.Select(i => i.BatchId).Distinct().ToList();

            // 加载当前页批次的 ProcessGroups
            var allPgs = await _context.Set<ProcessGroup>()
                .AsNoTracking()
                .Where(pg => batchIds.Contains(pg.ProductionBatchId))
                .OrderBy(pg => pg.ProductionBatchId)
                .ThenBy(pg => pg.SequenceNumber)
                .ToListAsync();
            var pgLookup = allPgs.GroupBy(pg => pg.ProductionBatchId)
                .ToDictionary(g => g.Key, g => g.ToList());

            // 加载冷轧排程小表（全量，小表只有几百条）
            var scheduleAll = await _context.ColdRollSpecSchedules
                .AsNoTracking()
                .ToListAsync();
            var scheduleLookup = scheduleAll.ToDictionary(
                s => $"{s.ProcessType}|{s.BilletSpec}|{s.RollingSpec}|{s.ProductStatus}",
                StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                // ====== 重点生产批次判定（未产批次也纳入；GetPagedAsync 与 GetAllAsync 共用 ComputeIsKeyBatch，防漂移） ======
                // 执行序：取当前工段的「全局工位号」（跨生产模式可比较；无生产模式/未产批次保持 null，ComputeIsKeyBatch 内视为 0）
                pgLookup.TryGetValue(item.BatchId, out var pgs);
                if (pgs != null)
                {
                    var currentPgForSeq = pgs.FirstOrDefault(pg => pg.ProcessName == item.CurrentGroupName);
                    item.ExecutionSequence = currentPgForSeq == null
                        ? null
                        : pgs.BuildGlobalSectionSequenceMap()
                            .GetGlobalSectionSequence(currentPgForSeq.Id, item.CurrentSectionName);
                }

                // 相应工段序：根据关注生产模式从 ProcessGroups 推导（未产/无当前生产模式批次同样计算）
                if (pgs != null && pgs.Count > 0)
                {
                    item.AttentionProcessSectionSequence = ComputeAttentionProcessSectionSequence(pgs, item.AttentionProcess, mainSectionMap);
                }
                item.IsKeyBatch = ComputeIsKeyBatch(item, crKeys);

                // ====== 冷轧排程维度推导 + 小表匹配（依赖当前生产模式，未产/无生产模式批次不参与） ======
                if (pgs == null || pgs.Count == 0)
                    continue;

                // 冷轧排程维度推导 + 小表匹配 + 关注==当前冷轧 + 目标序（共享方法，与薄表 PlanAllAsync 口径一致）
                ComputeColdRollDimensions(item, pgs, scheduleLookup, crKeys);
            }
        }

        return new PagedResult<BatchPlanDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize,
            Extras = new Dictionary<string, object>
            {
                ["batchCount"] = batchCount,
                ["totalWeight"] = totalWeight,
                ["keyBatchCount"] = keyBatchCount,
                ["keyBatchWeight"] = keyBatchWeight,
            }
        };
    }

    public async Task<List<BatchPlanDto>> GetAllAsync(string? sectionTab)
    {
        // 中文 Tab 名归一为 Key（生产模式/工段），检验类特殊 Tab 名保持中文
        sectionTab = NormalizeSectionTab(sectionTab);

        var crKeys = await _processDefService.GetColdRollOrDrawKeysAsync();
        var mainSectionMap = await _processDefService.GetMainSectionMapAsync();
        // 口径：只要不是"已完成"即计入（含成检批次），覆盖生产执行计划的全部未完成批次
        var batchQuery = _context.ProductionBatches.AsNoTracking()
            .Where(b => b.Status != BatchStatus.Completed);

        var summaryQuery = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();
        var planQuery = _context.Set<WorkOrderPlan>().AsNoTracking();
        var batchPlanQuery = _context.Set<BatchPlanSchedule>().AsNoTracking();
        var workOrderQuery = _context.Set<MES.Data.Entities.WorkOrder.WorkOrder>().AsNoTracking();

        var joined = from b in batchQuery
                     join wo in workOrderQuery on b.WorkOrderNo equals wo.WorkOrderNo into woj
                     from wo in woj.DefaultIfEmpty()
                     join s in summaryQuery on b.WorkOrderNo equals s.WorkOrderNo into sj
                     from s in sj.DefaultIfEmpty()
                     join plan in planQuery on s.WorkOrderId equals plan.WorkOrderId into planj
                     from plan in planj.DefaultIfEmpty()
                     join bp in batchPlanQuery on b.Id equals bp.BatchId into bpj
                     from bp in bpj.DefaultIfEmpty()
                     select new { b, wo, s, plan, bp };

        // 工单暂停（IsPaused）批次排除，不参与批次计划
        joined = joined.Where(x => x.s == null || !x.s.IsPaused);

        // ========== 工段筛选 ==========
        if (!string.IsNullOrEmpty(sectionTab))
        {
            if (crKeys.Contains(sectionTab))
            {
                // 冷轧/冷拔类：在产 = 当前模式=Tab 且当前工段为冷轧/冷拔；待产 = 下一工段为冷轧/冷拔。
                // 待产需按「下一工段所属生产模式」精确归属（同一工段可能出现在多模式），SQL 不可翻译 → 仅按工段粗过滤，ToList 后内存精过滤。
                joined = joined.Where(x =>
                    (x.b.CurrentSectionCompleted == false &&
                     x.b.CurrentGroupName != null && x.b.CurrentGroupName.Contains(sectionTab) &&
                     (x.b.CurrentSectionName == SectionKeys.ColdRolling || x.b.CurrentSectionName == SectionKeys.ColdDraw)) ||
                    (x.b.CurrentSectionCompleted != false &&
                     (x.b.NextSectionName == SectionKeys.ColdRolling || x.b.NextSectionName == SectionKeys.ColdDraw)));
            }
            else if (sectionTab == BatchPlanSectionTabs.RoughTubeInspection
                     || sectionTab == BatchPlanSectionTabs.InProcessInspection
                     || sectionTab == BatchPlanSectionTabs.FinishedInspection)
            {
                // 表检固定档：只认「表检」工段（其余 7 个检验项已作普通工段页签，不在此重复承接）。
                // 产类（荒管/在制/成品）需批次全部生产模式内存计算，SQL 不可翻译 →
                // 此处只粗过滤"待在产执行工段为表检"缩小候选范围，ToList 后按产类精过滤。
                joined = joined.Where(x =>
                    (x.b.CurrentSectionCompleted == false && x.b.CurrentSectionName == SectionKeys.Inspection) ||
                    (x.b.CurrentSectionCompleted != false && x.b.NextSectionName == SectionKeys.Inspection));
            }
            else
            {
                // 其它：待在产执行工段=Tab名（精确匹配英文 Key / 兼容存量中文，避免 "定尺"→"CutToLength" 子串误匹配 "EndCutting"）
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

        // 投影到 DTO
        var q = joined.Select(x => new BatchPlanDto
        {
            BatchId = x.b.Id,
            ProductionBatchNo = x.b.ProductionBatchNo,
            TagNo = x.b.TagNo,
            PlantGrade = x.b.PlantGrade,
            CurrentValidWeight = x.b.CurrentValidWeight,
            WorkOrderNo = x.b.WorkOrderNo,
            SalesOrderNo = x.wo != null ? x.wo.SalesOrderNo : null,
            CustomerShortName = x.wo != null ? x.wo.CustomerShortName : null,
            Salesman = x.b.Salesman,
            DeliveryDate = x.b.DeliveryDate,
            DeliveryState = string.IsNullOrEmpty(x.b.DeliveryState) ? null : Enum.Parse<DeliveryState>(x.b.DeliveryState),
            Specification = x.b.Specification,
            ManufacturingItem = x.b.ManufacturingItem,
            ProductionType = x.b.ProductionType,
            ManufacturingStatus = x.b.ManufacturingStatus,
            LengthStatus = string.IsNullOrEmpty(x.b.LengthStatus) ? null : Enum.Parse<LengthStatus>(x.b.LengthStatus),
            MinLength = x.b.MinLength,
            MaxLength = x.b.MaxLength,
            CurrentExecDate = x.b.CurrentExecDate,
            CurrentSectionCompleted = x.b.CurrentSectionCompleted,
            CurrentGroupName = x.b.CurrentGroupName,
            CurrentSectionName = x.b.CurrentSectionName,
            CurrentSpec = x.b.CurrentSpec,
            CurrentEquipmentName = x.b.CurrentEquipmentName,
            CurrentOutsource = x.b.CurrentOutsource,
            NextSectionName = x.b.NextSectionName,
            NextProcess = x.b.NextProcess,
            CorrespondingSpec = x.b.CorrespondingSpec,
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
                    : (x.b.WorkOrderNo == WorkOrderNoSentinel.NotWorkOrder ? PlanStageNotWorkOrder : -1)),
            AttentionProcess = x.plan != null && x.plan.ProductionAttentionProcess != null ? x.plan.ProductionAttentionProcess : (x.s != null ? x.s.ProductionAttentionProcess : null),
            ProductionFlowProperty = x.plan != null && x.plan.ProductionFlowProperty != null ? x.plan.ProductionFlowProperty : (x.s != null ? x.s.ProductionFlowProperty : (x.b.WorkOrderNo == WorkOrderNoSentinel.NotWorkOrder ? ProductionFlowKeys.Skip : ProductionFlowKeys.Doubt)),
            IsUrging = x.s != null && x.s.IsUrging,
            IsBatchDelivery = x.s != null && x.s.IsBatchDelivery,
            IsPaused = x.s != null && x.s.IsPaused,
            AdjustmentRemark = x.s != null ? x.s.AdjustmentRemark : null,

            // 批次计划薄表（读时覆盖：暂停=是 → 流转字段强制非流转，DB 保留原值，切回"否"自动恢复）
            PlanIsPaused = x.bp != null && x.bp.IsPaused,
            PlanIsFlow = x.bp != null && x.bp.IsFlow && !x.bp.IsPaused,
            PlanFlowLevel = x.bp != null ? (x.bp.IsPaused ? 5 : x.bp.FlowLevel) : 5,
            PlanFlowSection = x.bp != null ? (x.bp.IsPaused ? null : x.bp.FlowSection) : null,
            PlanFlowCRType = x.bp != null ? (x.bp.IsPaused ? null : x.bp.FlowCRType) : null,
            PlanOuterDiameterSpan = x.bp != null ? (x.bp.IsPaused ? null : x.bp.PlanOuterDiameterSpan) : null,
            PlanFlowExecSpec = x.bp != null ? (x.bp.IsPaused ? null : x.bp.FlowExecSpec) : null,
            PlanExecutionSequence = x.bp != null ? (x.bp.IsPaused ? null : x.bp.ExecutionSequence) : null,
            PlanTargetSequence = x.bp != null ? (x.bp.IsPaused ? null : x.bp.TargetSequence) : null,
            PlanCompletionGoal = x.bp != null ? (x.bp.IsPaused ? null : x.bp.CompletionGoal) : null,
            IsGrabOrder = x.bp != null && x.bp.IsGrabOrder,
            PlanRemark = x.bp != null ? x.bp.PlanRemark : null,
        });

        var items = await q.ToListAsync();

        // ========== 冷轧排程维度推导 + 小表匹配 ==========
        if (items.Count > 0)
        {
            var batchIds = items.Select(i => i.BatchId).Distinct().ToList();
            var allPgs = await _context.Set<ProcessGroup>()
                .AsNoTracking()
                .Where(pg => batchIds.Contains(pg.ProductionBatchId))
                .OrderBy(pg => pg.ProductionBatchId)
                .ThenBy(pg => pg.SequenceNumber)
                .ToListAsync();
            var pgLookup = allPgs.GroupBy(pg => pg.ProductionBatchId)
                .ToDictionary(g => g.Key, g => g.ToList());

            // 表检固定档（荒管/在制/成品）按产类、冷轧拔类按「待产工段所属生产模式」——均需批次全部生产模式内存判定。
            // 待产所属生产模式不能用 NextProcess（它已是「序号+1 的下一模式」），须按全局工位位置反查。
            var isInspectionTab = sectionTab == BatchPlanSectionTabs.RoughTubeInspection
                || sectionTab == BatchPlanSectionTabs.InProcessInspection
                || sectionTab == BatchPlanSectionTabs.FinishedInspection;
            var isColdTab = !string.IsNullOrEmpty(sectionTab) && crKeys.Contains(sectionTab);
            if (isInspectionTab || isColdTab)
            {
                var expectedStatus = sectionTab == BatchPlanSectionTabs.RoughTubeInspection ? ProductStatuses.RoughTube
                    : sectionTab == BatchPlanSectionTabs.FinishedInspection ? ProductStatuses.Finished
                    : ProductStatuses.InProgress;
                items = items.Where(i =>
                {
                    if (!pgLookup.TryGetValue(i.BatchId, out var pgs) || pgs.Count == 0)
                        return false;

                    if (isInspectionTab)
                    {
                        var pendingProcess = i.CurrentSectionCompleted == false
                            ? i.CurrentGroupName
                            : ResolveOwningModeOfNextSection(pgs, i.CurrentGroupName, i.CurrentSectionName, i.NextSectionName);
                        return ComputePendingProductStatus(pendingProcess, i.ManufacturingItem, pgs, i.Specification) == expectedStatus;
                    }

                    // 冷轧/冷拔：在产已在 SQL 命中当前模式；待产按下一工段所属模式精确归属
                    if (i.CurrentSectionCompleted == false) return true;
                    var owningMode = ResolveOwningModeOfNextSection(pgs, i.CurrentGroupName, i.CurrentSectionName, i.NextSectionName);
                    return owningMode != null && owningMode.Contains(sectionTab!);
                }).ToList();
            }

            var scheduleAll = await _context.ColdRollSpecSchedules
                .AsNoTracking()
                .ToListAsync();
            var scheduleLookup = scheduleAll.ToDictionary(
                s => $"{s.ProcessType}|{s.BilletSpec}|{s.RollingSpec}|{s.ProductStatus}",
                StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                // ====== 重点生产批次判定（未产批次也纳入；GetPagedAsync 与 GetAllAsync 共用 ComputeIsKeyBatch，防漂移） ======
                // 执行序：取当前工段的「全局工位号」（跨生产模式可比较；无生产模式/未产批次保持 null，ComputeIsKeyBatch 内视为 0）
                pgLookup.TryGetValue(item.BatchId, out var pgs);
                if (pgs != null)
                {
                    var currentPgForSeq = pgs.FirstOrDefault(pg => pg.ProcessName == item.CurrentGroupName);
                    item.ExecutionSequence = currentPgForSeq == null
                        ? null
                        : pgs.BuildGlobalSectionSequenceMap()
                            .GetGlobalSectionSequence(currentPgForSeq.Id, item.CurrentSectionName);
                }

                // 相应工段序：根据关注生产模式从 ProcessGroups 推导（未产/无当前生产模式批次同样计算）
                if (pgs != null && pgs.Count > 0)
                {
                    item.AttentionProcessSectionSequence = ComputeAttentionProcessSectionSequence(pgs, item.AttentionProcess, mainSectionMap);
                }
                item.IsKeyBatch = ComputeIsKeyBatch(item, crKeys);

                // ====== 冷轧排程维度推导 + 小表匹配（依赖当前生产模式，未产/无生产模式批次不参与） ======
                if (pgs == null || pgs.Count == 0)
                    continue;

                // 冷轧排程维度推导 + 小表匹配 + 关注==当前冷轧 + 目标序（共享方法，与 G11/薄表 PlanAllAsync 口径一致）
                ComputeColdRollDimensions(item, pgs, scheduleLookup, crKeys);
            }
        }

        return items;
    }

    /// <summary>
    /// 近日生产量汇总（实时查询）：已上收至批次执行上下文 <see cref="IProductionSummaryQueryService"/>。
    /// 数据源仅核心表（生产记录 / 委外回收 / 过程检验），本类仅作转发，
    /// 供批次计划页与报表总览沿用原端点，行为不变。
    /// </summary>
    public Task<List<BatchPlanSummaryRowDto>> GetSummaryAsync()
        => _productionSummary.GetRecentSummaryAsync();

    /// <summary>
    /// 月度生产量汇总（实时查询）：已上收至批次执行上下文 <see cref="IProductionSummaryQueryService"/>。
    /// </summary>
    public Task<List<BatchPlanMonthlySummaryRowDto>> GetMonthlySummaryAsync()
        => _productionSummary.GetMonthlySummaryAsync();

    /// <summary>
    /// 目标序（全局工位号口径：跨生产模式可比较）。
    /// 生产模式内工段序号自 2026-10-18 起各自从 1 开始，故跨模式的目标序/执行序/相应工段序
    /// 必须统一换算为 <see cref="ProcessGroupExtensions.BuildGlobalSectionSequenceMap"/> 的全局工位号。
    /// </summary>
    public static int? ComputeTargetSequence(List<ProcessGroup> pgs, string? flowTarget, string? flowCRType)
    {
        if (string.IsNullOrEmpty(flowTarget) || pgs.Count == 0)
            return null;

        var globalSeqMap = pgs.BuildGlobalSectionSequenceMap();

        return flowTarget switch
        {
            // 成检：取全部生产模式中 8 个检验项的最大全局工位号
            FlowTargetKeys.Inspection => pgs
                        .SelectMany(pg => InspectionItemDefs.Keys.Select(k => globalSeqMap.GetGlobalSectionSequence(pg.Id, k)))
                        .Where(v => v.HasValue)
                        .Max(),

            // 完工冷轧：目标工段仍是冷轧 → 与「冷轧」同取冷轧拔工位号，不再 +1
            // （2026-12-03：完工与待轧的区别改由「完工目标 CompletionGoal」承载，达标走复合判定）
            FlowTargetKeys.CompletionColdRoll => FindColdRollGlobalSequence(pgs, globalSeqMap, flowCRType),

            // 冷轧：匹配冷轧类型+工段SectionKeys.ColdRollDraw的全局工位号
            FlowTargetKeys.ColdRoll => FindColdRollGlobalSequence(pgs, globalSeqMap, flowCRType),

            _ => null,
        };
    }

    /// <summary>匹配生产模式（按冷轧类型）的冷轧拔工段全局工位号；无匹配返回 null。</summary>
    private static int? FindColdRollGlobalSequence(
        List<ProcessGroup> pgs,
        Dictionary<(int ProcessGroupId, string SectionKey), int> globalSeqMap,
        string? flowCRType)
    {
        var pg = pgs.FirstOrDefault(p => p.ProcessName == flowCRType && p.ColdRolling.HasValue);
        return pg == null ? null : globalSeqMap.GetGlobalSectionSequence(pg.Id, SectionKeys.ColdRolling);
    }

    /// <summary>
    /// 相应工段序：按配置表「生产模式定义」的主工段推导（GetPagedAsync/GetAllAsync/PlanAllAsync 三处共用）。
    /// 关注生产模式 → 配置表取该模式的主工段（MainSection，SectionKey）→ 在本批次 ProcessGroups 中
    /// 定位该模式的同名行 → 取主工段的「全局工位号」（跨生产模式可比较，与 ExecutionSequence/TargetSequence 同尺度）。
    /// 未配置主工段/批次无该生产模式行/该行无主工段 → null。
    /// </summary>
    /// <param name="mainSectionMap">配置表映射：ProcessKey / ProcessName → MainSection（见 IProcessDefinitionService.GetMainSectionMapAsync）</param>
    public static int? ComputeAttentionProcessSectionSequence(
        List<ProcessGroup> pgs,
        string? attentionProcess,
        IReadOnlyDictionary<string, string> mainSectionMap)
    {
        if (pgs.Count == 0)
            return null;
        // 关注值为空 → 无目标
        if (string.IsNullOrEmpty(attentionProcess))
            return null;

        // 主工段以配置表为准（config-driven，替代原「荒管/在制检取检验点、冷轧类取冷轧拔」硬编码）
        if (mainSectionMap == null
            || !mainSectionMap.TryGetValue(attentionProcess, out var mainSection)
            || string.IsNullOrWhiteSpace(mainSection))
        {
            return null;
        }

        // ProcessGroup.ProcessName 存生产模式 Key（存量兼容显示名）→ Key 归一后匹配
        var attentionKey = ProcessKeys.ToKey(attentionProcess) ?? attentionProcess;
        var targetPg = pgs.FirstOrDefault(pg =>
                string.Equals(pg.ProcessName, attentionProcess, StringComparison.OrdinalIgnoreCase))
            ?? pgs.FirstOrDefault(pg =>
                string.Equals(ProcessKeys.ToKey(pg.ProcessName) ?? pg.ProcessName, attentionKey, StringComparison.OrdinalIgnoreCase));

        if (targetPg == null) return null;

        // 主工段在该生产模式行中的全局工位号
        return pgs.BuildGlobalSectionSequenceMap()
            .GetGlobalSectionSequence(targetPg.Id, mainSection);
    }

    /// <summary>
    /// 冷轧排程维度推导 + 小表匹配 + 关注==当前冷轧 + 目标序（G11 关联冷轧排程字段填充，Model B，V5.25+）。
    /// 供 GetPagedAsync/GetAllAsync/PlanAllAsync 三处共用，保证"流转==是"口径一致。
    /// 注意：本层冷轧维度不要求执行工段=冷轧拔（与 G11 主显示口径一致）。
    /// </summary>
    internal static void ComputeColdRollDimensions(
        BatchPlanDto item,
        List<ProcessGroup> pgs,
        IReadOnlyDictionary<string, ColdRollSpecSchedule> scheduleLookup,
        HashSet<string> crKeys)
    {
        var pendingProcess = item.CurrentSectionCompleted == false
            ? item.CurrentGroupName
            : item.NextProcess;
        var pendingPg = pgs.FirstOrDefault(pg => pg.ProcessName == pendingProcess);
        if (pendingPg == null)
        {
            // 未产批次（无待产生产模式）：无排程匹配（_trigger=None），重点兜底仍须填充（与薄表规则(2) 一致）
            ApplyKeyBatchFallback(item, pgs, crKeys);
            FillTargetDisplay(item, pgs);
            return;
        }

        var pendingIdx = pgs.IndexOf(pendingPg);

        // 命中冷轧排程行 ProcessType（AttentionMatchesCurrentCR 判定输入）
        string? matchedCRType = null;

        // 本层冷轧拔工段是否已轧过（V5.35 在轧对齐：本层冷轧拔已完工 → 本层排程要求已完成，转待轧匹配下一冷轧拔层）
        bool curCrPassDone = false;

        // 本层 — 是否冷轧
        if (!string.IsNullOrEmpty(pendingProcess) && crKeys.Contains(ProcessKeys.ToKey(pendingProcess) ?? pendingProcess))
        {
            item.CurrentCR_ProcessType = pendingProcess;
            item.CurrentCR_RollingSpec = pendingPg.ManufacturingSpec;
            if (pendingIdx > 0)
                item.CurrentCR_BilletSpec = pgs[pendingIdx - 1].ManufacturingSpec;
            item.CurrentCR_ProductStatus = ProductStatusHelper.Calculate(
                pendingPg.ProcessName, pendingPg.ManufacturingSpec, item.ManufacturingItem, pgs, item.Specification);

            // 变形序完成（本层冷轧拔工段是否已轧过，V5.32 用户决策）：与 V5.31 IsColdRollPassDone 同口径，
            // 该层无冷轧拔工段 → 默认完成（IsColdRollPassDone 内部返回 true）
            item.CurrentCR_DeformedSeqCompleted = IsColdRollPassDone(pendingPg, pgs, item);

            // 本层冷轧拔工段是否已轧过（V5.35 在轧对齐：本层冷轧拔已完工 → 本层冷轧排程要求已完成，
            // 不在轧匹配本层 CompletionType，转下一冷轧拔层走待轧匹配——与排程侧 BuildAllocationsAsync 本层 diff<0 跳过一致）
            if (!string.IsNullOrEmpty(item.CurrentCR_ProcessType))
            {
                var curPgForPass = pgs.FirstOrDefault(pg => pg.ProcessName == item.CurrentCR_ProcessType);
                curCrPassDone = curPgForPass != null && IsColdRollPassDone(curPgForPass, pgs, item);
            }

            // 在轧要求：仅在批次实际在轧（在轧设备不为空）且本层冷轧拔未完工时匹配本层
            if (item.IsProducing && !curCrPassDone)
            {
                var curKey = $"{item.CurrentCR_ProcessType}|{item.CurrentCR_BilletSpec}|{item.CurrentCR_RollingSpec}|{item.CurrentCR_ProductStatus}";
                if (scheduleLookup.TryGetValue(curKey, out var curSched))
                {
                    item.CR_CompletionType = curSched.CompletionType;
                    matchedCRType = item.CurrentCR_ProcessType;
                }
            }
        }

        // 下层 — 是否冷轧
        if (pendingIdx + 1 < pgs.Count)
        {
            var nextPg = pgs[pendingIdx + 1];
            if (crKeys.Contains(ProcessKeys.ToKey(nextPg.ProcessName) ?? nextPg.ProcessName))
            {
                item.NextCR_ProcessType = nextPg.ProcessName;
                item.NextCR_RollingSpec = nextPg.ManufacturingSpec;
                item.NextCR_BilletSpec = pendingPg.ManufacturingSpec;
                item.NextCR_ProductStatus = ProductStatusHelper.Calculate(
                    nextPg.ProcessName, nextPg.ManufacturingSpec, item.ManufacturingItem, pgs, item.Specification);
            }
        }

        // 下下层 — 是否冷轧
        if (pendingIdx + 2 < pgs.Count)
        {
            var nextNextPg = pgs[pendingIdx + 2];
            if (crKeys.Contains(ProcessKeys.ToKey(nextNextPg.ProcessName) ?? nextNextPg.ProcessName))
            {
                item.NextNextCR_ProcessType = nextNextPg.ProcessName;
                item.NextNextCR_RollingSpec = nextNextPg.ManufacturingSpec;
                item.NextNextCR_BilletSpec = pgs[pendingIdx + 1].ManufacturingSpec;
                item.NextNextCR_ProductStatus = ProductStatusHelper.Calculate(
                    nextNextPg.ProcessName, nextNextPg.ManufacturingSpec, item.ManufacturingItem, pgs, item.Specification);
            }
        }

        // 待轧要求：在轧设备为空 或 本层冷轧拔已完工（V5.35 在轧对齐）时，逐层尝试匹配（本层→下层→下下层）。
        // ⚠️ 规则（V5.34 与冷轧排程 BuildAllocationsAsync 逐层独立一致）：逐层前先判断该层冷轧拔工段是否已轧过——
        //   本层冷轧拔已轧过（当前工段序 > 冷轧拔序，或正处冷轧拔工段且已完工，如本层仅剩检验/酸洗等工段）→
        //   本层不是批次的「下一个冷轧拔层」，跳过；找到的第一个「下一个冷轧拔层」档位对该批次生效 → 停止逐层尝试。
        //   （V5.34 去锁定，用户决策）该层有档位记录但档位不生效（如 Waiting 待料急批次本层设 Urgent 需正常流转）→
        //   不锁定、继续尝试下层——与排程侧每层独立匹配一致（排程侧本层行不匹配、仍会流到下层生效层）。
        // 原因：批次计划侧「本层」=待产生产模式（下一生产模式），但批次的下一冷轧拔由冷轧拔工段位置决定，二者可能不一致
        //   （实证批次366：ColdRoll50 组冷轧拔序6已轧完、剩余仅检验，下一冷轧拔在 ColdRoll30 序14）。
        //   锁定已轧过层会误判"本层档位不生效即不流转"，而排程侧按冷轧拔全局工作序把批次计入 ColdRoll30 → 两侧不一致。
        //   V5.35：本层冷轧拔已完工时即使本层检验/酸洗在轧（PendingEquipment 非空）也走待轧匹配（curCrPassDone=true），
        //   与排程侧一致——本层冷轧排程要求已完成，不在轧匹配本层 CompletionType。
        bool rollMatched = false;
        var rollUrgencyLevel = item.UrgencyLevel;
        var rollIsUrgent = UrgencyLevelKeys.IsUrgent(rollUrgencyLevel);
        var rollIsNormal = item.ProductionFlowProperty == ProductionFlowKeys.Normal;

        if (!string.IsNullOrEmpty(item.CurrentCR_ProcessType)
            && (!item.IsProducing || curCrPassDone))
        {
            // 本层冷轧拔已轧过 → 本层不是下一个冷轧拔层，跳过（待轧看下一冷轧拔层，与排程侧对齐）
            var curPg = pgs.FirstOrDefault(pg => pg.ProcessName == item.CurrentCR_ProcessType);
            if (curPg == null || !IsColdRollPassDone(curPg, pgs, item))
            {
                var curKey = $"{item.CurrentCR_ProcessType}|{item.CurrentCR_BilletSpec}|{item.CurrentCR_RollingSpec}|{item.CurrentCR_ProductStatus}";
                if (scheduleLookup.TryGetValue(curKey, out var curSched))
                {
                    item.CR_RollType = curSched.RollType;
                    item.CR_SchedMachineNo = curSched.MachineNo;
                    // 本层（=下一个冷轧拔层）档位对该批次生效 → 停止逐层尝试（V5.34 去锁定：不生效→继续下层）
                    if (RollTypeMatchesBatch(curSched.RollType, rollUrgencyLevel, rollIsUrgent, rollIsNormal,
                        item.AttentionProcess, item.CurrentCR_ProcessType))
                    {
                        matchedCRType = item.CurrentCR_ProcessType;
                        rollMatched = true;
                    }
                }
            }
        }
        if (!rollMatched && !string.IsNullOrEmpty(item.NextCR_ProcessType)
            && (!item.IsProducing || curCrPassDone))
        {
            var nextPg = pgs.FirstOrDefault(pg => pg.ProcessName == item.NextCR_ProcessType);
            if (nextPg == null || !IsColdRollPassDone(nextPg, pgs, item))
            {
                var nextKey = $"{item.NextCR_ProcessType}|{item.NextCR_BilletSpec}|{item.NextCR_RollingSpec}|{item.NextCR_ProductStatus}";
                if (scheduleLookup.TryGetValue(nextKey, out var nextSched))
                {
                    item.CR_RollType = nextSched.RollType;
                    item.CR_SchedMachineNo = nextSched.MachineNo;
                    // 下层档位对该批次生效 → 停止逐层尝试（V5.34 去锁定：不生效→继续下下层）
                    if (RollTypeMatchesBatch(nextSched.RollType, rollUrgencyLevel, rollIsUrgent, rollIsNormal,
                        item.AttentionProcess, item.NextCR_ProcessType))
                    {
                        matchedCRType = item.NextCR_ProcessType;
                        rollMatched = true;
                    }
                }
            }
        }
        if (!rollMatched && !string.IsNullOrEmpty(item.NextNextCR_ProcessType)
            && (!item.IsProducing || curCrPassDone))
        {
            var nextNextPg = pgs.FirstOrDefault(pg => pg.ProcessName == item.NextNextCR_ProcessType);
            if (nextNextPg == null || !IsColdRollPassDone(nextNextPg, pgs, item))
            {
                var nextNextKey = $"{item.NextNextCR_ProcessType}|{item.NextNextCR_BilletSpec}|{item.NextNextCR_RollingSpec}|{item.NextNextCR_ProductStatus}";
                if (scheduleLookup.TryGetValue(nextNextKey, out var nextNextSched))
                {
                    item.CR_RollType = nextNextSched.RollType;
                    item.CR_SchedMachineNo = nextNextSched.MachineNo;
                    // 下下层档位对该批次生效 → 停止逐层尝试（V5.34 去锁定：最后一层不生效则整体不流转）
                    if (RollTypeMatchesBatch(nextNextSched.RollType, rollUrgencyLevel, rollIsUrgent, rollIsNormal,
                        item.AttentionProcess, item.NextNextCR_ProcessType))
                    {
                        matchedCRType = item.NextNextCR_ProcessType;
                        rollMatched = true;
                    }
                }
            }
        }

        // ====== 关注==当前冷轧（AttentionMatchesCurrentCR，Model B 优先急档判定输入） ======
        if (!string.IsNullOrEmpty(item.AttentionProcess) && !string.IsNullOrEmpty(matchedCRType))
        {
            var attnKey = ProcessKeys.ToKey(item.AttentionProcess) ?? item.AttentionProcess;
            var matchedKey = ProcessKeys.ToKey(matchedCRType) ?? matchedCRType;
            item.AttentionMatchesCurrentCR = string.Equals(attnKey, matchedKey, StringComparison.OrdinalIgnoreCase);
        }

        // ====== 冷轧排程(实时)：批次的「下一个冷轧拔层」规格信息（V5.32 用户决策） ======
        // 取值：本层变形序未完成（null=本层非冷轧/无冷轧拔，按"完成"处理）→ 取本层；
        //   本层已完成 → 下层（有数据取下层，否则下下层）。
        // 与待轧分支「找到第一个冷轧拔未完成的层」口径一致（本层完成时下层/下下层冷轧拔必然未开始）。
        if (item.CurrentCR_DeformedSeqCompleted != false)
        {
            if (!string.IsNullOrEmpty(item.NextCR_ProcessType))
            {
                item.RealTimeCR_ProcessType = item.NextCR_ProcessType;
                item.RealTimeCR_BilletSpec = item.NextCR_BilletSpec;
                item.RealTimeCR_RollingSpec = item.NextCR_RollingSpec;
                item.RealTimeCR_ProductStatus = item.NextCR_ProductStatus;
            }
            else if (!string.IsNullOrEmpty(item.NextNextCR_ProcessType))
            {
                item.RealTimeCR_ProcessType = item.NextNextCR_ProcessType;
                item.RealTimeCR_BilletSpec = item.NextNextCR_BilletSpec;
                item.RealTimeCR_RollingSpec = item.NextNextCR_RollingSpec;
                item.RealTimeCR_ProductStatus = item.NextNextCR_ProductStatus;
            }
        }
        else
        {
            item.RealTimeCR_ProcessType = item.CurrentCR_ProcessType;
            item.RealTimeCR_BilletSpec = item.CurrentCR_BilletSpec;
            item.RealTimeCR_RollingSpec = item.CurrentCR_RollingSpec;
            item.RealTimeCR_ProductStatus = item.CurrentCR_ProductStatus;
        }

        // ====== 目标序（必须在 AttentionMatchesCurrentCR 之后，因为 FlowTarget 的 _trigger 依赖它） ======
        item.TargetSequence = ComputeTargetSequence(pgs, item.FlowTarget, item.FlowCRType);

        // ====== 实时重点兜底（V5.35 用户决策：实时也加重点兜底，与薄表规则(2) 一致） ======
        ApplyKeyBatchFallback(item, pgs, crKeys);

        // ====== 目标生产模式 / 工段 / 执行规格（由目标序反套，三类触发统一口径） ======
        FillTargetDisplay(item, pgs);
    }

    /// <summary>
    /// 实时重点兜底（V5.35 用户决策，与薄表规则(2) 一致）：重点生产批次且冷轧排程未命中（KeyBatchFallback）→
    /// 实时 G11 按关注生产模式兜底流转：执行规格=关注生产模式对应生产模式规格；
    /// 目标序=相应工段序（与薄表 planTargetSequence 一致）。
    /// 须在排程匹配完成后调用（KeyBatchFallback 依赖 _trigger，即 CR_CompletionType/CR_RollType 的排程命中结果）；
    /// 未产批次（pendingPg==null）在 ComputeColdRollDimensions 提前 return 前也调用（此时无排程匹配、_trigger=None）。
    /// </summary>
    private static void ApplyKeyBatchFallback(BatchPlanDto item, List<ProcessGroup> pgs, HashSet<string> crKeys)
    {
        item.IsKeyBatch = ComputeIsKeyBatch(item, crKeys);
        if (item.KeyBatchFallback)
        {
            item.TargetSequence = item.AttentionProcessSectionSequence;
            // 兜底分两档（2026-12-03 用户决策）：后续仍有冷轧/冷拔 → 顺位急；已无 → 优先急
            item.FallbackHasDeformationAhead = HasColdRollAhead(pgs, item.ExecutionSequence);
        }
    }

    /// <summary>
    /// 执行序之后是否仍有冷轧/冷拔工段（仅这两类计入「变形」——与冷轧排程口径一致，
    /// 其它变形〔弯管/打波/打翅〕不走冷轧排程，故不参与）。
    /// 用全局工位号比较（跨生产模式可比较）；执行序为空视为 0（未产 → 全部工段都在后续）。
    /// </summary>
    private static bool HasColdRollAhead(List<ProcessGroup> pgs, int? executionSequence)
    {
        if (pgs.Count == 0) return false;
        var exec = executionSequence ?? 0;
        foreach (var kv in pgs.BuildGlobalSectionSequenceMap())
        {
            if (kv.Key.SectionKey != SectionKeys.ColdRolling && kv.Key.SectionKey != SectionKeys.ColdDraw)
                continue;
            if (kv.Value > exec) return true;
        }
        return false;
    }

    /// <summary>
    /// 目标生产模式 / 工段 / 执行规格（2026-12-03 整组统一）：三类触发（完工冷轧/冷轧/重点兜底）
    /// 一律由最终 <see cref="BatchPlanDto.TargetSequence"/>（全局工位号）反套同一条工位，
    /// 取该工位所属生产模式名、工段 Key、生产模式制造规格 —— 三列同源、绝不会互不自洽。
    /// 须在 <see cref="ApplyKeyBatchFallback"/> 之后调用（兜底会改写 TargetSequence）。
    /// </summary>
    private static void FillTargetDisplay(BatchPlanDto item, List<ProcessGroup> pgs)
    {
        item.TargetProcessType = null;
        item.TargetSection = null;
        item.TargetExecSpec = null;
        if (item.TargetSequence is not int seq || pgs.Count == 0) return;

        var map = pgs.BuildGlobalSectionSequenceMap();
        var hit = map.ResolveByGlobalSequence(seq);
        if (hit == null) return; // 目标序越界（正常不应出现：目标序均取批次自带工位的全局号）

        var pg = pgs.FirstOrDefault(p => p.Id == hit.Value.ProcessGroupId);
        if (pg == null) return;

        item.TargetProcessType = pg.ProcessName;
        item.TargetSection = hit.Value.SectionKey;
        item.TargetExecSpec = pg.ManufacturingSpec;
    }

    /// <summary>
    /// 待轧要求档位是否对批次生效（与冷轧排程 MatchesScheduleType / BatchPlanDto._trigger 档位语义一致，Model B）：
    /// All/Subsequent=全量；CrOnly=优先急(正常流转∧关注==该冷轧层)；Urgent/Partial1=优先急/顺位急(正常流转)；
    /// Partial2=A+急/A急(IsUrgent)；Partial3=A+急/A急 或 B顺；None/未知/无排程记录=不生效。
    /// </summary>
    private static bool RollTypeMatchesBatch(
        string? rollType, string? urgencyLevel, bool isUrgent, bool isNormal,
        string? attentionProcess, string? layerProcessType)
    {
        bool attentionMatchesThisLayer = false;
        if (!string.IsNullOrEmpty(attentionProcess) && !string.IsNullOrEmpty(layerProcessType))
        {
            var attnKey = ProcessKeys.ToKey(attentionProcess) ?? attentionProcess;
            var layerKey = ProcessKeys.ToKey(layerProcessType) ?? layerProcessType;
            attentionMatchesThisLayer = string.Equals(attnKey, layerKey, StringComparison.OrdinalIgnoreCase);
        }
        return rollType switch
        {
            "All" or "Subsequent" => true,
            "CrOnly" => isUrgent && isNormal && attentionMatchesThisLayer,
            "Urgent" or "Partial1" => isUrgent && isNormal,
            "Partial2" => isUrgent,
            "Partial3" => isUrgent || urgencyLevel == UrgencyLevelKeys.BOrder,
            _ => false,
        };
    }

    /// <summary>
    /// 批次是否已轧过某冷轧层的冷轧拔工段（与冷轧排程 BuildAllocationsAsync「工作序对比」口径一致，V5.31）：
    /// 该层无冷轧拔工段 / 层在当前生产模式之前 / 当前组内已越过冷轧拔工段（当前工段序 &gt; 冷轧拔序，
    /// 或正处冷轧拔工段且已完工）/ 当前生产模式无工段（组已整体完成）→ 已轧过。
    /// 已轧过的层不是批次的「下一个冷轧拔层」，待轧不应锁定它（待轧应看下一冷轧拔层）。
    /// </summary>
    private static bool IsColdRollPassDone(ProcessGroup layerPg, List<ProcessGroup> pgs, BatchPlanDto item)
    {
        if (!layerPg.ColdRolling.HasValue)
            return true; // 该层无冷轧拔工段 → 排程侧 targetGlobalExecSeq&lt;=0 continue，视为已过

        var currentPg = pgs.FirstOrDefault(pg => pg.ProcessName == item.CurrentGroupName);
        if (currentPg == null)
            return false; // 未投产（无当前生产模式）→ 尚未轧任何冷轧层

        if (layerPg.SequenceNumber < currentPg.SequenceNumber)
            return true; // 层在当前生产模式之前 → 本组已整体完成，冷轧拔已轧过

        if (layerPg.SequenceNumber > currentPg.SequenceNumber)
            return false; // 层在当前生产模式之后 → 未到

        // 层 == 当前生产模式：比较当前工段在组内执行序与冷轧拔工段序
        if (string.IsNullOrEmpty(item.CurrentSectionName))
            return true; // 当前组无工段 → 本组已全部完成，冷轧拔已轧过

        var currentSeq = layerPg.GetSectionSequence(item.CurrentSectionName);
        if (!currentSeq.HasValue)
            return false; // 找不到当前工段序 → 保守视为未轧过（不跳过该层）

        if (currentSeq.Value > layerPg.ColdRolling.Value)
            return true; // 当前工段在冷轧拔之后（如酸洗/检验）→ 冷轧拔已轧过

        if (currentSeq.Value == layerPg.ColdRolling.Value)
            return item.CurrentSectionCompleted == true; // 正处冷轧拔工段：完工=已轧过，未完工=在轧（未轧过）

        return false; // 当前工段在冷轧拔之前 → 冷轧拔未轧过
    }

    /// <summary>
    /// 计算批次待执行生产模式对应的产类（荒管/在制/成品，英文 Key）。
    /// 参照 SectionProductionStatusService：待执行生产模式名 → 组内首生产模式制造规格 → ProductStatusHelper.Calculate。
    /// 供荒管检/在制检 Tab 按产类区分（产类需批次全部生产模式，SQL 不可翻译，须内存计算）。
    /// </summary>
    internal static string ComputePendingProductStatus(
        string? pendingProcess, OrderMatch? manufacturingItem, List<ProcessGroup> pgs, string? specification)
    {
        if (string.IsNullOrEmpty(pendingProcess) || pgs == null || pgs.Count == 0)
            return ProductStatuses.InProgress;

        var groupKey = ProcessKeys.ToKey(pendingProcess) ?? pendingProcess;
        var pgByKey = pgs
            .GroupBy(pg => ProcessKeys.ToKey(pg.ProcessName) ?? pg.ProcessName)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var spec = pgByKey.TryGetValue(groupKey, out var pg) ? pg.ManufacturingSpec : null;
        return ProductStatusHelper.Calculate(groupKey, spec, manufacturingItem, pgs, specification);
    }

    /// 重点生产批次判定（G4 工单计划组，GetPagedAsync 与 GetAllAsync 共用，防双路径漂移）：
    /// 前置条件：紧急级别 A+急/A急 + 生产流转性==正常。
    /// 关注生产模式非空 + 执行序缺省时未产批次（无当前生产模式）视为执行序 0（尚未开始执行）纳入比较；
    ///   冷轧类（含三辊冷轧/冷拔）ExecutionSequence &lt; AttentionProcessSectionSequence + 1；
    ///   其他（荒管/在制检）ExecutionSequence &lt; AttentionProcessSectionSequence。
    /// </summary>
    internal static bool ComputeIsKeyBatch(BatchPlanDto item, HashSet<string> crKeys)
    {
        if (item.UrgencyLevel is not (UrgencyLevelKeys.APlusUrgent or UrgencyLevelKeys.AUrgent)
            || item.ProductionFlowProperty != ProductionFlowKeys.Normal)
            return false;

        if (string.IsNullOrEmpty(item.AttentionProcess))
            return false;

        // 执行序：未产批次（无当前生产模式）视为执行序 0（尚未开始执行），纳入比较
        var execSeq = item.ExecutionSequence;
        if (execSeq == null && string.IsNullOrEmpty(item.CurrentGroupName))
            execSeq = 0;

        if (!execSeq.HasValue || !item.AttentionProcessSectionSequence.HasValue)
            return false;

        if (crKeys.Contains(ProcessKeys.ToKey(item.AttentionProcess) ?? item.AttentionProcess))
            return execSeq.Value < item.AttentionProcessSectionSequence.Value + 1;
        return execSeq.Value < item.AttentionProcessSectionSequence.Value;
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        // 口径：只要不是"已完成"即计入（含成检批次），覆盖生产执行计划的全部未完成批次
        var batchQuery = _context.ProductionBatches.AsNoTracking()
            .Where(b => b.Status != BatchStatus.Completed);

        var summaryQuery = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();
        var workOrderQuery = _context.Set<MES.Data.Entities.WorkOrder.WorkOrder>().AsNoTracking();

        var q = from b in batchQuery
                join wo in workOrderQuery on b.WorkOrderNo equals wo.WorkOrderNo into woj
                from wo in woj.DefaultIfEmpty()
                join s in summaryQuery on b.WorkOrderNo equals s.WorkOrderNo into sj
                from s in sj.DefaultIfEmpty()
                where s == null || !s.IsPaused // 工单暂停（IsPaused）批次排除，与主列表口径一致
                select new
                {
                    b.ProductionBatchNo,
                    b.TagNo,
                    b.PlantGrade,
                    b.WorkOrderNo,
                    b.Salesman,
                    b.DeliveryState,
                    b.Specification,
                    b.LengthStatus,
                    b.ProductionType,
                    b.ManufacturingItem,
                    b.ManufacturingStatus,
                    SalesOrderNo = wo != null ? wo.SalesOrderNo : null,
                    CustomerShortName = wo != null ? wo.CustomerShortName : null,
                    b.CurrentGroupName,
                    b.CurrentSectionName,
                    b.NextProcess,
                    b.NextSectionName,
                    UrgencyLevel = s != null ? s.UrgencyLevel : null,
                    // 筛选上下文：与主列表一致，summary 关注状态 5 档映射到排程 4 档
                    ScheduleStage = s != null
                        ? (s.ScheduleStage == 0 || s.ScheduleStage == 1 ? 0
                            : s.ScheduleStage == 2 ? 1
                            : s.ScheduleStage == 3 ? 2
                            : s.ScheduleStage == 4 ? 3
                            : s.ScheduleStage)
                        : (int?)null,
                    AttentionProcess = s != null ? s.ProductionAttentionProcess : null,
                    ProductionFlowProperty = s != null ? s.ProductionFlowProperty : (b.WorkOrderNo == WorkOrderNoSentinel.NotWorkOrder ? ProductionFlowKeys.Skip : ProductionFlowKeys.Doubt),
                };

        var all = await q.ToListAsync();

        return new Dictionary<string, List<string>>
        {
            ["ProductionBatchNo"] = all.Select(x => x.ProductionBatchNo).Distinct().OrderBy(x => x).ToList(),
            ["TagNo"] = all.Where(x => x.TagNo != null).Select(x => x.TagNo!).Distinct().OrderBy(x => x).ToList(),
            ["PlantGrade"] = all.Select(x => x.PlantGrade).Distinct().OrderBy(x => x).ToList(),
            ["WorkOrderNo"] = all.Select(x => x.WorkOrderNo).Distinct().OrderBy(x => x).ToList(),
            ["SalesOrderNo"] = all.Where(x => x.SalesOrderNo != null).Select(x => x.SalesOrderNo!).Distinct().OrderBy(x => x).ToList(),
            ["CustomerShortName"] = all.Where(x => x.CustomerShortName != null).Select(x => x.CustomerShortName!).Distinct().OrderBy(x => x).ToList(),
            ["Salesman"] = all.Where(x => x.Salesman != null).Select(x => x.Salesman!).Distinct().OrderBy(x => x).ToList(),
            ["DeliveryState"] = all.Where(x => x.DeliveryState != null).Select(x => x.DeliveryState!).Distinct().OrderBy(x => x).ToList(),
            ["Specification"] = all.Select(x => x.Specification).Distinct().OrderBy(x => x).ToList(),
            ["LengthStatus"] = all.Where(x => x.LengthStatus != null).Select(x => x.LengthStatus!).Distinct().OrderBy(x => x).ToList(),
            ["ProductionType"] = all.Where(x => x.ProductionType != null).Select(x => x.ProductionType!).Distinct().OrderBy(x => x).ToList(),
            ["ManufacturingItem"] = all.Select(x => x.ManufacturingItem.ToString()).Distinct().OrderBy(x => x).ToList(),
            ["ManufacturingStatus"] = all.Where(x => x.ManufacturingStatus != null).Select(x => x.ManufacturingStatus!).Distinct().OrderBy(x => x).ToList(),
            ["CurrentGroupName"] = all.Where(x => x.CurrentGroupName != null).Select(x => x.CurrentGroupName!).Distinct().OrderBy(x => x).ToList(),
            ["CurrentSectionName"] = all.Where(x => x.CurrentSectionName != null).Select(x => x.CurrentSectionName!).Distinct().OrderBy(x => x).ToList(),
            ["NextProcess"] = all.Where(x => x.NextProcess != null).Select(x => x.NextProcess!).Distinct().OrderBy(x => x).ToList(),
            ["NextSectionName"] = all.Where(x => x.NextSectionName != null).Select(x => x.NextSectionName!).Distinct().OrderBy(x => x).ToList(),
            ["UrgencyLevel"] = all.Where(x => x.UrgencyLevel != null).Select(x => x.UrgencyLevel!).Distinct().OrderBy(x => x).ToList(),
            ["ScheduleStage"] = all.Select(x => x.WorkOrderNo == WorkOrderNoSentinel.NotWorkOrder ? "-2" : (x.ScheduleStage.HasValue ? x.ScheduleStage!.Value.ToString() : null))
                .Where(x => x != null).Distinct().OrderBy(x => x).ToList()!,
            ["AttentionProcess"] = all.Where(x => x.AttentionProcess != null).Select(x => x.AttentionProcess!).Distinct().OrderBy(x => x).ToList(),
            ["ProductionFlowProperty"] = all.Where(x => x.ProductionFlowProperty != null).Select(x => x.ProductionFlowProperty!).Distinct().OrderBy(x => x).ToList(),
        };
    }

    private static IQueryable<BatchPlanDto> ApplySorting(
        IQueryable<BatchPlanDto> query, string? sortBy, bool isDescending)
    {
        return string.IsNullOrWhiteSpace(sortBy)
            ? query.OrderByDescending(x => x.ProductionBatchNo)
            : query.ApplySort(sortBy, isDescending);
    }

    /// <summary>打印选中行（Mode A：前端已准备数据）</summary>
    public Task<byte[]> PrintFileAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        var pdfBytes = BatchPlanPrintHelper.GeneratePdf(title, items, columns);
        return Task.FromResult(pdfBytes);
    }
}
