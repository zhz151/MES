using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Interfaces.Batch;
using MES.Data;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Order;
using MES.Data.Entities.Quality;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Warehouse;
using MES.Services.Helpers;

namespace MES.Services.Batch;

/// <summary>
/// 成检看板查询服务（批次执行上下文）— 两档分组：待检验 / 检验中（另有「完成检验待入库」档）。
/// 候选口径：批次状态 == InFinalInspection（成检，已完成生产、处于成品检验阶段）的批次。
/// 行粒度 = 生产批号 + 成检类型（2026-11-01 起批次字段 InspectionStage 已删除，看板行恒为正式成检）。
/// 2026-10-18 起「成检到料」已删除，「待到料」档取消；「到料日」改由批次最近生产记录执行日派生，仅用于排队展示。
/// 2026-11-04：由计划排程上下文整体上收至批次执行上下文（数据源 100% 核心表，无计划薄表依赖）；
/// 原 <c>MES.Services.Scheduling.FinalInspectionPlanService</c> 改为薄壳委托本服务。
/// </summary>
public class InspectionBoardQueryService : IInspectionBoardQueryService
{
    private readonly AppDbContext _context;

    public InspectionBoardQueryService(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// 「待检批支重汇总」：行=8 个成品检验项，列=待检验/检验中/汇总数据。
    /// 某检验项统计「要求该检验项（Req=true）且 本成检类型尚未完成该检验（对应检验日期为空）」的看板批次，
    /// 按看板档位分列；已检完该检验项的批次（含「完成检验待入库」档，日期非空）不计入；
    /// 每列 = 批次数/生产支数/生产重量(kg)，预+正式合并、按批次去重；汇总数据列 = 两档之和。
    /// 2026-11-04 由成检计划服务整体上收（逻辑与口径完全一致）。
    /// </summary>
    public async Task<List<FinalInspectionPlanSummaryRowDto>> GetSummaryAsync()
    {
        var kanban = await GetKanbanAsync();
        var rows = new List<FinalInspectionPlanSummaryRowDto>();
        if (kanban.Count == 0) return rows;

        // 8 个成品检验项 → DTO 要求项 bool + 对应检验日期（待检判定：要求项 且 日期为空）
        // 2026-10-18：「尺寸」已并入「表检」，不再单列
        var items = new (string Name, Func<FinalInspectionPlanDto, bool> Req, Func<FinalInspectionPlanDto, bool> Inspected)[]
        {
            ("PMI检验", x => x.ReqPmi, x => x.PmiDate.HasValue),
            ("表检", x => x.ReqVisual, x => x.VisualDate.HasValue),
            ("内窥", x => x.ReqEndoscopy, x => x.EndoscopyDate.HasValue),
            ("水压", x => x.ReqHydro, x => x.HydroDate.HasValue),
            ("水下气压", x => x.ReqUnderwater, x => x.UnderwaterPneumaticDate.HasValue),
            ("涡流", x => x.ReqEddy, x => x.EddyCurrentDate.HasValue),
            ("超声波", x => x.ReqUltrasonic, x => x.UltrasonicDate.HasValue),
            ("渗透", x => x.ReqPortColoring, x => x.PortColoringDate.HasValue),
        };

        foreach (var (name, req, inspected) in items)
        {
            // 待检批次 = 要求该检验项 且 尚未完成该检验（日期为空）
            var pending = kanban.Where(x => req(x) && !inspected(x)).ToList();

            var (wiC, wiQ, wiW) = SummarizePending(pending, KanbanStageKeys.WaitingInspection);
            var (iC, iQ, iW) = SummarizePending(pending, KanbanStageKeys.Inspecting);

            rows.Add(new FinalInspectionPlanSummaryRowDto
            {
                InspectionItemName = name,
                WaitingInspectionCount = wiC, WaitingInspectionQuantity = wiQ, WaitingInspectionWeight = wiW,
                InspectingCount = iC, InspectingQuantity = iQ, InspectingWeight = iW,
                TotalCount = wiC + iC,
                TotalQuantity = wiQ + iQ,
                TotalWeight = wiW + iW,
            });
        }
        return rows;
    }

    /// <summary>按看板档位汇总待检批次（按批次去重：同一批次预/正式行生产支数/重量同源取首条）</summary>
    private static (int Count, int Quantity, decimal Weight) SummarizePending(
        List<FinalInspectionPlanDto> items, string stage)
    {
        var distinct = items
            .Where(x => string.Equals(x.KanbanStage, stage, StringComparison.Ordinal))
            .GroupBy(x => x.ProductionBatchId)
            .Select(g => g.First())
            .ToList();

        return (
            distinct.Count,
            distinct.Sum(x => x.ProductionCutQuantity),
            distinct.Sum(x => x.ProductionWeight ?? 0m)
        );
    }

    public async Task<List<FinalInspectionPlanDto>> GetKanbanAsync()
    {
        // === 1. FinalInspections 最大检验日期（按「批次+成检类型」）===
        // ⚠️ ProcessModeToType 是 C# 私有方法，IQueryable 内 GroupBy 键表达式无法翻译成 SQL（真库会抛 500，InMemory 测不出）
        // 必须先取原始行 ToList 后再内存归一化分组；非「成检」生产模式的行归一为 null（不参与成检类型匹配）
        var inspectionRows = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Where(InspectionRecordFilters.Final)
            .Select(fi => new { fi.ProductionBatchId, fi.ProcessName, fi.InspectionDate })
            .ToListAsync();

        var inspectionAgg = inspectionRows
            .GroupBy(fi => (BatchId: fi.ProductionBatchId, Type: ProcessModeToType(fi.ProcessName)))
            .Select(g => new { ProductionBatchId = g.Key.BatchId, Type = g.Key.Type, MaxDate = g.Max(fi => (DateTime?)fi.InspectionDate) })
            .ToList();

        var inspectedKeys = inspectionAgg
            .Select(a => (a.ProductionBatchId, a.Type))
            .ToHashSet();
        var inspectionDateMap = inspectionAgg
            .GroupBy(a => (a.ProductionBatchId, a.Type))
            .ToDictionary(g => g.Key, g => g.Max(a => a.MaxDate));

        // === 2. InventoryBatch 已入库 ProductionBatchNo 集合 ===
        var warehousedBatchNos = await _context.InventoryBatches
            .AsNoTracking()
            .Where(ib => ib.ProductionBatchNo != null)
            .Select(ib => ib.ProductionBatchNo!)
            .Distinct()
            .ToListAsync();

        var warehousedSet = warehousedBatchNos.ToHashSet(StringComparer.OrdinalIgnoreCase);

        // === 3. WorkOrderExecutionSummary ===
        var summaries = await _context.Set<WorkOrderExecutionSummary>()
            .AsNoTracking()
            .Select(s => new SummaryProjection
            {
                WorkOrderNo = s.WorkOrderNo,
                ScheduleStage = s.ScheduleStage,
                UrgencyLevel = s.UrgencyLevel
            })
            .ToListAsync();

        var summaryMap = summaries.ToDictionary(s => s.WorkOrderNo, StringComparer.OrdinalIgnoreCase);

        // === 4. 候选批次：仅批次状态为「成检」（InFinalInspection）===
        var candidates = await _context.ProductionBatches.AsNoTracking()
            .Where(b => b.Status == BatchStatus.InFinalInspection)
            .Select(b => new BatchProjection
            {
                Id = b.Id,
                CreatedTime = b.CreatedTime,
                Status = b.Status,
                ProductionBatchNo = b.ProductionBatchNo,
                PlantGrade = b.PlantGrade,
                Specification = b.Specification,
                LengthStatus = b.LengthStatus,
                WorkOrderNo = b.WorkOrderNo,
                SalesOrderNo = b.SalesOrderNo,
                Salesman = b.Salesman,
                CustomerShortName = b.CustomerShortName,
                ProductionType = b.ProductionType,
                SourceHeatNo = b.SourceHeatNo,
                SourceName = b.SourceName,
                ManufacturingItem = b.ManufacturingItem,
                ManufacturingStatus = b.ManufacturingStatus,
                DeliveryState = b.DeliveryState,
                CutRequirement = b.CutRequirement,
                TheoreticalOutputQty = b.TheoreticalOutputQty,
                TheoreticalOutputWeight = b.TheoreticalOutputWeight,
                TheoreticalUnitWeight = b.TheoreticalUnitWeight,
                ProductUnitWeight = b.ProductUnitWeight
            })
            .ToListAsync();

        if (candidates.Count == 0) return new();

        // === 5. 定尺成品记录（生产支数/重量三态口径）===
        var batchIds = candidates.Select(c => c.Id).ToList();
        var cutRecordsByBatch = new Dictionary<int, List<(int Quantity, int PostCutQuantity)>>();
        foreach (var chunk in ChunkBatchIds(batchIds, 1000))
        {
            // 定尺明细已下沉子表：切后支数逐长度行汇总，预成切不计入成品切割支数
            var cutRows = await _context.ProductionRecords
                .AsNoTracking()
                .Where(pr => chunk.Contains(pr.ProductionBatchId)
                          && pr.SectionName == SectionKeys.CutToLength
                          && pr.ProductStatus == ProductStatuses.Finished)
                .Select(pr => new
                {
                    pr.ProductionBatchId,
                    Quantity = pr.Quantity ?? 0,
                    PostCutQuantity = pr.CutLines
                        .Where(c => c.IsPreCut != true)
                        .Sum(c => c.PostCutQuantity) ?? 0
                })
                .ToListAsync();
            foreach (var r in cutRows)
            {
                if (!cutRecordsByBatch.TryGetValue(r.ProductionBatchId, out var list))
                    cutRecordsByBatch[r.ProductionBatchId] = list = new List<(int, int)>();
                list.Add((r.Quantity, r.PostCutQuantity));
            }
        }

        // === 6b. 批次最近生产记录（「到料日」= 生产完工日，成检排队起点）===
        // 2026-10-18 起成检到料表已删除，到料日改由批次自身派生，仅用于排队展示、不参与等待时长计算。
        var lastRecordByBatch = new Dictionary<int, (DateTime Date, string? Shift)>();
        foreach (var chunk in ChunkBatchIds(batchIds, 1000))
        {
            var recordRows = await _context.ProductionRecords
                .AsNoTracking()
                .Where(pr => chunk.Contains(pr.ProductionBatchId))
                .Select(pr => new { pr.ProductionBatchId, pr.ExecDate, pr.Shift })
                .ToListAsync();
            foreach (var group in recordRows.GroupBy(r => r.ProductionBatchId))
            {
                var last = group.OrderByDescending(r => r.ExecDate).First();
                lastRecordByBatch[group.Key] = (last.ExecDate, last.Shift);
            }
        }

        // === 7. FinalInspections 全量（顶层加载，供两档判定 + 各项检验日期/数量填充复用）===
        var allInspections = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Where(InspectionRecordFilters.Final)
            .Where(fi => batchIds.Contains(fi.ProductionBatchId))
            .ToListAsync();

        var inspectionLookup = allInspections
            .GroupBy(fi => fi.ProductionBatchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        // === 7b. 技术要求（ProductRequirement）→ 各批次要求检验项集合 ===
        // 判定「完成检验待入库」+ 填充「技术要求检验项」组共用；非工单批次兜底 PMI+表检+尺寸
        var requiredByBatch = await BuildRequiredByBatchAsync(candidates);

        // === 8. 组装看板：待检验 / 检验中 / 完成检验待入库 ===
        var result = new List<FinalInspectionPlanDto>();

        foreach (var b in candidates)
        {
            var typeStr = FinalInspectionTypeName;
            var key = (b.Id, typeStr);

            var dto = MapFromBatch(b, summaryMap, cutRecordsByBatch.GetValueOrDefault(b.Id) ?? new List<(int, int)>());
            // 到料日 = 批次最近生产记录执行日（无生产记录时兜底批次创建时间），仅用于排队展示
            dto.ReceiveDate = lastRecordByBatch.TryGetValue(b.Id, out var lastRecord)
                ? lastRecord.Date
                : b.CreatedTime.DateTime;
            dto.MaxInspectionDate = inspectionDateMap.GetValueOrDefault(key);

            // 技术要求检验项（非工单批次兜底 表检；与「完成检验待入库」判定同源）
            // ⚠️ 2026-11-01：「预检」已删除 → 看板行只剩余正式成检要求项一种
            var batchReq = requiredByBatch.GetValueOrDefault(b.Id);
            var required = batchReq?.FinalRequired ?? BuildBaseRequired();
            ApplyRequiredItems(dto, required);

            // 该批次本成检类型是否已有检验记录（成检类型由生产模式名称推导：只认「成检」生产模式）
            var batchInspections = inspectionLookup.GetValueOrDefault(b.Id);
            var hasInspectionForType = batchInspections != null
                && batchInspections.Any(fi => string.Equals(ProcessModeToType(fi.ProcessName), typeStr, StringComparison.OrdinalIgnoreCase));

            // 两档判定：有检验记录 → 检验中（全部要求项检完且未入库 → 完成检验待入库）；无检验记录 → 待检验
            // 2026-10-18 起「待到料」档取消（成检到料已删除，批次进入成检阶段即视为已到料）
            if (hasInspectionForType)
            {
                if (b.ProductionBatchNo != null && warehousedSet.Contains(b.ProductionBatchNo))
                    continue; // 已入库，脱离看板
                dto.KanbanStage = KanbanStageKeys.Inspecting;
                // 该行全部要求项均有本成检类型的检验记录且未入库 → 完成检验待入库
                if (IsAllRequiredInspected(required, batchInspections!, typeStr))
                    dto.KanbanStage = KanbanStageKeys.CompletedAwaitingInbound;
            }
            else
            {
                dto.KanbanStage = KanbanStageKeys.WaitingInspection;
            }

            result.Add(dto);
        }

        // === 9. 批量填充各项检验日期与数量（按「批次+成检类型」匹配）===
        FillInspectionData(result, inspectionLookup);

        return result;
    }

    /// <summary>按「批次+成检类型」填充各项检验日期和数量（与看板行粒度一致）</summary>
    private static void FillInspectionData(List<FinalInspectionPlanDto> result, Dictionary<int, List<QualityInspectionRecord>> inspectionLookup)
    {
        foreach (var dto in result)
        {
            if (!inspectionLookup.TryGetValue(dto.ProductionBatchId, out var inspList) || inspList.Count == 0)
                continue;

            var typeStr = dto.InspectionType?.ToString() ?? nameof(InspectionStage.FormalInspection);
            // ⚠️ 与看板判定（hasInspectionForType）一致：检验记录类型由生产模式名称推导（空=成检），
            // 否则名称为空的记录判定属成检但日期不填充，导致「已检项」被误判为待检
            var matching = inspList
                .Where(fi => string.Equals(ProcessModeToType(fi.ProcessName), typeStr, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matching.Count == 0) continue;

            dto.PmiDate = GetInspectionDate(matching, SectionKeys.PMIInspection);
            dto.VisualDate = GetInspectionDate(matching, SectionKeys.Inspection);
            dto.EndoscopyDate = GetInspectionDate(matching, SectionKeys.Endoscopy);
            dto.HydroDate = GetInspectionDate(matching, SectionKeys.HydrostaticPressure);
            dto.UnderwaterPneumaticDate = GetInspectionDate(matching, SectionKeys.UnderwaterPneumatic);
            dto.EddyCurrentDate = GetInspectionDate(matching, SectionKeys.EddyCurrent);
            dto.UltrasonicDate = GetInspectionDate(matching, SectionKeys.Ultrasonic);
            dto.PortColoringDate = GetInspectionDate(matching, SectionKeys.PortColoring);
            dto.InspectionCount = matching.Select(fi => fi.SectionName).Distinct().Count();
            // 检验支数：按检验项目分组汇总 Quantity，跨检验项目取最大（与原成检追踪口径一致）
            dto.TotalQuantity = matching
                .GroupBy(fi => fi.SectionName)
                .Max(g => (int?)g.Sum(fi => fi.Quantity ?? 0)) ?? 0;
            // ⚠️ 2026-11-02：检验记录不合格口径收敛为单值（严重次品支）→ 归入「入次品库」列承载，
            //    其余各档恒 0（DTO 列保留以兼容前端列配置，勿删）
            dto.DefectReworkQuantity = 0;
            dto.DefectInProcessWarehouseQuantity = 0;
            dto.DefectWarehouseQuantity = 0;
            dto.DefectScrapQuantity = matching.Sum(fi => fi.DefectTotalQuantity ?? 0);
            dto.DefectReturnQuantity = 0;
            // 流转支数（显示名，2026-11-02 由「理论合格支」正名）：检验支数 - 严重次品支（负值归零，防御跨项目重复计数；与原成检追踪口径一致）
            dto.QualifiedQuantity = Math.Max(0, dto.TotalQuantity - dto.DefectScrapQuantity);
        }
    }

    private static FinalInspectionPlanDto MapFromBatch(
        BatchProjection b,
        Dictionary<string, SummaryProjection> summaryMap,
        List<(int Quantity, int PostCutQuantity)> cutRecords)
    {
        var inspectionType = InspectionStage.FormalInspection;

        var dto = new FinalInspectionPlanDto
        {
            ProductionBatchId = b.Id,
            ProductionBatchNo = b.ProductionBatchNo,
            InspectionType = inspectionType,
            // 是否交付态（信息列，随批次当前制造状态实时计算）
            IsDeliveryStatus = !string.IsNullOrEmpty(b.ManufacturingStatus)
                && !string.IsNullOrEmpty(b.DeliveryState)
                && string.Equals(b.ManufacturingStatus, b.DeliveryState, StringComparison.OrdinalIgnoreCase)
                ? "是" : "否",
            ProductionType = string.IsNullOrEmpty(b.ProductionType)
                ? null : EnumHelper.TryParse<ProductionType>(b.ProductionType),
            ManufacturingItem = ParseMaterialType(b.ManufacturingItem),
            ManufacturingStatus = string.IsNullOrEmpty(b.ManufacturingStatus)
                ? null : EnumHelper.TryParse<DeliveryState>(b.ManufacturingStatus),
            DeliveryState = string.IsNullOrEmpty(b.DeliveryState)
                ? null : EnumHelper.TryParse<DeliveryState>(b.DeliveryState),
            PlantGrade = b.PlantGrade,
            Specification = b.Specification,
            LengthStatus = string.IsNullOrEmpty(b.LengthStatus)
                ? null : EnumHelper.TryParse<LengthStatus>(b.LengthStatus),
            SourceHeatNo = b.SourceHeatNo,
            SourceName = b.SourceName,
            WorkOrderNo = b.WorkOrderNo,
            SalesOrderNo = b.SalesOrderNo,
            Salesman = b.Salesman,
            CustomerShortName = b.CustomerShortName
        };

        // 生产支数/生产重量（三态口径，参照原成检追踪 MapSourceToEntity）：
        //   1) 无需成品切割（CutRequirement=false）→ 批次理论成品支数
        //   2) 需成品切割 + 长度状态=定尺 → 定尺成品记录切后支数(PostCutQuantity)汇总
        //   3) 需成品切割 + 长度状态<>定尺 → 定尺成品记录加工支数(Quantity)汇总
        // 生产重量：非定尺=批次理论成品重量；定尺=产品单支重 × 生产支数（单支重缺失回退理论单支重）
        if (b.CutRequirement != true)
        {
            dto.ProductionCutQuantity = b.TheoreticalOutputQty ?? 0;
        }
        else if (b.LengthStatus.IsFixedFamily())
        {
            dto.ProductionCutQuantity = cutRecords.Sum(pr => pr.PostCutQuantity);
        }
        else
        {
            dto.ProductionCutQuantity = cutRecords.Sum(pr => pr.Quantity);
        }

        if (b.LengthStatus.IsFixedFamily())
        {
            var unitWeight = b.ProductUnitWeight ?? b.TheoreticalUnitWeight;
            dto.ProductionWeight = unitWeight.HasValue
                ? unitWeight.Value * dto.ProductionCutQuantity
                : null;
        }
        else
        {
            dto.ProductionWeight = b.TheoreticalOutputWeight;
        }

        // 排程信息（无可空时标记为「无此工单」）
        if (b.WorkOrderNo != null && summaryMap.TryGetValue(b.WorkOrderNo, out var s))
        {
            dto.ScheduleStage = s.ScheduleStage;
            dto.UrgencyLevel = s.UrgencyLevel;
        }
        else
        {
            dto.ScheduleStage = -1;
        }

        return dto;
    }

    // ========== 辅助方法 ==========

    private static DateTime? GetInspectionDate(List<QualityInspectionRecord> inspections, string sectionKey)
    {
        return inspections
            .Where(fi => string.Equals(fi.SectionName, sectionKey, StringComparison.OrdinalIgnoreCase))
            .Max(fi => (DateTime?)fi.InspectionDate);
    }

    /// <summary>
    /// 成检类型常量：2026-11-01 起批次不再存成检类型字段，看板行恒按正式成检处理。
    /// </summary>
    private const string FinalInspectionTypeName = nameof(InspectionStage.FormalInspection);

    /// <summary>
    /// 生产模式名称 → 成检类型（2026-10-18）：名称为空或「成检」→ FormalInspection，其它 → null
    /// ⚠️ 2026-11-01：「预检」已删除，非「成检」生产模式的行不再归类（null，不参与任何类型匹配）。
    /// </summary>
    private static string? ProcessModeToType(string? processName)
        => InspectionModeHelper.IsFinalInspectionMode(processName)
            ? nameof(InspectionStage.FormalInspection)
            : null;

    /// <summary>
    /// 构建各候选批次的「要求检验项」集合（键=批次Id），按成检阶段拆分（预成检要求项/正式成检要求项）：
    /// 9 个成品检验项按 ProductRequirement 2 值枚举（是=要求正式成检 / -=不要求）拆分；
    /// ⚠️ 2026-10-12 枚举收敛为 2 值（删「预」/「预+终」）→ 技术要求不再产生预成检要求项。
    /// 无要求记录（非工单批次）→ 兜底 {表检} 为预成检与正式成检共同要求项（恒必检）。
    /// 关联链（⚠️ OrderItemIds 存的是「项次序号 Sequence」，非 OrderItem.Id）：
    ///   批次 WorkOrderNo → 工单 (WorkOrder.SalesOrderNo, WorkOrder.OrderItemIds)；
    ///   → OrderItem(OrderNumber, Sequence) → OrderItem.Id → ProductRequirement.OrderItemId。
    /// </summary>
    private async Task<Dictionary<int, BatchRequirement>> BuildRequiredByBatchAsync(List<BatchProjection> candidates)
    {
        var result = new Dictionary<int, BatchRequirement>();

        // 工单关联查询（批次无项次信息，一律经工单号取工单）
        var woRefs = new Dictionary<string, (string OrderNo, List<int> Seqs)>(StringComparer.OrdinalIgnoreCase);
        var woNos = candidates.Select(b => b.WorkOrderNo)
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).Distinct().ToList();
        foreach (var chunk in ChunkStrings(woNos, 1000))
        {
            var rows = await _context.WorkOrders.AsNoTracking()
                .Where(w => chunk.Contains(w.WorkOrderNo))
                .Select(w => new { w.WorkOrderNo, w.SalesOrderNo, w.OrderItemIds })
                .ToListAsync();
            foreach (var r in rows)
            {
                if (!woRefs.ContainsKey(r.WorkOrderNo))
                    woRefs[r.WorkOrderNo] = (r.SalesOrderNo ?? "", ParseOrderItemIds(r.OrderItemIds).ToList());
            }
        }

        // 每批次 → (订单号, Sequence 集合)
        var batchRefs = new List<(int BatchId, string OrderNo, List<int> Seqs)>();
        foreach (var b in candidates)
        {
            if (string.IsNullOrWhiteSpace(b.WorkOrderNo)) continue;
            if (!woRefs.TryGetValue(b.WorkOrderNo, out var wo)) continue;
            if (wo.Seqs.Count == 0) continue;
            batchRefs.Add((b.Id, wo.OrderNo, wo.Seqs));
        }

        // (订单号, Sequence) → 要求检验项集合（JOIN OrderItem + ProductRequirement，分块避免 IN 参数上限）
        var requiredByPair = new Dictionary<(string OrderNo, int Seq), BatchRequirement>();
        foreach (var orderGroup in batchRefs
            .SelectMany(r => r.Seqs.Select(s => (OrderNo: r.OrderNo, Seq: s)))
            .GroupBy(p => p.OrderNo, StringComparer.OrdinalIgnoreCase))
        {
            var orderNo = orderGroup.Key;
            var seqs = orderGroup.Select(p => p.Seq).Distinct().ToList();
            foreach (var seqChunk in ChunkBatchIds(seqs, 1000))
            {
                // ⚠️ 订单号走导航：OrderItem.OrderNumber 冗余快照列 UI 创建订单时从未赋值（真库有 NULL 行）
                var oiRows = await _context.OrderItems.AsNoTracking()
                    .Where(oi => oi.SalesOrder.OrderNumber == orderNo && seqChunk.Contains(oi.Sequence))
                    .Select(oi => new { oi.Id, oi.Sequence })
                    .ToListAsync();
                if (oiRows.Count == 0) continue;

                var oiIdChunks = ChunkBatchIds(oiRows.Select(o => o.Id).ToList(), 1000);
                foreach (var oiChunk in oiIdChunks)
                {
                    var reqRows = await _context.ProductRequirements.AsNoTracking()
                        .Where(pr => oiChunk.Contains(pr.OrderItemId))
                        .Select(pr => new RequirementProjection
                        {
                            OrderItemId = pr.OrderItemId,
                            PmiInspection = pr.PmiInspection,
                            SurfaceInspection = pr.SurfaceInspection,
                            Endoscopy = pr.Endoscopy,
                            HydrostaticTest = pr.HydrostaticTest,
                            UnderwaterPressure = pr.UnderwaterPressure,
                            EddyCurrent = pr.EddyCurrent,
                            UltrasonicTest = pr.UltrasonicTest,
                            PortColoring = pr.PortColoring
                        }).ToListAsync();
                    foreach (var r in reqRows)
                    {
                        var oiRow = oiRows.First(o => o.Id == r.OrderItemId);
                        var key = (orderNo, oiRow.Sequence);
                        if (!requiredByPair.TryGetValue(key, out var req))
                            requiredByPair[key] = req = new BatchRequirement();
                        ApplyStage(req, r.PmiInspection, SectionKeys.PMIInspection);
                        ApplyStage(req, r.SurfaceInspection, SectionKeys.Inspection);
                        ApplyStage(req, r.Endoscopy, SectionKeys.Endoscopy);
                        ApplyStage(req, r.HydrostaticTest, SectionKeys.HydrostaticPressure);
                        ApplyStage(req, r.UnderwaterPressure, SectionKeys.UnderwaterPneumatic);
                        ApplyStage(req, r.EddyCurrent, SectionKeys.EddyCurrent);
                        ApplyStage(req, r.UltrasonicTest, SectionKeys.Ultrasonic);
                        ApplyStage(req, r.PortColoring, SectionKeys.PortColoring);
                    }
                }
            }
        }

        // 汇总到批次
        foreach (var b in candidates)
        {
            var req = new BatchRequirement();
            foreach (var r in batchRefs.Where(x => x.BatchId == b.Id))
            {
                foreach (var seq in r.Seqs)
                {
                    if (requiredByPair.TryGetValue((r.OrderNo, seq), out var pair))
                    {
                        req.FinalRequired.UnionWith(pair.FinalRequired);
                    }
                }
            }
            // 无任何要求记录（或全部配为「-」）→ 非工单批次兜底：{表检} 恒必检
            if (req.FinalRequired.Count == 0)
            {
                req.FinalRequired.UnionWith(BuildBaseRequired());
            }
            result[b.Id] = req;
        }
        return result;
    }

    /// <summary>恒必检兜底：表检（非工单批次无技术要求时的默认要求项集合）</summary>
    private static HashSet<string> BuildBaseRequired()
        => new(StringComparer.OrdinalIgnoreCase) { SectionKeys.Inspection };

    /// <summary>按检验阶段将检验项拆入要求集合（是→正式成检要求；-→不要求）
    /// ⚠️ 2026-10-12 枚举收敛为 2 值（删「预」/「预+终」）；
    ///    ⚠️ 2026-11-01「预检」概念已删除，本方法只产生正式成检要求项。</summary>
    private static void ApplyStage(BatchRequirement req, InspectionRequirementStage stage, string sectionKey)
    {
        switch (stage)
        {
            case InspectionRequirementStage.FinalOnly:
                req.FinalRequired.Add(sectionKey);
                break;
            case InspectionRequirementStage.None:
            default:
                break;
        }
    }

    /// <summary>将要求项集合写入 DTO（8 项 bool + 必检项数 ReqCount）</summary>
    private static void ApplyRequiredItems(FinalInspectionPlanDto dto, HashSet<string> required)
    {
        dto.ReqCount = required.Count;
        dto.ReqPmi = required.Contains(SectionKeys.PMIInspection);
        dto.ReqVisual = required.Contains(SectionKeys.Inspection);
        dto.ReqEndoscopy = required.Contains(SectionKeys.Endoscopy);
        dto.ReqHydro = required.Contains(SectionKeys.HydrostaticPressure);
        dto.ReqUnderwater = required.Contains(SectionKeys.UnderwaterPneumatic);
        dto.ReqEddy = required.Contains(SectionKeys.EddyCurrent);
        dto.ReqUltrasonic = required.Contains(SectionKeys.Ultrasonic);
        dto.ReqPortColoring = required.Contains(SectionKeys.PortColoring);
    }

    /// <summary>
    /// 该行类型的已检验项是否覆盖全部要求项。
    /// 已检项 = 该批次**本成检类型**（typeStr，即「成检」生产模式行）的检验记录检验项目去重。
    /// ⚠️ 2026-11-01：「预检」已删除，不再有预/终独立判定。
    /// </summary>
    private static bool IsAllRequiredInspected(HashSet<string> required, List<QualityInspectionRecord> batchInspections, string typeStr)
    {
        var inspected = batchInspections
            .Where(fi => string.Equals(ProcessModeToType(fi.ProcessName), typeStr, StringComparison.OrdinalIgnoreCase))
            .Select(fi => InspectionItemDefs.ToSectionKey(fi.SectionName))
            .Where(k => SectionKeys.IsKey(k))
            .Select(k => k!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return required.IsSubsetOf(inspected);
    }

    /// <summary>逗号分隔的 OrderItemIds → 去非法 int（存的是「项次序号 Sequence」，非 OrderItem.Id）</summary>
    private static IEnumerable<int> ParseOrderItemIds(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) yield break;
        foreach (var part in raw.Split(','))
        {
            if (int.TryParse(part.Trim(), out var id))
                yield return id;
        }
    }

    /// <summary>制造物品字符串 → MaterialType 枚举（参照原成检追踪 ParseMaterialType）</summary>
    private static MaterialType? ParseMaterialType(string? value)
    {
        return value switch
        {
            "OrderFinishedProduct" => MaterialType.OrderFinished,
            "PreparedMaterial" or "PreparedFinished" or "StockFinished" => MaterialType.Finished,
            "SurplusStock" => MaterialType.Surplus,
            "IntermediateProduct" => MaterialType.SemiFinished,
            _ => Enum.TryParse<MaterialType>(value, true, out var r) ? r : null
        };
    }

    private static IEnumerable<List<int>> ChunkBatchIds(List<int> ids, int chunkSize)
    {
        for (int i = 0; i < ids.Count; i += chunkSize)
            yield return ids.GetRange(i, Math.Min(chunkSize, ids.Count - i));
    }

    private static IEnumerable<List<string>> ChunkStrings(List<string> values, int chunkSize)
    {
        for (int i = 0; i < values.Count; i += chunkSize)
            yield return values.GetRange(i, Math.Min(chunkSize, values.Count - i));
    }

    // ========== 中间投影类 ==========

    private class BatchProjection
    {
        public int Id { get; set; }
        public DateTimeOffset CreatedTime { get; set; }
        public BatchStatus Status { get; set; }
        public string? ProductionBatchNo { get; set; }
        public string? PlantGrade { get; set; }
        public string? Specification { get; set; }
        public string? LengthStatus { get; set; }
        public string? WorkOrderNo { get; set; }
        public string? SalesOrderNo { get; set; }
        public string Salesman { get; set; } = "";
        public string? CustomerShortName { get; set; }
        public string? ProductionType { get; set; }
        public string? SourceHeatNo { get; set; }
        public string? SourceName { get; set; }
        public string ManufacturingItem { get; set; } = "";
        public string? ManufacturingStatus { get; set; }
        public string DeliveryState { get; set; } = "";
        public bool CutRequirement { get; set; }
        public int? TheoreticalOutputQty { get; set; }
        public int? TheoreticalOutputWeight { get; set; }
        public decimal? TheoreticalUnitWeight { get; set; }
        public decimal? ProductUnitWeight { get; set; }
    }

    private class SummaryProjection
    {
        public string WorkOrderNo { get; set; } = "";
        public int ScheduleStage { get; set; }
        public string? UrgencyLevel { get; set; }
    }

    private class RequirementProjection
    {
        public int OrderItemId { get; set; }
        public InspectionRequirementStage PmiInspection { get; set; }
        public InspectionRequirementStage SurfaceInspection { get; set; }
        public InspectionRequirementStage Endoscopy { get; set; }
        public InspectionRequirementStage HydrostaticTest { get; set; }
        public InspectionRequirementStage UnderwaterPressure { get; set; }
        public InspectionRequirementStage EddyCurrent { get; set; }
        public InspectionRequirementStage UltrasonicTest { get; set; }
        public InspectionRequirementStage PortColoring { get; set; }
    }

    /// <summary>
    /// 批次要求检验项集合：FinalRequired=成检要求项（看板行显示/判定用）
    /// ⚠️ 2026-11-01：「预检」已删除，PreRequired 一并移除。
    /// </summary>
    private class BatchRequirement
    {
        public HashSet<string> FinalRequired { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
