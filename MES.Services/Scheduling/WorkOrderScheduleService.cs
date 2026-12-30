using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Scheduling;
using MES.Core.Interfaces.Scheduling;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Scheduling;
using MES.Services.Extensions;
using MES.Services.Helpers;

namespace MES.Services.Scheduling;

/// <summary>
/// 工单排程服务（基于 WorkOrderExecutionSummary 实时查询 + WorkOrderPlan 薄表覆盖）
/// </summary>
public class WorkOrderScheduleService : IWorkOrderScheduleService
{
    private readonly AppDbContext _context;
    private readonly IBatchPlanScheduleService? _batchPlanScheduleService;
    private readonly IProcessDefinitionService? _processDefinitionService;

    public WorkOrderScheduleService(
        AppDbContext context,
        IBatchPlanScheduleService? batchPlanScheduleService = null,
        IProcessDefinitionService? processDefinitionService = null)
    {
        _context = context;
        _batchPlanScheduleService = batchPlanScheduleService;
        _processDefinitionService = processDefinitionService;
    }

    public async Task<PagedResult<WorkOrderScheduleDto>> GetPagedAsync(QueryParams query)
    {
        var summaryQuery = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();
        var planQuery = _context.Set<WorkOrderPlan>().AsNoTracking();

        var q = from e in summaryQuery
                join p in planQuery on e.WorkOrderId equals p.WorkOrderId into pj
                from p in pj.DefaultIfEmpty()
                select new WorkOrderScheduleDto
                {
                    Id = e.Id,
                    WorkOrderId = e.WorkOrderId,
                    WorkOrderNo = e.WorkOrderNo,

                    // G1
                    Salesman = e.Salesman,
                    CustomerShortName = e.CustomerShortName,
                    SignDate = e.SignDate,
                    DeliveryDate = e.DeliveryDate,
                    DelayPenalty = e.DelayPenalty,
                    SettlementMethod = string.IsNullOrEmpty(e.SettlementMethod) ? default : Enum.Parse<SettlementMethod>(e.SettlementMethod),
                    SalesOrderNo = e.SalesOrderNo,
                    MaterialName = e.MaterialName,
                    DeliveryState = string.IsNullOrEmpty(e.DeliveryState) ? default : Enum.Parse<DeliveryState>(e.DeliveryState),
                    PlantGrade = e.PlantGrade,
                    Specification = e.Specification,
                    LengthStatus = string.IsNullOrEmpty(e.LengthStatus) ? default : Enum.Parse<LengthStatus>(e.LengthStatus),
                    MinLength = e.MinLength,
                    MaxLength = e.MaxLength,
                    TotalItemCount = e.TotalItemCount,
                    TotalQuantity = e.TotalQuantity,
                    TotalMeters = e.TotalMeters,
                    TotalWeight = e.TotalWeight,

                    // G13: 实际生产总流转（有效流转）
                    FlowOutputRatio = e.FlowOutputRatio,
                    FlowStatus = e.FlowStatus,
                    FlowTotalBatchCount = e.FlowTotalBatchCount,
                    FlowIncompleteBatchCount = e.FlowIncompleteBatchCount,
                    FlowMaxRemainingWorkDays = e.FlowMaxRemainingWorkDays,

                    // G3: 实时关注
                    ScheduleStage = e.ScheduleStage,
                    TotalRemainingWorkDays = e.TotalRemainingWorkDays,
                    CapacityWorkDays = e.CapacityWorkDays,
                    UrgencyLevel = e.UrgencyLevel,
                    EstimatedProcessCompletionDate = e.EstimatedProcessCompletionDate,
                    DaysDiffFromDelivery = e.DaysDiffFromDelivery,
                    RawMaterialLockRemark = e.RawMaterialLockRemark,

                    // G2（直接从实体读取，已由 RefreshAllAsync 同步）
                    IsUrging = e.IsUrging,
                    IsBatchDelivery = e.IsBatchDelivery,
                    IsPaused = e.IsPaused,
                    AdjustmentRemark = e.AdjustmentRemark,

                    // G18: 在产节点待量（16 个生产模式，JSON 列按属性名直映射）
                    RoughTubeProcessing = e.PendingSections!.RoughTubeProcessing,
                    InProcessRepair = e.PendingSections!.InProcessRepair,
                    ColdRoll110 = e.PendingSections!.ColdRoll110,
                    ColdRoll90 = e.PendingSections!.ColdRoll90,
                    ColdRoll60 = e.PendingSections!.ColdRoll60,
                    ColdRoll50 = e.PendingSections!.ColdRoll50,
                    ColdRoll30 = e.PendingSections!.ColdRoll30,
                    ColdRoll20 = e.PendingSections!.ColdRoll20,
                    LD50 = e.PendingSections!.LD50,
                    ThreeRollColdRoll = e.PendingSections!.ThreeRollColdRoll,
                    LD15 = e.PendingSections!.LD15,
                    ColdDraw = e.PendingSections!.ColdDraw,
                    AdditionalFinalInspection = e.PendingSections!.AdditionalFinalInspection,
                    PipeBending = e.PendingSections!.PipeBending,
                    PipeCorrugating = e.PendingSections!.PipeCorrugating,
                    PipeFinning = e.PendingSections!.PipeFinning,
                    CurrentProcess = e.CurrentProcess,
                    NextProcess = e.NextProcess,
                    ProductionAttentionProcess = e.ProductionAttentionProcess,
                    ProductionFlowProperty = e.ProductionFlowProperty,
                    MaxBatchRemainingWorkDays = e.MaxBatchRemainingWorkDays,

                    // G15: 工单计划（工单状态只读 = 系统值映射为 4 档；其余 3 项为薄表覆盖值，null = 未设置）
                    PlanScheduleStage = e.ScheduleStage == 0 ? 4
                        : e.ScheduleStage == 1 ? 0
                        : e.ScheduleStage == 2 ? 1
                        : e.ScheduleStage == 3 ? 2
                        : e.ScheduleStage == 4 ? 3 : 0,
                    PlanUrgencyLevel = p != null ? p.UrgencyLevel : null,
                    PlanProductionAttentionProcess = p != null ? p.ProductionAttentionProcess : null,
                    PlanProductionFlowProperty = p != null ? p.ProductionFlowProperty : null,
                };

        // 筛选条件：排除"略"（已无关注的工单），即仅显示有关注价值的工单
        q = q.Where(x => x.ProductionFlowProperty != null && x.ProductionFlowProperty != ProductionFlowKeys.Skip);

        // 关键词搜索
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            q = q.Where(x =>
                x.WorkOrderNo.Contains(kw) ||
                x.SalesOrderNo.Contains(kw) ||
                x.Salesman.Contains(kw) ||
                x.CustomerShortName.Contains(kw) ||
                x.PlantGrade.Contains(kw) ||
                x.Specification.Contains(kw) ||
                x.MaterialName.Contains(kw) ||
                (x.UrgencyLevel != null && x.UrgencyLevel.Contains(kw)) ||
                (x.RawMaterialLockRemark != null && x.RawMaterialLockRemark.Contains(kw)) ||
                (x.AdjustmentRemark != null && x.AdjustmentRemark.Contains(kw)) ||
                (x.ProductionAttentionProcess != null && x.ProductionAttentionProcess.Contains(kw)));
        }

        // 筛选
        q = q.ApplyFilters(query.Filters);

        // 排序
        q = ApplySorting(q, query.SortBy, query.IsDescending);

        var totalCount = await q.CountAsync();
        var items = await q
            .Skip((query.PageIndex - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync();

        ApplyConsistencyStatus(items);

        return new PagedResult<WorkOrderScheduleDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<List<WorkOrderScheduleDto>> GetAllAsync()
    {
        var summaryQuery = _context.Set<WorkOrderExecutionSummary>().AsNoTracking();
        var planQuery = _context.Set<WorkOrderPlan>().AsNoTracking();

        var q = from e in summaryQuery
                join p in planQuery on e.WorkOrderId equals p.WorkOrderId into pj
                from p in pj.DefaultIfEmpty()
                select new WorkOrderScheduleDto
                {
                    Id = e.Id,
                    WorkOrderId = e.WorkOrderId,
                    WorkOrderNo = e.WorkOrderNo,

                    // G1
                    Salesman = e.Salesman,
                    CustomerShortName = e.CustomerShortName,
                    SignDate = e.SignDate,
                    DeliveryDate = e.DeliveryDate,
                    DelayPenalty = e.DelayPenalty,
                    SettlementMethod = string.IsNullOrEmpty(e.SettlementMethod) ? default : Enum.Parse<SettlementMethod>(e.SettlementMethod),
                    SalesOrderNo = e.SalesOrderNo,
                    MaterialName = e.MaterialName,
                    DeliveryState = string.IsNullOrEmpty(e.DeliveryState) ? default : Enum.Parse<DeliveryState>(e.DeliveryState),
                    PlantGrade = e.PlantGrade,
                    Specification = e.Specification,
                    LengthStatus = string.IsNullOrEmpty(e.LengthStatus) ? default : Enum.Parse<LengthStatus>(e.LengthStatus),
                    MinLength = e.MinLength,
                    MaxLength = e.MaxLength,
                    TotalItemCount = e.TotalItemCount,
                    TotalQuantity = e.TotalQuantity,
                    TotalMeters = e.TotalMeters,
                    TotalWeight = e.TotalWeight,

                    // G7
                    FlowOutputRatio = e.FlowOutputRatio,
                    FlowStatus = e.FlowStatus,
                    FlowTotalBatchCount = e.FlowTotalBatchCount,
                    FlowIncompleteBatchCount = e.FlowIncompleteBatchCount,
                    FlowMaxRemainingWorkDays = e.FlowMaxRemainingWorkDays,

                    // G12
                    ScheduleStage = e.ScheduleStage,
                    TotalRemainingWorkDays = e.TotalRemainingWorkDays,
                    CapacityWorkDays = e.CapacityWorkDays,
                    UrgencyLevel = e.UrgencyLevel,
                    EstimatedProcessCompletionDate = e.EstimatedProcessCompletionDate,
                    DaysDiffFromDelivery = e.DaysDiffFromDelivery,
                    RawMaterialLockRemark = e.RawMaterialLockRemark,

                    // G13
                    IsUrging = e.IsUrging,
                    IsBatchDelivery = e.IsBatchDelivery,
                    IsPaused = e.IsPaused,
                    AdjustmentRemark = e.AdjustmentRemark,

                    // G18: 在产节点待量（16 个生产模式，JSON 列按属性名直映射）
                    RoughTubeProcessing = e.PendingSections!.RoughTubeProcessing,
                    InProcessRepair = e.PendingSections!.InProcessRepair,
                    ColdRoll110 = e.PendingSections!.ColdRoll110,
                    ColdRoll90 = e.PendingSections!.ColdRoll90,
                    ColdRoll60 = e.PendingSections!.ColdRoll60,
                    ColdRoll50 = e.PendingSections!.ColdRoll50,
                    ColdRoll30 = e.PendingSections!.ColdRoll30,
                    ColdRoll20 = e.PendingSections!.ColdRoll20,
                    LD50 = e.PendingSections!.LD50,
                    ThreeRollColdRoll = e.PendingSections!.ThreeRollColdRoll,
                    LD15 = e.PendingSections!.LD15,
                    ColdDraw = e.PendingSections!.ColdDraw,
                    AdditionalFinalInspection = e.PendingSections!.AdditionalFinalInspection,
                    PipeBending = e.PendingSections!.PipeBending,
                    PipeCorrugating = e.PendingSections!.PipeCorrugating,
                    PipeFinning = e.PendingSections!.PipeFinning,
                    CurrentProcess = e.CurrentProcess,
                    NextProcess = e.NextProcess,
                    ProductionAttentionProcess = e.ProductionAttentionProcess,
                    ProductionFlowProperty = e.ProductionFlowProperty,
                    MaxBatchRemainingWorkDays = e.MaxBatchRemainingWorkDays,

                    // G15: 工单状态只读 = 系统值映射为 4 档
                    PlanScheduleStage = e.ScheduleStage == 0 ? 4
                        : e.ScheduleStage == 1 ? 0
                        : e.ScheduleStage == 2 ? 1
                        : e.ScheduleStage == 3 ? 2
                        : e.ScheduleStage == 4 ? 3 : 0,
                    PlanUrgencyLevel = p != null ? p.UrgencyLevel : null,
                    PlanProductionAttentionProcess = p != null ? p.ProductionAttentionProcess : null,
                    PlanProductionFlowProperty = p != null ? p.ProductionFlowProperty : null,
                };

        q = q.Where(x => x.ProductionFlowProperty != null && x.ProductionFlowProperty != ProductionFlowKeys.Skip);

        var items = await q.OrderByDescending(x => x.DaysDiffFromDelivery).ToListAsync();

        ApplyConsistencyStatus(items);

        return items;
    }

    /// <summary>
    /// 产检急单：执行阶段=生产执行(3)/成品检验(4) 且（紧急性=A+急/A急 或 催单）。
    /// 产检执行取数口径同工单进度树：该工单未完结批次（Status != Completed）按 CurrentGroupName 归组，
    /// 「未产」置首 → 配置 DisplayOrder（成检除外）→ 未配置 Key → 成检置末，仅出有在产批次的模式；
    /// 包装入库 = 成品库方向的成品包装记录 Weight 合计、PackagingDate 最大值。排序：业务员升序 + 客户简称升序 + 工单号升序。
    /// </summary>
    public async Task<List<UrgentInspectionOrderDto>> GetUrgentInspectionOrdersAsync()
    {
        var summaries = await _context.Set<WorkOrderExecutionSummary>().AsNoTracking()
            .Where(e => (e.ScheduleStage == 3 || e.ScheduleStage == 4)
                && (((e.UrgencyLevel == UrgencyLevelKeys.APlusUrgent || e.UrgencyLevel == UrgencyLevelKeys.AUrgent)) || e.IsUrging))
            .OrderBy(e => e.Salesman)
            .ThenBy(e => e.CustomerShortName)
            .ThenBy(e => e.WorkOrderNo)
            .ToListAsync();

        if (summaries.Count == 0)
            return new List<UrgentInspectionOrderDto>();

        var wos = summaries
            .Select(s => s.WorkOrderNo)
            .Where(no => !string.IsNullOrEmpty(no))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // 未完结（在产）批次按工单聚合
        var batchRows = await _context.ProductionBatches.AsNoTracking()
            .Where(b => wos.Contains(b.WorkOrderNo!) && b.Status != BatchStatus.Completed)
            .Select(b => new
            {
                b.Id,
                b.WorkOrderNo,
                b.CurrentGroupName,
                b.CurrentValidWeight,
                b.ProductionBatchNo,
                b.CurrentExecDate,
                b.CurrentSectionName,
                b.CurrentSectionCompleted,
                b.UpdatedTime,
            })
            .ToListAsync();

        // 在产批次对应的生产模式（用于取当前工段的工序号，判断同模式多批次谁最滞后）
        var batchIds = batchRows.Select(r => r.Id).Distinct().ToList();
        var processGroupsByBatch = batchIds.Count == 0
            ? new Dictionary<int, List<ProcessGroup>>()
            : (await _context.ProcessGroups.AsNoTracking()
                .Where(pg => batchIds.Contains(pg.ProductionBatchId))
                .ToListAsync())
                .GroupBy(pg => pg.ProductionBatchId)
                .ToDictionary(g => g.Key, g => g.ToList());

        // 成品包装入库重量 + 最近包装日期（仅成品库方向）
        var packagingRows = await _context.FinishedPackagingRecords.AsNoTracking()
            .Where(r => r.WorkOrderNo != null && wos.Contains(r.WorkOrderNo!)
                && r.PackagingDestination == PackagingDestination.FinishedGoods)
            .GroupBy(r => r.WorkOrderNo!)
            .Select(g => new
            {
                WorkOrderNo = g.Key,
                Weight = g.Sum(x => x.Weight),
                Date = g.Max(x => x.PackagingDate),
            })
            .ToListAsync();
        var packagingMap = packagingRows
            .ToDictionary(x => x.WorkOrderNo, x => x, StringComparer.OrdinalIgnoreCase);

        List<ProcessInfoDto> processes = new();
        if (_processDefinitionService != null)
        {
            try { processes = await _processDefinitionService.GetEnabledProcessesAsync(); }
            catch { processes = new(); }
        }
        var nameMap = processes
            .Where(p => !string.IsNullOrEmpty(p.ProcessKey))
            .GroupBy(p => p.ProcessKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // 生产模式归一键：批次 CurrentGroupName 存量存配置显示名（如「LG60」「拉机」）与英文 Key 混存，
        // 须归一为稳定 ProcessKey 才能对上配置 DisplayOrder（直比显示名会退化成字符串序，LG30 排到 LG60 前）。
        var displayToKey = processes
            .Where(p => !string.IsNullOrEmpty(p.ProcessKey) && !string.IsNullOrEmpty(p.ProcessName))
            .GroupBy(p => p.ProcessName.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().ProcessKey, StringComparer.OrdinalIgnoreCase);
        string NormalizeGroupKey(string raw)
        {
            var t = raw.Trim();
            if (nameMap.TryGetValue(t, out var byKeyDef)) return byKeyDef.ProcessKey;
            if (displayToKey.TryGetValue(t, out var key)) return key;
            return ProcessKeys.ToKey(t) ?? raw;
        }

        var batchMap = batchRows
            .GroupBy(r => r.WorkOrderNo ?? "", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var result = new List<UrgentInspectionOrderDto>(summaries.Count);
        foreach (var s in summaries)
        {
            var dto = new UrgentInspectionOrderDto
            {
                WorkOrderNo = s.WorkOrderNo,
                Salesman = s.Salesman,
                CustomerShortName = s.CustomerShortName,
                DeliveryDate = s.DeliveryDate,
                PlantGrade = s.PlantGrade,
                Specification = s.Specification,
                LengthStatus = string.IsNullOrEmpty(s.LengthStatus) ? null : s.LengthStatus,
                TotalQuantity = s.TotalQuantity,
                TotalWeight = s.TotalWeight,
                ScheduleStage = s.ScheduleStage,
                EstimatedProcessCompletionDate = s.EstimatedProcessCompletionDate,
                PackagingWeight = packagingMap.TryGetValue(s.WorkOrderNo, out var pk) ? pk.Weight : 0m,
                PackagingDate = packagingMap.TryGetValue(s.WorkOrderNo, out var pk2) ? pk2.Date : null,
            };

            if (batchMap.TryGetValue(s.WorkOrderNo, out var rows))
            {
                // 未产（CurrentGroupName 为空）置首
                var notStarted = rows.Where(r => string.IsNullOrEmpty(r.CurrentGroupName)).ToList();
                if (notStarted.Count > 0)
                {
                    dto.ProductionModes.Add(new UrgentInspectionModeDto
                    {
                        ProcessKey = "NotStarted",
                        ProcessName = "未产",
                        BatchCount = notStarted.Count,
                        WeightKg = notStarted.Sum(r => (decimal)(r.CurrentValidWeight ?? 0)),
                        BatchNos = notStarted
                            .Select(r => r.ProductionBatchNo)
                            .Where(no => !string.IsNullOrEmpty(no))
                            .OrderBy(no => no, StringComparer.OrdinalIgnoreCase)
                            .ToList(),
                        ExecTime = notStarted.Max(r => r.UpdatedTime).LocalDateTime,
                    });
                }

                // 已投产批次按归一后的生产模式 Key 归组（显示名/Key 混存的同模式合并为一折）
                var byKey = rows
                    .Where(r => !string.IsNullOrEmpty(r.CurrentGroupName))
                    .GroupBy(r => NormalizeGroupKey(r.CurrentGroupName!), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

                // 折叠顺序：配置 DisplayOrder（成检除外）→ 未配置 Key → 成检恒末
                var orderedKeys = processes
                    .Where(p => !string.IsNullOrEmpty(p.ProcessKey) && byKey.ContainsKey(p.ProcessKey)
                        && !IsFinalInspectionKey(p.ProcessKey))
                    .OrderBy(p => p.DisplayOrder)
                    .Select(p => p.ProcessKey)
                    .ToList();
                foreach (var key in byKey.Keys
                    .Where(k => !IsFinalInspectionKey(k)
                        && !orderedKeys.Contains(k, StringComparer.OrdinalIgnoreCase))
                    .OrderBy(k => k, StringComparer.Ordinal))
                {
                    orderedKeys.Add(key);
                }
                var finalKey = byKey.Keys.FirstOrDefault(IsFinalInspectionKey);
                if (finalKey != null)
                    orderedKeys.Add(finalKey);

                foreach (var key in orderedKeys)
                {
                    var list = byKey[key];
                    var modeDto = new UrgentInspectionModeDto
                    {
                        ProcessKey = key,
                        ProcessName = FormatProcessName(key, nameMap),
                        BatchCount = list.Count,
                        WeightKg = list.Sum(r => (decimal)(r.CurrentValidWeight ?? 0)),
                        BatchNos = list
                            .Select(r => r.ProductionBatchNo)
                            .Where(no => !string.IsNullOrEmpty(no))
                            .OrderBy(no => no, StringComparer.OrdinalIgnoreCase)
                            .ToList(),
                    };

                    // 最滞后工段 = 同模式多批次中工段工序号最小者；状态/时间取该工段批次的聚合
                    var sectionCandidates = list
                        .Where(r => !string.IsNullOrWhiteSpace(r.CurrentSectionName))
                        .Select(r =>
                        {
                            var sectionKey = NormalizeSectionKey(r.CurrentSectionName)!;
                            var seq = ResolveSectionSequence(
                                processGroupsByBatch.TryGetValue(r.Id, out var pgs) ? pgs : null,
                                r.CurrentGroupName, sectionKey);
                            return new { Row = r, SectionKey = sectionKey, Seq = seq };
                        })
                        .ToList();
                    if (sectionCandidates.Count > 0)
                    {
                        var min = sectionCandidates
                            .OrderBy(c => c.Seq ?? int.MaxValue)
                            .ThenBy(c => c.SectionKey, StringComparer.Ordinal)
                            .First();
                        var picked = sectionCandidates
                            .Where(c => string.Equals(c.SectionKey, min.SectionKey, StringComparison.OrdinalIgnoreCase))
                            .Select(c => c.Row)
                            .ToList();
                        modeDto.CurrentSectionName = SectionKeys.ToChinese(min.SectionKey) ?? min.SectionKey;
                        modeDto.CurrentSectionCompleted = picked.All(r => r.CurrentSectionCompleted == true);
                        modeDto.ExecTime = picked.Max(r => r.CurrentExecDate);
                    }
                    else
                    {
                        modeDto.ExecTime = list.Max(r => r.CurrentExecDate);
                    }

                    dto.ProductionModes.Add(modeDto);
                }
            }

            result.Add(dto);
        }

        return result;
    }

    /// <summary>是否为「成检」生产模式（Key 判定，兼容配置显示名）</summary>
    private static bool IsFinalInspectionKey(string? key)
        => ProcessKeys.IsMode(key, ProcessKeys.AdditionalFinalInspection);

    /// <summary>工段值归一为稳定 Key（兼容中文名/别名与成品检验老枚举名），未知值原样返回。</summary>
    private static string? NormalizeSectionKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return SectionKeys.ToKey(value) ?? InspectionItemDefs.ToSectionKey(value) ?? value;
    }

    /// <summary>取批次所属生产模式中该工段的组内工序号（优先匹配 CurrentGroupName 的模式行）。</summary>
    private static int? ResolveSectionSequence(List<ProcessGroup>? groups, string? currentGroupName, string sectionKey)
    {
        if (groups == null || groups.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(currentGroupName))
        {
            foreach (var pg in groups.Where(pg => string.Equals(pg.ProcessName, currentGroupName, StringComparison.OrdinalIgnoreCase)))
            {
                var seq = pg.GetSectionSequence(sectionKey);
                if (seq.HasValue) return seq;
            }
        }
        foreach (var pg in groups)
        {
            var seq = pg.GetSectionSequence(sectionKey);
            if (seq.HasValue) return seq;
        }
        return null;
    }

    /// <summary>生产模式 Key → 配置显示名（兜底 ProcessKeys 中文，再兜底原值）</summary>
    private static string FormatProcessName(string? key, IReadOnlyDictionary<string, ProcessInfoDto> nameMap)
    {
        if (string.IsNullOrEmpty(key))
            return "-";
        return nameMap.TryGetValue(key, out var p) && !string.IsNullOrEmpty(p.ProcessName)
            ? p.ProcessName
            : ProcessKeys.ToChinese(key) ?? key;
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        var all = await _context.Set<WorkOrderExecutionSummary>()
            .AsNoTracking()
            .Select(e => new
            {
                e.WorkOrderNo,
                e.Salesman,
                e.CustomerShortName,
                e.SalesOrderNo,
                e.PlantGrade,
                e.Specification,
                e.UrgencyLevel,
                e.RawMaterialLockRemark,
                e.AdjustmentRemark,
                e.ProductionAttentionProcess,
                e.ProductionFlowProperty,
            })
            .Where(e => e.ProductionFlowProperty != null && e.ProductionFlowProperty != ProductionFlowKeys.Skip)
            .ToListAsync();

        return new Dictionary<string, List<string>>
        {
            ["WorkOrderNo"] = all.Select(x => x.WorkOrderNo).Distinct().OrderBy(x => x).ToList(),
            ["Salesman"] = all.Select(x => x.Salesman).Distinct().OrderBy(x => x).ToList(),
            ["CustomerShortName"] = all.Select(x => x.CustomerShortName).Distinct().OrderBy(x => x).ToList(),
            ["SalesOrderNo"] = all.Select(x => x.SalesOrderNo).Distinct().OrderBy(x => x).ToList(),
            ["PlantGrade"] = all.Select(x => x.PlantGrade).Distinct().OrderBy(x => x).ToList(),
            ["Specification"] = all.Select(x => x.Specification).Distinct().OrderBy(x => x).ToList(),
            ["UrgencyLevel"] = all.Where(x => x.UrgencyLevel != null).Select(x => x.UrgencyLevel!).Distinct().OrderBy(x => x).ToList(),
            ["RawMaterialLockRemark"] = all.Where(x => x.RawMaterialLockRemark != null).Select(x => x.RawMaterialLockRemark!).Distinct().OrderBy(x => x).ToList(),
            ["AdjustmentRemark"] = all.Where(x => x.AdjustmentRemark != null).Select(x => x.AdjustmentRemark!).Distinct().OrderBy(x => x).ToList(),
            ["ProductionAttentionProcess"] = all
                .Select(x => x.ProductionAttentionProcess!)
                .Distinct()
                .OrderBy(x => x)
                .ToList(),
            ["ProductionFlowProperty"] = all
                .Select(x => x.ProductionFlowProperty!)
                .Distinct()
                .OrderBy(x => x)
                .ToList(),
        };
    }

    public async Task<bool> SavePlanAsync(SaveWorkOrderPlanRequest request)
    {
        // 工单状态只读：忽略前端传入值，服务端按读模型系统值映射写入 4 档
        var summaryStage = await _context.Set<WorkOrderExecutionSummary>()
            .AsNoTracking()
            .Where(e => e.WorkOrderId == request.WorkOrderId)
            .Select(e => (int?)e.ScheduleStage)
            .FirstOrDefaultAsync();

        var record = await _context.Set<WorkOrderPlan>()
            .FirstOrDefaultAsync(p => p.WorkOrderId == request.WorkOrderId);

        if (record == null)
        {
            // 3 个可编辑覆盖字段全部为 null → 无需创建（工单状态为系统值，不单独建行）
            if (request.UrgencyLevel == null && request.ProductionAttentionProcess == null
                && request.ProductionFlowProperty == null)
                return true;

            record = new WorkOrderPlan { WorkOrderId = request.WorkOrderId };
            _context.Set<WorkOrderPlan>().Add(record);
        }

        if (summaryStage.HasValue)
            record.ScheduleStage = MapSummaryStageToPlanStage(summaryStage.Value);
        record.UrgencyLevel = request.UrgencyLevel;
        record.ProductionAttentionProcess = request.ProductionAttentionProcess;
        record.ProductionFlowProperty = request.ProductionFlowProperty;

        // 3 个可编辑覆盖字段全部为 null → 删除记录（恢复系统值）
        if (record.UrgencyLevel == null && record.ProductionAttentionProcess == null
            && record.ProductionFlowProperty == null)
        {
            _context.Set<WorkOrderPlan>().Remove(record);
        }

        await _context.SaveChangesAsync();
        await TryRefreshBatchPlanAsync(record.WorkOrderId);
        return true;
    }

    /// <summary>工单计划变更后刷新该工单下活跃批次的计划薄表（G13 生产计划 + G11 关联冷轧排程）</summary>
    private async Task TryRefreshBatchPlanAsync(int workOrderId)
    {
        if (_batchPlanScheduleService == null) return;
        try
        {
            var workOrderNo = await _context.Set<WorkOrderExecutionSummary>()
                .AsNoTracking()
                .Where(e => e.WorkOrderId == workOrderId)
                .Select(e => e.WorkOrderNo)
                .FirstOrDefaultAsync();
            if (!string.IsNullOrEmpty(workOrderNo))
                await _batchPlanScheduleService.RefreshByWorkOrderNosAsync(new[] { workOrderNo });
        }
        catch
        {
            // 刷新失败不影响主流程
        }
    }

    public async Task<bool> PlanScheduleAllAsync(QueryParams query)
        => await PlanScheduleCoreAsync(query, keepProgressAdjustment: false);

    /// <summary>
    /// 进度调整保留计划：与全量计划相同，但对实时一致性为「进度调整」的工单（紧急性/生产关注/流转性
    /// 任一与系统值不同）保留其薄表「生产关注」字段不覆盖，工单状态（只读系统值）、紧急性、流转性仍重置为系统值。
    /// </summary>
    public async Task<bool> PlanScheduleKeepAdjustmentAsync(QueryParams query)
        => await PlanScheduleCoreAsync(query, keepProgressAdjustment: true);

    private async Task<bool> PlanScheduleCoreAsync(QueryParams query, bool keepProgressAdjustment)
    {
        var q = _context.Set<WorkOrderExecutionSummary>().AsNoTracking()
            .Where(e => e.ProductionFlowProperty != null && e.ProductionFlowProperty != ProductionFlowKeys.Skip);

        // 关键词搜索（同 GetPagedAsync）
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var kw = query.Keyword;
            q = q.Where(e =>
                e.WorkOrderNo.Contains(kw) ||
                e.SalesOrderNo.Contains(kw) ||
                e.Salesman.Contains(kw) ||
                e.CustomerShortName.Contains(kw) ||
                e.PlantGrade.Contains(kw) ||
                e.Specification.Contains(kw) ||
                e.SettlementMethod.Contains(kw) ||
                e.MaterialName.Contains(kw) ||
                e.DeliveryState.Contains(kw) ||
                e.LengthStatus.Contains(kw) ||
                (e.UrgencyLevel != null && e.UrgencyLevel.Contains(kw)) ||
                (e.RawMaterialLockRemark != null && e.RawMaterialLockRemark.Contains(kw)) ||
                (e.AdjustmentRemark != null && e.AdjustmentRemark.Contains(kw)) ||
                (e.ProductionAttentionProcess != null && e.ProductionAttentionProcess.Contains(kw)));
        }

        q = q.ApplyFilters(query.Filters);

        var matchingData = await q.Select(e => new
        {
            e.WorkOrderId,
            e.ScheduleStage,
            e.UrgencyLevel,
            e.ProductionAttentionProcess,
            e.ProductionFlowProperty,
            e.MaxBatchRemainingWorkDays,
        }).ToListAsync();

        var matchingIds = matchingData.Select(x => x.WorkOrderId).ToHashSet();
        var matchingIdList = matchingIds.ToList();

        // 加载已有的 Plan 记录
        var existingPlans = new List<WorkOrderPlan>();
        if (matchingIdList.Count > 0)
        {
            existingPlans = await _context.Set<WorkOrderPlan>()
                .Where(p => matchingIdList.Contains(p.WorkOrderId))
                .ToListAsync();
        }

        // Upsert: 匹配的工单设置 Plan = 系统值
        foreach (var data in matchingData)
        {
            var plan = existingPlans.FirstOrDefault(p => p.WorkOrderId == data.WorkOrderId);
            // 进度调整保留计划：已有计划为「进度调整」档（紧急性/生产关注/流转性 任一与系统值不同）时保留其生产关注不覆盖
            bool isProgressAdjustment = keepProgressAdjustment && plan != null
                && IsProgressAdjustment(
                    plan.UrgencyLevel, data.UrgencyLevel,
                    plan.ProductionAttentionProcess, data.ProductionAttentionProcess,
                    plan.ProductionFlowProperty, data.ProductionFlowProperty);
            if (plan == null)
            {
                plan = new WorkOrderPlan { WorkOrderId = data.WorkOrderId };
                _context.Set<WorkOrderPlan>().Add(plan);
            }
            // 关注档位(5档) → 排程覆盖档位(4档)：与前端下拉/一致性判定口径统一
            plan.ScheduleStage = MapSummaryStageToPlanStage(data.ScheduleStage);
            plan.UrgencyLevel = data.UrgencyLevel;
            if (!isProgressAdjustment)
                plan.ProductionAttentionProcess = data.ProductionAttentionProcess;
            plan.ProductionFlowProperty = data.ProductionFlowProperty;
        }

        // 删除不匹配查询的 Plan 行
        var orphanPlans = await _context.Set<WorkOrderPlan>()
            .Where(p => !matchingIds.Contains(p.WorkOrderId))
            .ToListAsync();
        _context.Set<WorkOrderPlan>().RemoveRange(orphanPlans);

        await _context.SaveChangesAsync();

        // 工单排程全量/保留计划影响所有活跃批次的重点判定 → 全量活跃批次重算
        if (_batchPlanScheduleService != null)
        {
            try { await _batchPlanScheduleService.RefreshAllActiveAsync(); }
            catch { /* 刷新失败不影响主流程 */ }
        }
        return true;
    }

    /// <summary>
    /// 设置 ConsistencyStatus 两值（工单状态只读系统值，不参与判定）：
    /// - "一致"：紧急性/生产关注/流转性 3 项均与系统值一致
    /// - "进度调整"：3 项中任一与系统值不同
    /// </summary>
    private static void ApplyConsistencyStatus(List<WorkOrderScheduleDto> items)
    {
        foreach (var item in items)
        {
            item.ConsistencyStatus = IsProgressAdjustment(
                item.PlanUrgencyLevel, item.UrgencyLevel,
                item.PlanProductionAttentionProcess, item.ProductionAttentionProcess,
                item.PlanProductionFlowProperty, item.ProductionFlowProperty)
                ? "进度调整"
                : "一致";
        }
    }

    /// <summary>判断单行是否“进度调整”档：紧急性/生产关注/流转性 3 项中任一与系统值不同（null/空互视为一致）</summary>
    private static bool IsProgressAdjustment(
        string? planUrgency, string? summaryUrgency,
        string? planAttention, string? summaryAttention,
        string? planFlow, string? summaryFlow)
    {
        bool urgencyMatch = string.IsNullOrEmpty(planUrgency)
            ? string.IsNullOrEmpty(summaryUrgency)
            : planUrgency == summaryUrgency;
        bool attentionMatch = string.IsNullOrEmpty(planAttention)
            ? string.IsNullOrEmpty(summaryAttention)
            : planAttention == summaryAttention;
        bool flowMatch = string.IsNullOrEmpty(planFlow)
            ? string.IsNullOrEmpty(summaryFlow)
            : planFlow == summaryFlow;
        return !urgencyMatch || !attentionMatch || !flowMatch;
    }

    /// <summary>关注状态档位(5档) → 排程计划覆盖档位(5档)：0 工单暂停→4、1 工单完成→0、2 原料锁定→1、3 生产执行→2、4 成品检验→3（未知 → 0）</summary>
    private static int MapSummaryStageToPlanStage(int summaryStage) => summaryStage switch
    {
        0 => 4,   // 工单暂停 → 工单暂停
        1 => 0,   // 工单完成 → 工单完成
        2 => 1,   // 原料锁定 → 原料锁定
        3 => 2,   // 生产执行 → 生产执行
        4 => 3,   // 成品检验 → 成品检验
        _ => 0    // 未知 → 工单完成
    };

    private static IQueryable<WorkOrderScheduleDto> ApplySorting(
        IQueryable<WorkOrderScheduleDto> query, string? sortBy, bool isDescending)
    {
        return string.IsNullOrWhiteSpace(sortBy)
            ? query.OrderByDescending(x => x.WorkOrderNo)
            : query.ApplySort(sortBy, isDescending);
    }

    /// <summary>打印选中行（Mode A：前端已准备数据）</summary>
    public Task<byte[]> PrintFileAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        var pdfBytes = WorkOrderSchedulePrintHelper.GeneratePdf(title, items, columns);
        return Task.FromResult(pdfBytes);
    }
}
