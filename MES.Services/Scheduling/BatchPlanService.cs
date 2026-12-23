using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Scheduling;
using MES.Core.Interfaces.Scheduling;
using MES.Data;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Scheduling;
using MES.Services.Extensions;
using MES.Services.Helpers;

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
    /// 生产模式名归一为稳定 Key（配置表别名映射优先，兜底 ProcessKeys 旧映射）；空值返回空串。
    /// ProcessGroup.ProcessName / ProductionBatch.CurrentGroupName / NextProcess 历史上混存英文 Key 与配置表显示名
    /// （如 "ColdRoll50" 与 "LG50"），比较前一律先归一，避免直接字符串比较失配。
    /// </summary>
    internal static string NormalizeProcessKey(string? value, IReadOnlyDictionary<string, string>? processAliasMap)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var v = value.Trim();
        if (processAliasMap != null && processAliasMap.TryGetValue(v, out var key) && !string.IsNullOrEmpty(key))
            return key;
        return ProcessKeys.ToKey(v) ?? v;
    }

    private static bool ProcessKeyEquals(string? a, string? b, IReadOnlyDictionary<string, string>? processAliasMap)
        => string.Equals(
            NormalizeProcessKey(a, processAliasMap),
            NormalizeProcessKey(b, processAliasMap),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 求「待产工段（下一工段）所属生产模式的 ProcessName」。
    /// <para>
    /// 依据：批次当前工段在全局工位序中的位置 + 1 反查所属生产模式（与生产记录里 NextSectionName 的口径一致）。
    /// 不能用 ProductionBatch.NextProcess —— 它已改为「序号严格 +1 的下一生产模式」，不是「下一工段所在生产模式」。
    /// 同一工段可能出现在多个生产模式中（如「表检」），仅按工段名取首个会错配，故必须按全局位置定位。
    /// </para>
    /// </summary>
    internal static string? ResolveOwningModeOfNextSection(
        List<ProcessGroup> pgs, string? currentGroupName, string? currentSectionName, string? nextSectionName,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        if (pgs == null || pgs.Count == 0) return null;

        var currentPg = pgs.FirstOrDefault(pg =>
            ProcessKeyEquals(pg.ProcessName, currentGroupName, processAliasMap));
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

    public async Task<List<BatchPlanDto>> GetAllAsync(string? sectionTab)
        => await GetAllByTabsAsync(string.IsNullOrEmpty(sectionTab) ? null : new[] { sectionTab });

    public async Task<List<BatchPlanDto>> GetAllByTabsAsync(IReadOnlyCollection<string>? sectionTabs)
    {
        var tabs = NormalizeSectionTabs(sectionTabs);
        var load = await LoadPlanItemsAsync(tabs, deriveDimensions: true);
        return load.Items;
    }

    public async Task<List<UrgentBatchBoardDto>> GetUrgentBatchBoardAsync()
    {
        // 复用生产执行计划取数口径（已排除已完成批次），再筛选抢单=是且非工单暂停
        var load = await LoadPlanItemsAsync(new List<string>(), deriveDimensions: true);
        // 下一工段排序序位：取「系统参数 → 结构-工段」的显示顺序（StandardWorkDays.DisplayOrder）；
        // 配置缺失时按 SectionKeys.All 规范序兜底（偏移 100000 排在已配置项之后）；
        // 无下一工段 / 哨兵"-" / 未知 → int.MaxValue 排最后
        var displayOrderMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in await _context.StandardWorkDays.AsNoTracking()
                     .Where(w => w.SectionKey != null && w.SectionKey != "")
                     .Select(w => new { w.SectionKey, w.DisplayOrder })
                     .ToListAsync())
        {
            if (!string.IsNullOrEmpty(row.SectionKey))
                displayOrderMap[row.SectionKey!] = row.DisplayOrder;
        }
        var sectionOrder = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int idx = 0; idx < SectionKeys.All.Length; idx++) sectionOrder[SectionKeys.All[idx]] = idx;
        int GetNextSectionOrder(string? nextSectionName)
        {
            if (string.IsNullOrWhiteSpace(nextSectionName) || nextSectionName == "-") return int.MaxValue;
            var key = SectionKeys.ToKey(nextSectionName);
            if (key != null && displayOrderMap.TryGetValue(key, out var order)) return order;
            if (displayOrderMap.TryGetValue(nextSectionName.Trim(), out order)) return order;
            return key != null && sectionOrder.TryGetValue(key, out var fallback) ? 100000 + fallback : int.MaxValue;
        }
        return load.Items
            .Where(i => i.IsGrabOrder && !i.IsPaused)
            // 排序：下一工段（按「结构-工段」显示顺序 DisplayOrder，面向各生产/检验工段关注视角；无下一工段排最后）
            //     → 当前道次（生产模式文本）→ 关联工单号 → 生产批号兜底
            .OrderBy(i => GetNextSectionOrder(i.NextSectionName))
            .ThenBy(i => i.CurrentGroupName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.WorkOrderNo ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.ProductionBatchNo ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Select(i => new UrgentBatchBoardDto
            {
                ProductionBatchNo = i.ProductionBatchNo,
                WorkOrderNo = i.WorkOrderNo,
                CurrentExecDate = i.CurrentExecDate,
                CurrentGroupName = i.CurrentGroupName,
                CurrentSpec = i.CurrentSpec,
                CurrentSectionName = i.CurrentSectionName,
                CurrentSectionCompleted = i.CurrentSectionCompleted,
                CurrentOutsource = i.CurrentOutsource,
                CurrentEquipmentName = i.CurrentEquipmentName,
                NextSectionName = i.NextSectionName,
                PlanFlowCRType = i.PlanFlowCRType,
                PlanFlowSection = i.PlanFlowSection,
                PlanCompletionGoal = i.PlanCompletionGoal,
                SequenceDiff = i.SequenceDiff,
                LastRecordTime = i.LastRecordTime,
            })
            .ToList();
    }

    public async Task<Dictionary<string, int>> GetPlanFlowLevelMapAsync()
    {
        // 复用生产执行计划取数口径（含已完成批次排除、薄表缺失时三规则自动兜底）
        var load = await LoadPlanItemsAsync(new List<string>(), deriveDimensions: true);
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in load.Items)
        {
            if (string.IsNullOrWhiteSpace(item.ProductionBatchNo)) continue;
            map[item.ProductionBatchNo.Trim()] = item.PlanFlowLevel;
        }
        return map;
    }

    public async Task<Dictionary<string, int>> GetSectionTabCountsAsync()
    {
        var (tabs, _, _, _, coldRollKeys) = await BuildSectionTabOptionsAsync();
        var processAliasMap = await _processDefService.GetProcessKeyAliasMapAsync();
        // 一次全量取数（与「全部」同量），逐 Tab 内存判定计数——避免每个 Tab 各查一次数据库
        var load = await LoadPlanItemsAsync(new List<string>(), deriveDimensions: false);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var tab in tabs)
        {
            counts[tab.Key] = load.Items.Count(item =>
            {
                load.PgLookup.TryGetValue(item.BatchId, out var pgs);
                return MatchesSectionTab(item, tab.Key, pgs, coldRollKeys, processAliasMap);
            });
        }
        return counts;
    }

    /// <summary>本次规划加载结果：DTO 行 + 批次生产模式查表（计数端点复用）。</summary>
    private sealed class PlanLoadResult
    {
        public List<BatchPlanDto> Items { get; init; } = new();
        public Dictionary<int, List<ProcessGroup>> PgLookup { get; init; } = new();
    }

    /// <summary>多值 Tab 归一：中文→稳定 Key、去空白、忽略大小写去重。</summary>
    private static List<string> NormalizeSectionTabs(IReadOnlyCollection<string>? sectionTabs)
    {
        var result = new List<string>();
        if (sectionTabs == null) return result;
        foreach (var raw in sectionTabs)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var key = NormalizeSectionTab(raw.Trim());
            if (string.IsNullOrEmpty(key)) continue;
            if (!result.Contains(key, StringComparer.OrdinalIgnoreCase))
                result.Add(key);
        }
        return result;
    }

    /// <summary>
    /// 单条批次是否命中指定工段 Tab（与 GetAllAsync 既有筛选口径逐条对齐）：
    /// 冷轧拔 = 在产（当前工段冷轧/冷拔且当前生产模式归属该 Tab）/ 待产（下一工段所属生产模式归属该 Tab）；
    /// 表检固定档 = 待在产执行工段为表检且产类匹配；普通工段 = 当前/下一工段精确等于 Key 或中文名。
    /// </summary>
    private static bool MatchesSectionTab(BatchPlanDto item, string tab, List<ProcessGroup>? pgs, HashSet<string> coldRollKeys,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        // 表检固定档（荒管/在制/成品）：按「待执行生产模式」计算产类
        if (tab == BatchPlanSectionTabs.RoughTubeInspection
            || tab == BatchPlanSectionTabs.InProcessInspection
            || tab == BatchPlanSectionTabs.FinishedInspection)
        {
            if (pgs == null || pgs.Count == 0) return false;
            var onCurrent = item.CurrentSectionCompleted == false;
            var candidateSection = onCurrent ? item.CurrentSectionName : item.NextSectionName;
            if (!string.Equals(candidateSection, SectionKeys.Inspection, StringComparison.OrdinalIgnoreCase))
                return false;
            var expectedStatus = tab == BatchPlanSectionTabs.RoughTubeInspection ? ProductStatuses.RoughTube
                : tab == BatchPlanSectionTabs.FinishedInspection ? ProductStatuses.Finished
                : ProductStatuses.InProgress;
            var pendingProcess = onCurrent
                ? item.CurrentGroupName
                : ResolveOwningModeOfNextSection(pgs, item.CurrentGroupName, item.CurrentSectionName, item.NextSectionName, processAliasMap);
            return ComputePendingProductStatus(pendingProcess, item.ManufacturingItem, pgs, item.Specification, processAliasMap) == expectedStatus;
        }

        // 冷轧/冷拔类：按生产模式归属（与 SQL 分支一致，无生产模式行的批次不计）
        if (coldRollKeys.Contains(tab))
        {
            if (pgs == null || pgs.Count == 0) return false;
            if (item.CurrentSectionCompleted == false)
            {
                var isColdSection = string.Equals(item.CurrentSectionName, SectionKeys.ColdRolling, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.CurrentSectionName, SectionKeys.ColdDraw, StringComparison.OrdinalIgnoreCase);
                return isColdSection && item.CurrentGroupName != null
                    && string.Equals(NormalizeProcessKey(item.CurrentGroupName, processAliasMap), tab, StringComparison.OrdinalIgnoreCase);
            }
            var owningMode = ResolveOwningModeOfNextSection(pgs, item.CurrentGroupName, item.CurrentSectionName, item.NextSectionName, processAliasMap);
            return owningMode != null && string.Equals(
                NormalizeProcessKey(owningMode, processAliasMap), tab, StringComparison.OrdinalIgnoreCase);
        }

        // 普通工段：当前（未完成）或下一工段精确等于 Tab 的 Key / 中文名
        var candidate = item.CurrentSectionCompleted == false ? item.CurrentSectionName : item.NextSectionName;
        if (candidate == null) return false;
        if (string.Equals(candidate, tab, StringComparison.OrdinalIgnoreCase)) return true;
        var tabChinese = SectionKeys.ToChinese(tab);
        return !string.IsNullOrEmpty(tabChinese) && string.Equals(candidate, tabChinese, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 加载批次计划行（SQL 粗过滤 → DTO 投影 → 生产模式内存精过滤），可选执行冷轧排程维度推导。
    /// </summary>
    private async Task<PlanLoadResult> LoadPlanItemsAsync(List<string> tabs, bool deriveDimensions)
    {
        var crKeys = await _processDefService.GetColdRollOrDrawKeysAsync();
        var mainSectionMap = await _processDefService.GetMainSectionMapAsync();
        var processAliasMap = await _processDefService.GetProcessKeyAliasMapAsync();
        // 口径：只要不是"已完成"即计入（含成检批次），覆盖生产执行计划的全部未完成批次
        var batchQuery = _context.ProductionBatches.AsNoTracking()
            .Where(b => b.Status != BatchStatus.Completed);

        var summaryQuery = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();
        var planQuery = _context.Set<WorkOrderPlan>().AsNoTracking();
        var batchPlanQuery = _context.Set<BatchPlanSchedule>().AsNoTracking();
        var coldPlanQuery = _context.Set<BatchColdRollPlan>().AsNoTracking();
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
                     join cp in coldPlanQuery on b.Id equals cp.BatchId into cpj
                     from cp in cpj.DefaultIfEmpty()
                     select new { b, wo, s, plan, bp, cp };

        // ========== 工段筛选（多选并集：SQL 只做粗过滤，精确归属 ToList 后由 MatchesSectionTab 内存判定） ==========
        if (tabs.Count > 0)
        {
            // 冷轧/冷拔与表检固定档均按工段粗过滤（同一工段可能出现在多生产模式，精确归属需生产模式行）；
            // 普通工段按 Key/中文名精确 IN 过滤（避免 "定尺"→"CutToLength" 子串误匹配 "EndCutting"）。
            var currentKeys = new List<string>();
            var nextKeys = new List<string>();
            foreach (var tab in tabs)
            {
                if (crKeys.Contains(tab))
                {
                    currentKeys.Add(SectionKeys.ColdRolling);
                    currentKeys.Add(SectionKeys.ColdDraw);
                    nextKeys.Add(SectionKeys.ColdRolling);
                    nextKeys.Add(SectionKeys.ColdDraw);
                }
                else if (tab == BatchPlanSectionTabs.RoughTubeInspection
                         || tab == BatchPlanSectionTabs.InProcessInspection
                         || tab == BatchPlanSectionTabs.FinishedInspection)
                {
                    currentKeys.Add(SectionKeys.Inspection);
                    nextKeys.Add(SectionKeys.Inspection);
                }
                else
                {
                    currentKeys.Add(tab);
                    nextKeys.Add(tab);
                    var tabCn = SectionKeys.ToChinese(tab);
                    if (!string.IsNullOrEmpty(tabCn) && !string.Equals(tabCn, tab, StringComparison.OrdinalIgnoreCase))
                    {
                        currentKeys.Add(tabCn);
                        nextKeys.Add(tabCn);
                    }
                }
            }
            currentKeys = currentKeys.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            nextKeys = nextKeys.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            joined = joined.Where(x =>
                (x.b.CurrentSectionCompleted == false &&
                 x.b.CurrentSectionName != null && currentKeys.Contains(x.b.CurrentSectionName)) ||
                (x.b.CurrentSectionCompleted != false &&
                 x.b.NextSectionName != null && nextKeys.Contains(x.b.NextSectionName)));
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

            // 批次计划薄表（暂停批次照常显示三规则算出的流转/目标，不做读时覆盖）
            PlanIsPaused = x.bp != null && x.bp.IsPaused,
            PlanIsFlow = x.bp != null && x.bp.IsFlow,
            PlanFlowLevel = x.bp != null ? x.bp.FlowLevel : 5,
            PlanFlowSection = x.bp != null ? x.bp.FlowSection : null,
            PlanFlowCRType = x.bp != null ? x.bp.FlowCRType : null,
            PlanOuterDiameterSpan = x.bp != null ? x.bp.PlanOuterDiameterSpan : null,
            PlanFlowExecSpec = x.bp != null ? x.bp.FlowExecSpec : null,
            PlanExecutionSequence = x.bp != null ? x.bp.ExecutionSequence : null,
            PlanTargetSequence = x.bp != null ? x.bp.TargetSequence : null,
            PlanCompletionGoal = x.bp != null ? x.bp.CompletionGoal : null,
            IsGrabOrder = x.bp != null && x.bp.IsGrabOrder,
            PlanRemark = x.bp != null ? x.bp.PlanRemark : null,
            PlanIsManualAdjusted = x.bp != null && x.bp.IsManualAdjusted,
            PlanHasRecord = x.bp != null,

            // G11「关联冷轧排程」薄表快照（BatchColdRollPlan）：有行 → 优先取快照，无行实时算兜底
            ColdPlanRowLoaded = x.cp != null,
            ColdPlanIsFlow = x.cp != null && x.cp.IsFlow,
            ColdPlanScheduleTier = x.cp != null ? x.cp.ScheduleTier : 6,
            ColdPlanTargetProcessType = x.cp != null ? x.cp.TargetProcessType : null,
            ColdPlanTargetSection = x.cp != null ? x.cp.TargetSection : null,
            ColdPlanTargetExecSpec = x.cp != null ? x.cp.TargetExecSpec : null,
            ColdPlanTargetSequence = x.cp != null ? x.cp.TargetSequence : null,
            ColdPlanCompletionGoal = x.cp != null ? x.cp.CompletionGoal : null,
            ColdPlanOuterDiameterSpan = x.cp != null ? x.cp.OuterDiameterSpan : null,
        });

        var items = await q.ToListAsync();
        var pgLookup = new Dictionary<int, List<ProcessGroup>>();

        // ========== 生产模式内存精过滤 + 冷轧排程维度推导 + 小表匹配 ==========
        if (items.Count > 0)
        {
            var batchIds = items.Select(i => i.BatchId).Distinct().ToList();
            var allPgs = await _context.Set<ProcessGroup>()
                .AsNoTracking()
                .Where(pg => batchIds.Contains(pg.ProductionBatchId))
                .OrderBy(pg => pg.ProductionBatchId)
                .ThenBy(pg => pg.SequenceNumber)
                .ToListAsync();
            pgLookup = allPgs.GroupBy(pg => pg.ProductionBatchId)
                .ToDictionary(g => g.Key, g => g.ToList());

            // 多选并集精过滤：SQL 只做粗过滤，此处按各 Tab 精确口径取并集（同一批次命中多个 Tab 只保留一次）
            if (tabs.Count > 0)
            {
                items = items.Where(i =>
                {
                    pgLookup.TryGetValue(i.BatchId, out var itemPgs);
                    return tabs.Any(t => MatchesSectionTab(i, t, itemPgs, crKeys, processAliasMap));
                }).ToList();
            }

            if (deriveDimensions)
            {
                var scheduleAll = await _context.ColdRollSpecSchedules
                    .AsNoTracking()
                    .ToListAsync();
                var scheduleLookup = scheduleAll.ToDictionary(
                    s => $"{s.ProcessType}|{s.BilletSpec}|{s.RollingSpec}|{s.ProductStatus}",
                    StringComparer.OrdinalIgnoreCase);

                foreach (var item in items)
                {
                    // ====== 重点生产批次判定（未产批次也纳入；ComputeIsKeyBatch 统一出口，防漂移） ======
                    // 执行序：取当前工段的「全局工位号」（跨生产模式可比较；无生产模式/未产批次保持 null，ComputeIsKeyBatch 内视为 0）
                    pgLookup.TryGetValue(item.BatchId, out var pgs);
                    if (pgs != null)
                    {
                        var currentPgForSeq = pgs.FirstOrDefault(pg =>
                            ProcessKeyEquals(pg.ProcessName, item.CurrentGroupName, processAliasMap));
                        if (currentPgForSeq == null)
                        {
                            item.ExecutionSequence = null;
                        }
                        else
                        {
                            // 半档：工段完工=是→N，=否（生产中）→N-0.5；未产/无当前生产模式保持 null
                            var execSeq = pgs.BuildGlobalSectionSequenceMap()
                                .GetGlobalSectionSequence(currentPgForSeq.Id, item.CurrentSectionName);
                            item.ExecutionSequence = execSeq is int s
                                ? (item.CurrentSectionCompleted == false ? s - 0.5m : s)
                                : null;
                        }
                    }

                    // 相应工段序：根据关注生产模式从 ProcessGroups 推导（未产/无当前生产模式批次同样计算）
                    if (pgs != null && pgs.Count > 0)
                    {
                        item.AttentionProcessSectionSequence = ComputeAttentionProcessSectionSequence(pgs, item.AttentionProcess, mainSectionMap, processAliasMap);
                    }
                    item.IsKeyBatch = ComputeIsKeyBatch(item, crKeys, processAliasMap);

                    // ====== 冷轧排程维度推导 + 小表匹配（依赖当前生产模式，未产/无生产模式批次不参与） ======
                    if (pgs != null && pgs.Count > 0)
                    {
                        // 生产计划组「目标道次 / 目标工段」内联下拉候选（该批次实际生产过程）
                        FillPlanTargetOptions(item, pgs);

                        // 冷轧排程维度推导 + 小表匹配 + 关注==当前冷轧 + 目标序（共享方法，与 G11/薄表 PlanAllAsync 口径一致）
                        ComputeColdRollDimensions(item, pgs, scheduleLookup, crKeys, processAliasMap);
                    }

                    // G11 薄表优先：有快照行 → 快照值覆盖目标显示字段（派生中会覆写这 4 项），并置 HasSnapshot 使 getter 优先快照
                    if (item.ColdPlanRowLoaded)
                    {
                        item.ColdPlanHasSnapshot = true;
                        item.TargetSequence = item.ColdPlanTargetSequence;
                        item.TargetProcessType = item.ColdPlanTargetProcessType;
                        item.TargetSection = item.ColdPlanTargetSection;
                        item.TargetExecSpec = item.ColdPlanTargetExecSpec;
                    }

                    // G13「生产计划」薄表无行实时兜底（新批次尚未落入薄表）：复用「计划安排」同一自动规则实时填充 Plan* 字段
                    if (!item.PlanHasRecord)
                    {
                        var auto = BatchPlanScheduleService.AutoPlanFields.From(item, pgs, mainSectionMap, processAliasMap);
                        item.PlanIsFlow = auto.IsFlow;
                        item.PlanFlowLevel = auto.FlowLevel;
                        item.PlanFlowSection = auto.FlowSection;
                        item.PlanFlowCRType = auto.FlowCRType;
                        item.PlanOuterDiameterSpan = auto.OuterDiameterSpan;
                        item.PlanFlowExecSpec = auto.FlowExecSpec;
                        item.PlanTargetSequence = auto.TargetSequence;
                        item.PlanExecutionSequence = auto.ExecutionSequence;
                        item.PlanCompletionGoal = auto.CompletionGoal;
                        item.IsGrabOrder = auto.IsGrabOrder;
                        item.PlanIsPaused = auto.IsPaused;
                        item.PlanRemark = auto.PlanRemark;
                        item.PlanIsManualAdjusted = false;
                    }
                }

                // 延迟时间基准：4 表相关记录最大时间（列表页与急批跟踪看板共用）
                await FillLastRecordTimesAsync(items);
            }
        }

        return new PlanLoadResult { Items = items, PgLookup = pgLookup };
    }

    /// <summary>
    /// 填充「延迟时间」基准 <see cref="BatchPlanDto.LastRecordTime"/>：
    /// 4 表（生产记录 ExecDate / 工段委外 SendOutDate / 检验记录 InspectionDate / 称重 WeighDate）
    /// 中与该批次相关记录的最大时间；无记录保持 null。
    /// </summary>
    private async Task FillLastRecordTimesAsync(List<BatchPlanDto> items)
    {
        if (items.Count == 0) return;
        var maxByBatch = new Dictionary<int, DateTime>();
        var batchIds = items.Select(i => i.BatchId).Distinct().ToList();

        // 分块防 SQL Server 2100 参数上限
        foreach (var chunk in batchIds.Chunk(1000))
        {
            var ids = chunk.ToList();

            var recordTimes = await _context.ProductionRecords.AsNoTracking()
                .Where(x => ids.Contains(x.ProductionBatchId))
                .Select(x => new { x.ProductionBatchId, x.ExecDate })
                .ToListAsync();
            foreach (var r in recordTimes) MergeMax(maxByBatch, r.ProductionBatchId, r.ExecDate);

            var outsourceTimes = await _context.SectionOutsources.AsNoTracking()
                .Where(x => ids.Contains(x.ProductionBatchId))
                .Select(x => new { x.ProductionBatchId, x.SendOutDate })
                .ToListAsync();
            foreach (var r in outsourceTimes) MergeMax(maxByBatch, r.ProductionBatchId, r.SendOutDate);

            var inspectionTimes = await _context.QualityInspectionRecords.AsNoTracking()
                .Where(x => ids.Contains(x.ProductionBatchId))
                .Select(x => new { x.ProductionBatchId, x.InspectionDate })
                .ToListAsync();
            foreach (var r in inspectionTimes) MergeMax(maxByBatch, r.ProductionBatchId, r.InspectionDate);

            var weighingTimes = await _context.BatchWeighings.AsNoTracking()
                .Where(x => ids.Contains(x.ProductionBatchId))
                .Select(x => new { x.ProductionBatchId, x.WeighDate })
                .ToListAsync();
            foreach (var r in weighingTimes) MergeMax(maxByBatch, r.ProductionBatchId, r.WeighDate);
        }

        foreach (var item in items)
        {
            item.LastRecordTime = maxByBatch.TryGetValue(item.BatchId, out var t) ? t : null;
        }
    }

    private static void MergeMax(Dictionary<int, DateTime> dict, int batchId, DateTime time)
    {
        if (!dict.TryGetValue(batchId, out var existing) || time > existing)
            dict[batchId] = time;
    }

    /// <summary>
    /// 近日生产量汇总（实时查询）：已上收至批次执行上下文 <see cref="IProductionSummaryQueryService"/>。
    /// 数据源仅核心表（生产记录 / 委外回收 / 过程检验），本类仅作转发，
    /// 供批次计划页与报表总览沿用原端点，行为不变。
    /// </summary>
    public Task<List<BatchPlanSummaryRowDto>> GetSummaryAsync()
        => _productionSummary.GetRecentSummaryAsync();

    /// <summary>
    /// 目标序（全局工位号口径：跨生产模式可比较）。
    /// 生产模式内工段序号自 2026-10-18 起各自从 1 开始，故跨模式的目标序/执行序/相应工段序
    /// 必须统一换算为 <see cref="ProcessGroupExtensions.BuildGlobalSectionSequenceMap"/> 的全局工位号。
    /// </summary>
    public static int? ComputeTargetSequence(List<ProcessGroup> pgs, string? flowTarget, string? flowCRType,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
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
            FlowTargetKeys.CompletionColdRoll => FindColdRollGlobalSequence(pgs, globalSeqMap, flowCRType, processAliasMap),

            // 冷轧：匹配冷轧类型+工段SectionKeys.ColdRollDraw的全局工位号
            FlowTargetKeys.ColdRoll => FindColdRollGlobalSequence(pgs, globalSeqMap, flowCRType, processAliasMap),

            _ => null,
        };
    }

    /// <summary>匹配生产模式（按冷轧类型）的冷轧拔工段全局工位号；无匹配返回 null。</summary>
    private static int? FindColdRollGlobalSequence(
        List<ProcessGroup> pgs,
        Dictionary<(int ProcessGroupId, string SectionKey), int> globalSeqMap,
        string? flowCRType,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        var pg = pgs.FirstOrDefault(p =>
            ProcessKeyEquals(p.ProcessName, flowCRType, processAliasMap) && p.ColdRolling.HasValue);
        return pg == null ? null : globalSeqMap.GetGlobalSectionSequence(pg.Id, SectionKeys.ColdRolling);
    }

    /// <summary>
    /// 相应工段序：按配置表「生产模式定义」的主工段推导（GetAllAsync/PlanAllAsync 共用）。
    /// 关注生产模式 → 配置表取该模式的主工段（MainSection，SectionKey）→ 在本批次 ProcessGroups 中
    /// 定位该模式的同名行 → 取主工段的「全局工位号」（跨生产模式可比较，与 ExecutionSequence/TargetSequence 同尺度）。
    /// 未配置主工段/批次无该生产模式行/该行无主工段 → null。
    /// </summary>
    /// <param name="pgs">批次生产模式列表</param>
    /// <param name="attentionProcess">关注生产模式名（空则返回 null）</param>
    /// <param name="mainSectionMap">配置表映射：ProcessKey / ProcessName → MainSection（见 IProcessDefinitionService.GetMainSectionMapAsync）</param>
    /// <param name="processAliasMap">生产模式名称别名映射（可空）</param>
    public static int? ComputeAttentionProcessSectionSequence(
        List<ProcessGroup> pgs,
        string? attentionProcess,
        IReadOnlyDictionary<string, string> mainSectionMap,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        if (pgs.Count == 0)
            return null;
        // 关注值为空 → 无目标
        if (string.IsNullOrEmpty(attentionProcess))
            return null;

        // 主工段以配置表为准（config-driven，替代原「荒管/在制检取检验点、冷轧类取冷轧拔」硬编码）
        // 关注值可能为显示名（配置表已双键登记）→ 先直查，未命中再用归一 Key 查
        var attentionKey = NormalizeProcessKey(attentionProcess, processAliasMap);
        if (mainSectionMap == null
            || !(mainSectionMap.TryGetValue(attentionProcess, out var mainSection)
                 || mainSectionMap.TryGetValue(attentionKey, out mainSection))
            || string.IsNullOrWhiteSpace(mainSection))
        {
            return null;
        }

        // ProcessGroup.ProcessName 存生产模式 Key（存量兼容显示名）→ 两端归一后匹配
        var targetPg = pgs.FirstOrDefault(pg =>
                string.Equals(pg.ProcessName, attentionProcess, StringComparison.OrdinalIgnoreCase))
            ?? pgs.FirstOrDefault(pg =>
                string.Equals(NormalizeProcessKey(pg.ProcessName, processAliasMap), attentionKey, StringComparison.OrdinalIgnoreCase));

        if (targetPg == null) return null;

        // 主工段在该生产模式行中的全局工位号
        return pgs.BuildGlobalSectionSequenceMap()
            .GetGlobalSectionSequence(targetPg.Id, mainSection);
    }

    /// <summary>
    /// 生产计划组「目标道次 / 目标工段」内联下拉候选：道次 = 该批次生产模式 ProcessName（按 SequenceNumber 去重有序），
    /// 工段 = 各模式非空工段 Key 列表。
    /// </summary>
    private static void FillPlanTargetOptions(BatchPlanDto item, List<ProcessGroup> pgs)
    {
        var processOptions = new List<string>();
        var sectionOptions = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pg in pgs)
        {
            if (string.IsNullOrWhiteSpace(pg.ProcessName)) continue;
            if (!processOptions.Any(p => string.Equals(p, pg.ProcessName, StringComparison.OrdinalIgnoreCase)))
                processOptions.Add(pg.ProcessName);
            if (!sectionOptions.ContainsKey(pg.ProcessName))
                sectionOptions[pg.ProcessName] = pg.GetNonEmptySectionKeys().Select(s => s.SectionKey).ToList();
        }
        item.PlanTargetProcessOptions = processOptions;
        item.PlanTargetSectionOptionsByProcess = sectionOptions;
    }

    /// <summary>
    /// 冷轧排程维度推导 + 小表匹配 + 关注==当前冷轧 + 目标序（G11 关联冷轧排程字段填充，Model B，V5.25+）。
    /// 供 GetAllAsync/PlanAllAsync 共用，保证"流转==是"口径一致。
    /// 注意：本层冷轧维度不要求执行工段=冷轧拔（与 G11 主显示口径一致）。
    /// </summary>
    internal static void ComputeColdRollDimensions(
        BatchPlanDto item,
        List<ProcessGroup> pgs,
        IReadOnlyDictionary<string, ColdRollSpecSchedule> scheduleLookup,
        HashSet<string> crKeys,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        // 生产模式名两端归一比较（ProcessGroup.ProcessName 存显示名，CurrentGroupName/NextProcess 混存 Key 与显示名）
        string Norm(string? v) => NormalizeProcessKey(v, processAliasMap);

        var pendingProcess = item.CurrentSectionCompleted == false
            ? item.CurrentGroupName
            : item.NextProcess;
        var pendingPg = string.IsNullOrWhiteSpace(pendingProcess)
            ? null
            : pgs.FirstOrDefault(pg => ProcessKeyEquals(pg.ProcessName, pendingProcess, processAliasMap));
        if (pendingPg == null && item.CurrentSectionCompleted != false)
        {
            // NextProcess 为空（存量未回填）或与本批次生产模式不符 → 按当前工段位置 +1 反查待产生产模式
            var fallbackMode = ResolveOwningModeOfNextSection(
                pgs, item.CurrentGroupName, item.CurrentSectionName, item.NextSectionName, processAliasMap);
            if (!string.IsNullOrWhiteSpace(fallbackMode))
            {
                var fallbackPg = pgs.FirstOrDefault(pg => ProcessKeyEquals(pg.ProcessName, fallbackMode, processAliasMap));
                if (fallbackPg != null)
                {
                    pendingProcess = fallbackMode;
                    pendingPg = fallbackPg;
                }
            }
        }
        if (pendingPg == null)
        {
            // 未产批次（无待产生产模式）：无排程匹配（_trigger=None），重点兜底仍须填充（与薄表规则(2) 一致）
            ApplyKeyBatchFallback(item, pgs, crKeys, processAliasMap);
            FillTargetDisplay(item, pgs);
            return;
        }

        var pendingIdx = pgs.IndexOf(pendingPg);

        // 命中冷轧排程行 ProcessType（AttentionMatchesCurrentCR 判定输入）
        string? matchedCRType = null;

        // 本层冷轧拔工段是否已轧过（V5.35 在轧对齐：本层冷轧拔已完工 → 本层排程要求已完成，转待轧匹配下一冷轧拔层）
        bool curCrPassDone = false;

        // 本层 — 是否冷轧
        if (!string.IsNullOrEmpty(pendingProcess) && crKeys.Contains(Norm(pendingProcess)))
        {
            // 命中冷轧排程行 ProcessType 统一取稳定 Key（ColdRollSpecSchedule.ProcessType 以 ProcessKey 为键；ProcessGroup.ProcessName 可能是显示名）
            item.CurrentCR_ProcessType = Norm(pendingPg.ProcessName);
            item.CurrentCR_RollingSpec = pendingPg.ManufacturingSpec;
            if (pendingIdx > 0)
                item.CurrentCR_BilletSpec = pgs[pendingIdx - 1].ManufacturingSpec;
            item.CurrentCR_ProductStatus = ProductStatusHelper.Calculate(
                pendingPg.ProcessName, pendingPg.ManufacturingSpec, item.ManufacturingItem, pgs, item.Specification);

            // 变形序完成（本层冷轧拔工段是否已轧过，V5.32 用户决策）：与 V5.31 IsColdRollPassDone 同口径，
            // 该层无冷轧拔工段 → 默认完成（IsColdRollPassDone 内部返回 true）
            item.CurrentCR_DeformedSeqCompleted = IsColdRollPassDone(pendingPg, pgs, item, processAliasMap);

            // 本层冷轧拔工段是否已轧过（V5.35 在轧对齐：本层冷轧拔已完工 → 本层冷轧排程要求已完成，
            // 不在轧匹配本层 CompletionType，转下一冷轧拔层走待轧匹配——与排程侧 BuildAllocationsAsync 本层 diff<0 跳过一致）
            if (!string.IsNullOrEmpty(item.CurrentCR_ProcessType))
            {
                var curPgForPass = pendingPg;
                curCrPassDone = IsColdRollPassDone(curPgForPass, pgs, item, processAliasMap);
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
            if (crKeys.Contains(Norm(nextPg.ProcessName)))
            {
                item.NextCR_ProcessType = Norm(nextPg.ProcessName);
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
            if (crKeys.Contains(Norm(nextNextPg.ProcessName)))
            {
                item.NextNextCR_ProcessType = Norm(nextNextPg.ProcessName);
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
            var curPg = pgs.FirstOrDefault(pg => ProcessKeyEquals(pg.ProcessName, item.CurrentCR_ProcessType, processAliasMap));
            if (curPg == null || !IsColdRollPassDone(curPg, pgs, item, processAliasMap))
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
            var nextPg = pgs.FirstOrDefault(pg => ProcessKeyEquals(pg.ProcessName, item.NextCR_ProcessType, processAliasMap));
            if (nextPg == null || !IsColdRollPassDone(nextPg, pgs, item, processAliasMap))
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
            var nextNextPg = pgs.FirstOrDefault(pg => ProcessKeyEquals(pg.ProcessName, item.NextNextCR_ProcessType, processAliasMap));
            if (nextNextPg == null || !IsColdRollPassDone(nextNextPg, pgs, item, processAliasMap))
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
            var attnKey = Norm(item.AttentionProcess);
            var matchedKey = Norm(matchedCRType);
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
        // 半档：完工目标=完工→N，=生产中→N-0.5（CompletionGoal 依赖 _trigger/IsFlow，须此时读取）
        item.TargetSequence = ComputeTargetSequence(pgs, item.FlowTarget, item.FlowCRType, processAliasMap);
        if (item.TargetSequence is decimal targetSeq && item.CompletionGoal == false)
            item.TargetSequence = targetSeq - 0.5m;

        // ====== 实时重点兜底（V5.35 用户决策：实时也加重点兜底，与薄表规则(2) 一致） ======
        ApplyKeyBatchFallback(item, pgs, crKeys, processAliasMap);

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
    private static void ApplyKeyBatchFallback(BatchPlanDto item, List<ProcessGroup> pgs, HashSet<string> crKeys,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        item.IsKeyBatch = ComputeIsKeyBatch(item, crKeys, processAliasMap);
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
    private static bool HasColdRollAhead(List<ProcessGroup> pgs, decimal? executionSequence)
    {
        if (pgs.Count == 0) return false;
        var exec = executionSequence ?? 0m;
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
        if (item.TargetSequence is not decimal seqVal || pgs.Count == 0) return;

        // 半档（如 13.5）反套先取基数整数（13.5 → 14）
        var seq = (int)Math.Ceiling(seqVal);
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
        => ScheduleTierMatcher.Matches(
            rollType, isUrgent, isNormal,
            ScheduleTierMatcher.AttentionMatchesLayer(attentionProcess, layerProcessType), urgencyLevel);

    /// <summary>
    /// 批次是否已轧过某冷轧层的冷轧拔工段（与冷轧排程 BuildAllocationsAsync「工作序对比」口径一致，V5.31）：
    /// 该层无冷轧拔工段 / 层在当前生产模式之前 / 当前组内已越过冷轧拔工段（当前工段序 &gt; 冷轧拔序，
    /// 或正处冷轧拔工段且已完工）/ 当前生产模式无工段（组已整体完成）→ 已轧过。
    /// 已轧过的层不是批次的「下一个冷轧拔层」，待轧不应锁定它（待轧应看下一冷轧拔层）。
    /// </summary>
    private static bool IsColdRollPassDone(ProcessGroup layerPg, List<ProcessGroup> pgs, BatchPlanDto item,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        if (!layerPg.ColdRolling.HasValue)
            return true; // 该层无冷轧拔工段 → 排程侧 targetGlobalExecSeq&lt;=0 continue，视为已过

        var currentPg = pgs.FirstOrDefault(pg => ProcessKeyEquals(pg.ProcessName, item.CurrentGroupName, processAliasMap));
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
        string? pendingProcess, OrderMatch? manufacturingItem, List<ProcessGroup> pgs, string? specification,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        if (string.IsNullOrEmpty(pendingProcess) || pgs == null || pgs.Count == 0)
            return ProductStatuses.InProgress;

        var groupKey = NormalizeProcessKey(pendingProcess, processAliasMap);
        var pgByKey = pgs
            .GroupBy(pg => NormalizeProcessKey(pg.ProcessName, processAliasMap))
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var spec = pgByKey.TryGetValue(groupKey, out var pg) ? pg.ManufacturingSpec : null;
        return ProductStatusHelper.Calculate(groupKey, spec, manufacturingItem, pgs, specification);
    }

    /// <summary>重点生产批次判定（G4 工单计划组，ComputeIsKeyBatch 统一出口，防双路径漂移）：
    /// 前置条件：紧急级别 A+急/A急 + 生产流转性==正常。
    /// 关注生产模式非空 + 执行序缺省时未产批次（无当前生产模式）视为执行序 0（尚未开始执行）纳入比较；
    ///   冷轧类（含三辊冷轧/冷拔）ExecutionSequence &lt; AttentionProcessSectionSequence + 1；
    ///   其他（荒管/在制检）ExecutionSequence &lt; AttentionProcessSectionSequence。
    /// </summary>
    internal static bool ComputeIsKeyBatch(BatchPlanDto item, HashSet<string> crKeys,
        IReadOnlyDictionary<string, string>? processAliasMap = null)
    {
        if (item.UrgencyLevel is not (UrgencyLevelKeys.APlusUrgent or UrgencyLevelKeys.AUrgent)
            || item.ProductionFlowProperty != ProductionFlowKeys.Normal)
            return false;

        if (string.IsNullOrEmpty(item.AttentionProcess))
            return false;

        // 执行序：未产批次（无当前生产模式）视为执行序 0（尚未开始执行），纳入比较
        var execSeq = item.ExecutionSequence;
        if (execSeq == null && string.IsNullOrEmpty(item.CurrentGroupName))
            execSeq = 0m;

        if (!execSeq.HasValue || !item.AttentionProcessSectionSequence.HasValue)
            return false;

        if (crKeys.Contains(NormalizeProcessKey(item.AttentionProcess, processAliasMap)))
            return execSeq.Value < item.AttentionProcessSectionSequence.Value + 1;
        return execSeq.Value < item.AttentionProcessSectionSequence.Value;
    }

    /// <summary>打印选中行（Mode A：前端已准备数据）</summary>
    public Task<byte[]> PrintFileAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        var pdfBytes = BatchPlanPrintHelper.GeneratePdf(title, items, columns);
        return Task.FromResult(pdfBytes);
    }
}
