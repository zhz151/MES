using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Enums;
using MES.Core.Helpers;
using MES.Core.Interfaces.WorkOrder;
using MES.Data;
using MES.Data.Entities.Quality;
using MES.Data.Entities.WorkOrder;
using MES.Services.Helpers;
using MES.Services.Printing;

namespace MES.Services.WorkOrder;

/// <summary>
/// 定尺工单服务（查询）
/// </summary>
public class FixedLengthWorkOrderService : IFixedLengthWorkOrderService
{
    /// <summary>产类=成品（ProductStatusHelper.Calculate 返回的稳定 Key）</summary>
    private const string FinishedProductStatus = ProductStatuses.Finished;

    /// <summary>IN 查询每批参数上限（SQL Server 默认 2100，留余量）</summary>
    private const int BatchInChunkSize = 1000;

    private readonly AppDbContext _context;
    private readonly ILogger<FixedLengthWorkOrderService> _logger;
    private readonly IMemoryCache _cache;

    public FixedLengthWorkOrderService(
        AppDbContext context,
        ILogger<FixedLengthWorkOrderService> logger,
        IMemoryCache cache)
    {
        _context = context;
        _logger = logger;
        _cache = cache;
    }

    public async Task<HashSet<decimal>> GetLengthsByWorkOrderNoAsync(string workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo))
            return new HashSet<decimal>();
        return (await _context.FixedLengthWorkOrders
                .Where(f => f.WorkOrderNo == workOrderNo)
                .Select(f => f.Length)
                .ToListAsync())
            .ToHashSet();
    }

    public async Task<FixedLengthLengthMaps> GetLengthMapsAsync()
    {
        var rows = await _context.FixedLengthWorkOrders
            .Select(f => new { f.WorkOrderNo, f.Length })
            .ToListAsync();
        var maps = new FixedLengthLengthMaps();
        foreach (var r in rows)
        {
            if (!maps.ByWorkOrderNo.TryGetValue(r.WorkOrderNo, out var wo))
                maps.ByWorkOrderNo[r.WorkOrderNo] = wo = new HashSet<decimal>();
            wo.Add(r.Length);
        }
        return maps;
    }

    public async Task<List<FixedLengthWorkOrderListDto>> GetListAsync()
    {
        // 结果缓存：全量聚合（6 次查询 + 2 处全表拉内存）较慢。主要数据源写路径（定尺记录/正式成检/工单 FixedLength 行重建/订单类成品入库）
        // 经 InvalidateCaches 即时失效；此处 60 秒短 TTL 仅兜底执行摘要快照/批次计划等未接失效源的漏网窗口（2026-09-08，原 5 分钟收敛到 60 秒）。
        return await _cache.GetOrCreateAsync(CacheKeys.FixedLengthWorkOrderList, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.FixedLengthListExpiry;
            return await GetListCoreAsync();
        }) ?? new List<FixedLengthWorkOrderListDto>();
    }

    /// <summary>
    /// 主动失效定尺列表缓存。数据源写路径（定尺生产记录/正式尺寸成检/入库/工单重建 FixedLength 行等）调用，
    /// 消除「改完数据回页仍显示旧值」的 5 分钟 TTL 窗口。
    /// </summary>
    public void InvalidateCaches() => _cache.Remove(CacheKeys.FixedLengthWorkOrderList);

    private async Task<List<FixedLengthWorkOrderListDto>> GetListCoreAsync()
    {
        // 1. 全部定尺工单行（工单号升序，长度降序）
        var fixedRows = await _context.FixedLengthWorkOrders
            .OrderBy(f => f.WorkOrderNo).ThenByDescending(f => f.Length)
            .ToListAsync();
        if (fixedRows.Count == 0)
            return new List<FixedLengthWorkOrderListDto>();

        var workOrderNos = fixedRows.Select(f => f.WorkOrderNo)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // 2. 读模型基础信息（每工单一行）
        var summaries = await _context.Set<WorkOrderExecutionSummary>()
            .Where(s => workOrderNos.Contains(s.WorkOrderNo))
            .Select(s => new
            {
                s.WorkOrderNo,
                s.Salesman,
                s.CustomerShortName,
                s.SignDate,
                s.DeliveryDate,
                s.DeliveryState,
                s.PlantGrade,
                s.Specification,
                s.ScheduleStage,
                s.UrgencyLevel
            })
            .ToListAsync();
        var summaryMap = summaries.ToDictionary(
            s => s.WorkOrderNo,
            StringComparer.OrdinalIgnoreCase);

        // 2b. 工单字段（标准牌号/交态/交态附录/壁厚类型）：读模型无列，回查源 WorkOrder（Option B，零迁移、恒实时）。
        //     交态供成品表检/成品入库的「临界成品 vs 订单成品」实时推导（2026-12-06）。
        var workOrderFields = await _context.WorkOrders.AsNoTracking()
            .Where(w => workOrderNos.Contains(w.WorkOrderNo))
            .Select(w => new { w.WorkOrderNo, w.StandardGrade, w.DeliveryState, w.DeliveryStateAppendix, w.WallThicknessType })
            .ToListAsync();
        var workOrderFieldMap = workOrderFields
            .GroupBy(w => w.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // 2c. 订单阶段 + 订单工单分布（本页涉及订单，一次批量取回）
        var salesOrderNos = fixedRows
            .Select(f => f.SalesOrderNo)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var orderStageMap = await OrderStageDistributionHelper.LoadOrderStageMapAsync(_context, salesOrderNos);
        var orderDistributionMap = await OrderStageDistributionHelper.LoadDistributionMapAsync(_context, salesOrderNos);

        // 3. 工单级批次（全部批次最小投影，内存过滤出涉及工单）
        var involvedWorkOrderNos = fixedRows
            .Select(f => f.WorkOrderNo)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var allBatches = await _context.ProductionBatches
            .Select(b => new
            {
                b.Id,
                b.WorkOrderNo,
                b.ManufacturingStatus,
                b.ManufacturingStatusAppendix,
                b.TheoreticalOutputQty,
                b.RealtimeTheoreticalOutputQty,
                b.RealtimePreLossOutputQty,
                b.ProcessInspectionDefectQty,
                b.CutRequirement,
                b.CutExecution,
                b.CutQuantity
            })
            .ToListAsync();
        var batchWorkOrderNoMap = new Dictionary<int, string>();
        // 批次成品归属（2026-12-06）：按「批次制造状态 vs 工单交货状态」实时推导，
        // 供成品表检数据的「临界成品 / 订单成品」二选一（Stock=备料，后续排除）。
        var batchOrderMatchMap = new Dictionary<int, OrderMatch?>();
        var batchesByWorkOrderNo = new Dictionary<string, List<BatchBrief>>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in allBatches)
        {
            var key = b.WorkOrderNo;
            if (!involvedWorkOrderNos.Contains(key)) continue;
            batchWorkOrderNoMap[b.Id] = key;
            var woFieldsForMatch = workOrderFieldMap.GetValueOrDefault(key);
            batchOrderMatchMap[b.Id] = OrderMatchHelper.Resolve(
                MaterialForm.Finished,
                key,
                ParseDeliveryState(b.ManufacturingStatus),
                b.ManufacturingStatusAppendix,
                woFieldsForMatch?.DeliveryState,
                woFieldsForMatch?.DeliveryStateAppendix);
            if (!batchesByWorkOrderNo.TryGetValue(key, out var list))
                batchesByWorkOrderNo[key] = list = new List<BatchBrief>();
            list.Add(new BatchBrief
            {
                Id = b.Id,
                TheoreticalOutputQty = b.TheoreticalOutputQty ?? 0,
                RealtimeOutputQty = b.RealtimeTheoreticalOutputQty ?? 0,
                RealtimePreLossQty = b.RealtimePreLossOutputQty ?? 0,
                ProcessInspectionDefectQty = b.ProcessInspectionDefectQty ?? 0,
                CutRequirement = b.CutRequirement,
                CutExecuted = b.CutExecution == true,
                CutQuantity = b.CutQuantity ?? 0
            });
        }
        var batchIds = batchWorkOrderNoMap.Keys.ToList();

        // 4. 工单级定尺成品记录（分块查询避免 IN 参数超限）
        var cutRecords = new List<CutRecord>();
        foreach (var chunk in Chunk(batchIds, BatchInChunkSize))
        {
            cutRecords.AddRange(await _context.ProductionRecords
                .Where(r => chunk.Contains(r.ProductionBatchId)
                    && r.SectionName == SectionKeys.CutToLength
                    && r.ProductStatus == FinishedProductStatus)
                // 定尺明细已下沉子表：逐长度行展开，预成切不计入成品切割支数
                .SelectMany(r => r.CutLines
                    .Where(c => c.IsPreCut != true)
                    .Select(c => new CutRecord
                    {
                        ProductionBatchId = r.ProductionBatchId,
                        FinishedCutLength = (decimal?)c.FinishedCutLength,
                        PostCutQuantity = c.PostCutQuantity,
                        ExecDate = r.ExecDate
                    }))
                .ToListAsync());
        }

        // 5. 工单级成品表检记录（工段=表检 + 产类=成品 + 定尺长度有值）
        //    2026-12-06：按「表检工段且表检是成品」收口，不再按生产模式名称限定正式成检
        var inspections = new List<InspectionRecord>();
        foreach (var chunk in Chunk(batchIds, BatchInChunkSize))
        {
            inspections.AddRange(await _context.QualityInspectionRecords
                .Where(f => chunk.Contains(f.ProductionBatchId)
                    && f.SectionName == SectionKeys.Inspection
                    && f.ProductStatus == FinishedProductStatus
                    && f.FixedLength != null)
                .Select(f => new InspectionRecord
                {
                    ProductionBatchId = f.ProductionBatchId,
                    FixedLength = f.FixedLength,
                    Quantity = f.Quantity,
                    // 2026-11-02：不合格口径收敛为单值「严重次品支」
                    DefectQuantity = f.DefectTotalQuantity,
                    InspectionDate = f.InspectionDate
                })
                .ToListAsync());
        }

        // 6. 预计算聚合（长度级：成品定尺/成品表检；工单级：盈亏预算/工单批次定尺）
        var cutAggByWorkOrderNo = new Dictionary<string, Dictionary<decimal, LengthCutAgg>>(StringComparer.OrdinalIgnoreCase);
        // 成品表检数据按「临界成品 / 订单成品」分组聚合；组装时同「工单+长度」二选一（有临界只取临界）
        var criticalInspAggByWorkOrderNo = new Dictionary<string, Dictionary<decimal, LengthInspAgg>>(StringComparer.OrdinalIgnoreCase);
        var orderInspAggByWorkOrderNo = new Dictionary<string, Dictionary<decimal, LengthInspAgg>>(StringComparer.OrdinalIgnoreCase);

        // 6a. 成品定尺（按「工单号+长度」聚合切后支数/切割截止日）
        foreach (var rec in cutRecords)
        {
            if (!batchWorkOrderNoMap.TryGetValue(rec.ProductionBatchId, out var key)) continue;

            var len = rec.FinishedCutLength ?? 0;
            if (!cutAggByWorkOrderNo.TryGetValue(key, out var dict))
                cutAggByWorkOrderNo[key] = dict = new Dictionary<decimal, LengthCutAgg>();
            if (!dict.TryGetValue(len, out var cutAgg))
                dict[len] = cutAgg = new LengthCutAgg();
            cutAgg.CutQuantity += rec.PostCutQuantity ?? 0;
            if (rec.ExecDate != default && (cutAgg.CutDeadline == null || rec.ExecDate > cutAgg.CutDeadline))
                cutAgg.CutDeadline = rec.ExecDate;
        }

        // 6b. 成品表检数据（按「工单号+长度」聚合到料/次品/截止日）
        //     2026-12-06：只统计「临界成品 / 订单成品」，备料成品（Stock）排除；
        //     同一「工单+长度」若存在临界成品记录，则只取临界成品，否则取订单成品（两者互斥，避免重复计算）。
        foreach (var rec in inspections)
        {
            if (!batchWorkOrderNoMap.TryGetValue(rec.ProductionBatchId, out var key)) continue;
            if (!batchOrderMatchMap.TryGetValue(rec.ProductionBatchId, out var match)) continue;
            var target = match switch
            {
                OrderMatch.Critical => criticalInspAggByWorkOrderNo,
                OrderMatch.Order => orderInspAggByWorkOrderNo,
                _ => null
            };
            if (target is null) continue;

            var len = ParseLength(rec.FixedLength) ?? 0;
            if (!target.TryGetValue(key, out var dict))
                target[key] = dict = new Dictionary<decimal, LengthInspAgg>();
            if (!dict.TryGetValue(len, out var inspAgg))
                dict[len] = inspAgg = new LengthInspAgg();
            inspAgg.ArrivedQuantity += rec.Quantity ?? 0;
            inspAgg.DefectQuantity += rec.DefectQuantity ?? 0;
            if (rec.InspectionDate != default && (inspAgg.InspectionDeadline == null || rec.InspectionDate > inspAgg.InspectionDeadline))
                inspAgg.InspectionDeadline = rec.InspectionDate;
        }

        // 工单总需求支（该工单下所有定尺行计划支数之和）
        var totalRequirementByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in fixedRows)
        {
            var key = f.WorkOrderNo;
            totalRequirementByKey[key] = totalRequirementByKey.GetValueOrDefault(key) + f.PlannedQuantity;
        }

        // 6c. 工单级：定尺工单盈亏预算（实时成品/预损）+ 工单批次定尺（待定尺/已定尺）
        var batchAggByWorkOrderNo = new Dictionary<string, WorkOrderBatchAgg>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in batchesByWorkOrderNo)
        {
            var agg = new WorkOrderBatchAgg();
            foreach (var b in kvp.Value)
            {
                agg.RealtimeOutputQty += b.RealtimeOutputQty;
                agg.RealtimePreLossQty += b.RealtimePreLossQty;

                if (!b.CutRequirement) continue;
                // 批次成支理论 = 投料成品支 − 过程检次成支
                var theoretical = Math.Max(0, b.TheoreticalOutputQty - b.ProcessInspectionDefectQty);
                if (b.CutExecuted)
                {
                    agg.CutBatchCount++;
                    agg.CutBatchTheoreticalQty += theoretical;
                    agg.CutBatchActualQty += b.CutQuantity;
                }
                else
                {
                    agg.PendingCutBatchCount++;
                    agg.PendingCutBatchQty += theoretical;
                }
            }
            batchAggByWorkOrderNo[kvp.Key] = agg;
        }

        // 6.5 仓库成品入库（工单级聚合：按入库批次工单号归集）
        // 2026-12-06 口径（用户拍板）：
        //   ① 只统计「订单成品区（FG）」内的入库，备料成品区/外来待分流区/不合格区一律不计；
        //   ② 区内按「入库批制造状态快照 vs 工单交货状态」实时推导临界成品 / 订单成品；
        //   ③ 同一「工单+长度」存在临界成品入库则只取临界成品，否则取订单成品（互斥，避免重复计算）。
        // 2026-11-19 借料：切割/检验/入库一律按生产批次工单（A）归集，保证视图内部自洽；
        // 无生产批次号（外购成品等）回落入库工单号。
        // 2026-12-06 免检转入：转入订单成品区后归目标工单，不按源生产批工单归集。
        var criticalInboundAggByWorkOrderNo = new Dictionary<string, Dictionary<decimal, InboundAgg>>(StringComparer.OrdinalIgnoreCase);
        var orderInboundAggByWorkOrderNo = new Dictionary<string, Dictionary<decimal, InboundAgg>>(StringComparer.OrdinalIgnoreCase);
        var inboundBatches = await (
                                    from ib in _context.InventoryBatches
                                    join w in _context.Warehouses on ib.WarehouseId equals w.Id
                                    join pb in _context.ProductionBatches
                                        on ib.ProductionBatchNo equals pb.ProductionBatchNo into pbs
                                    from pb in pbs.DefaultIfEmpty()
                                    where w.Code == WarehouseCodes.FinishedGoods
                                        && ib.MaterialForm == MaterialForm.Finished
                                        && ib.QualityStatus == QualityStatus.Qualified
                                        && ib.MaxLength.HasValue
                                        && (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                                                ? ib.WorkOrderNo
                                                : (pb.WorkOrderNo ?? ib.WorkOrderNo)) != null
                                    select new
                                    {
                                        WorkOrderNo = (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                                            ? ib.WorkOrderNo
                                            : (pb.WorkOrderNo ?? ib.WorkOrderNo)),
                                        ib.MaterialForm,
                                        ib.ManufacturingStatus,
                                        ib.ManufacturingStatusAppendix,
                                        ib.MaxLength,
                                        ib.InitialQuantity,
                                        ib.InboundDate
                                    })
                                    .ToListAsync();
        foreach (var ib in inboundBatches)
        {
            var woKey = ib.WorkOrderNo!;
            if (!involvedWorkOrderNos.Contains(woKey)) continue;
            var woFieldsForMatch = workOrderFieldMap.GetValueOrDefault(woKey);
            var match = OrderMatchHelper.Resolve(
                ib.MaterialForm,
                woKey,
                ParseDeliveryState(ib.ManufacturingStatus),
                ib.ManufacturingStatusAppendix,
                woFieldsForMatch?.DeliveryState,
                woFieldsForMatch?.DeliveryStateAppendix);
            var target = match switch
            {
                OrderMatch.Critical => criticalInboundAggByWorkOrderNo,
                OrderMatch.Order => orderInboundAggByWorkOrderNo,
                _ => null
            };
            if (target is null) continue;

            var len = ib.MaxLength!.Value;
            if (!target.TryGetValue(woKey, out var inDict))
                target[woKey] = inDict = new Dictionary<decimal, InboundAgg>();
            if (!inDict.TryGetValue(len, out var inAgg))
                inDict[len] = inAgg = new InboundAgg();
            inAgg.TotalQty += ib.InitialQuantity;
            if (ib.InboundDate != default && (inAgg.LatestDate == null || ib.InboundDate > inAgg.LatestDate))
                inAgg.LatestDate = ib.InboundDate;
        }

        // 7. 组装明细行（每行 = 工单号 + 长度；定尺/表检/入库为该工单该长度聚合，预算/批定尺为工单级）
        var result = new List<FixedLengthWorkOrderListDto>(fixedRows.Count);
        foreach (var f in fixedRows)
        {
            var woKey = f.WorkOrderNo;

            var summary = summaryMap.GetValueOrDefault(f.WorkOrderNo);
            var woFields = workOrderFieldMap.GetValueOrDefault(f.WorkOrderNo);
            var woAgg = batchAggByWorkOrderNo.GetValueOrDefault(woKey);

            var cutQty = 0;
            DateTime? cutDeadline = null;
            if (cutAggByWorkOrderNo.TryGetValue(woKey, out var cutDict)
                && cutDict.TryGetValue(f.Length, out var cutAgg))
            {
                cutQty = cutAgg.CutQuantity;
                cutDeadline = cutAgg.CutDeadline;
            }

            // 成品表检数据（工单+长度）：临界成品优先，无临界才取订单成品（互斥）
            var arrQty = 0;
            var defectQty = 0;
            DateTime? inspDeadline = null;
            if (TryGetLengthAgg(criticalInspAggByWorkOrderNo, woKey, f.Length, out var inspAgg)
                || TryGetLengthAgg(orderInspAggByWorkOrderNo, woKey, f.Length, out inspAgg))
            {
                arrQty = inspAgg.ArrivedQuantity;
                defectQty = inspAgg.DefectQuantity;
                inspDeadline = inspAgg.InspectionDeadline;
            }

            // 成品入库（工单+长度 级）：临界成品优先，无临界才取订单成品（互斥）
            var inboundQty = 0;
            DateTime? inboundDeadline = null;
            if (TryGetLengthAgg(criticalInboundAggByWorkOrderNo, woKey, f.Length, out var inAgg)
                || TryGetLengthAgg(orderInboundAggByWorkOrderNo, woKey, f.Length, out inAgg))
            {
                inboundQty = inAgg.TotalQty;
                inboundDeadline = inAgg.LatestDate;
            }

            result.Add(new FixedLengthWorkOrderListDto
            {
                WorkOrderNo = f.WorkOrderNo,
                Length = f.Length,
                PlannedQuantity = f.PlannedQuantity,
                Salesman = summary?.Salesman ?? string.Empty,
                CustomerShortName = summary?.CustomerShortName ?? string.Empty,
                SignDate = summary?.SignDate ?? default,
                DeliveryDate = summary?.DeliveryDate ?? default,
                SalesOrderNo = f.SalesOrderNo,
                DeliveryState = string.IsNullOrEmpty(summary?.DeliveryState)
                    ? default
                    : Enum.Parse<DeliveryState>(summary.DeliveryState),
                DeliveryStateAppendix = woFields?.DeliveryStateAppendix,
                StandardGrade = woFields?.StandardGrade,
                PlantGrade = summary?.PlantGrade ?? string.Empty,
                Specification = summary?.Specification ?? string.Empty,
                WallThicknessType = woFields?.WallThicknessType ?? default,
                OrderScheduleStage = !string.IsNullOrWhiteSpace(f.SalesOrderNo) && orderStageMap.TryGetValue(f.SalesOrderNo!, out var orderStage)
                    ? orderStage
                    : null,
                OrderWorkOrderDistribution = string.IsNullOrWhiteSpace(f.SalesOrderNo)
                    ? null
                    : orderDistributionMap.GetValueOrDefault(f.SalesOrderNo!),
                ScheduleStage = summary?.ScheduleStage ?? 0,
                UrgencyLevel = summary?.UrgencyLevel,
                // 定尺工单盈亏预算（工单级）
                TotalRequirement = totalRequirementByKey.GetValueOrDefault(woKey),
                RealtimeOutputQty = woAgg?.RealtimeOutputQty ?? 0,
                RealtimePreLossQty = woAgg?.RealtimePreLossQty ?? 0,
                // 工单批次定尺（工单级）
                PendingCutBatchCount = woAgg?.PendingCutBatchCount ?? 0,
                PendingCutBatchQty = woAgg?.PendingCutBatchQty ?? 0,
                CutBatchCount = woAgg?.CutBatchCount ?? 0,
                CutBatchTheoreticalQty = woAgg?.CutBatchTheoreticalQty ?? 0,
                CutBatchActualQty = woAgg?.CutBatchActualQty ?? 0,
                // 成品定尺（工单+长度）
                CutDeadline = cutDeadline,
                CutQuantity = cutQty,
                // 成品表检数据（工单+长度）
                InspectionDeadline = inspDeadline,
                ArrivedQuantity = arrQty,
                DefectQuantity = defectQty,
                // 成品入库（工单+长度）
                InboundDeadline = inboundDeadline,
                InboundQuantity = inboundQty,
            });
        }

        return result;
    }

    /// <summary>生成打印 PDF（Mode B ⓪：前端已准备数据，枚举字段已转中文）</summary>
    public Task<byte[]> PrintFileAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        var pdfBytes = TablePrintHelper.GeneratePdf(title, items, columns);
        return Task.FromResult(pdfBytes);
    }

    private static IEnumerable<List<int>> Chunk(IReadOnlyList<int> source, int size)
    {
        for (var i = 0; i < source.Count; i += size)
        {
            var count = Math.Min(size, source.Count - i);
            var chunk = new List<int>(count);
            for (var j = 0; j < count; j++)
                chunk.Add(source[i + j]);
            yield return chunk;
        }
    }

    private static decimal? ParseLength(string? fixedLength)
    {
        if (string.IsNullOrWhiteSpace(fixedLength)) return null;
        var s = fixedLength.Trim();
        if (s.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
            s = s[..^2].Trim();
        return decimal.TryParse(s, out var value) ? value : null;
    }

    /// <summary>解析制造状态/交货状态字符串（空串或非法值返回 null）。</summary>
    private static DeliveryState? ParseDeliveryState(string? value)
        => Enum.TryParse<DeliveryState>(value, out var ds) ? ds : null;

    /// <summary>
    /// 按「工单号+长度」取聚合，返回是否存在该键（临界成品优先、订单成品兜底的二选一用）。
    /// </summary>
    private static bool TryGetLengthAgg<T>(
        Dictionary<string, Dictionary<decimal, T>> source,
        string workOrderNo,
        decimal length,
        out T agg) where T : class
    {
        if (source.TryGetValue(workOrderNo, out var dict)
            && dict.TryGetValue(length, out var found))
        {
            agg = found;
            return true;
        }
        agg = null!;
        return false;
    }

    private sealed class BatchBrief
    {
        public int Id { get; set; }
        public int TheoreticalOutputQty { get; set; }
        public int RealtimeOutputQty { get; set; }
        public int RealtimePreLossQty { get; set; }
        public int ProcessInspectionDefectQty { get; set; }
        public bool CutRequirement { get; set; }
        public bool CutExecuted { get; set; }
        public int CutQuantity { get; set; }
    }

    private sealed class LengthCutAgg
    {
        public int CutQuantity { get; set; }
        public DateTime? CutDeadline { get; set; }
    }

    private sealed class LengthInspAgg
    {
        public int ArrivedQuantity { get; set; }
        public int DefectQuantity { get; set; }
        public DateTime? InspectionDeadline { get; set; }
    }

    /// <summary>工单级批次聚合：盈亏预算（实时成品/预损）+ 批次定尺（待定尺/已定尺）</summary>
    private sealed class WorkOrderBatchAgg
    {
        public int RealtimeOutputQty { get; set; }
        public int RealtimePreLossQty { get; set; }
        public int PendingCutBatchCount { get; set; }
        public int PendingCutBatchQty { get; set; }
        public int CutBatchCount { get; set; }
        public int CutBatchTheoreticalQty { get; set; }
        public int CutBatchActualQty { get; set; }
    }

    /// <summary>成品入库聚合（订单成品区内按「工单+长度」汇总支数/截止日）</summary>
    private sealed class InboundAgg
    {
        public int TotalQty { get; set; }
        public DateTime? LatestDate { get; set; }
    }

    private class CutRecord
    {
        public int ProductionBatchId { get; set; }
        public decimal? FinishedCutLength { get; set; }
        public int? PostCutQuantity { get; set; }
        public DateTime ExecDate { get; set; }
    }

    private class InspectionRecord
    {
        public int ProductionBatchId { get; set; }
        public string? FixedLength { get; set; }
        public int? Quantity { get; set; }
        /// <summary>严重次品支（2026-11-02 起由三档流向支合并为单值）</summary>
        public int? DefectQuantity { get; set; }
        public DateTime InspectionDate { get; set; }
    }
}
