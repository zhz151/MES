using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Enums;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.WorkOrder;
using MES.Data;
using MES.Data.Entities.Quality;
using MES.Data.Entities.WorkOrder;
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
    private readonly IConfigParameterService _configService;

    public FixedLengthWorkOrderService(
        AppDbContext context,
        ILogger<FixedLengthWorkOrderService> logger,
        IMemoryCache cache,
        IConfigParameterService configService)
    {
        _context = context;
        _logger = logger;
        _cache = cache;
        _configService = configService;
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

        // 主号切割偏差阈值（配置 FixedLengthCutRatio/CutDeviationRatio 驱动，默认 3.5%；主号汇总数据比批次单批次 5% 更严）
        var cutDeviationRatio = await GetCutDeviationRatioAsync();

        var workOrderNos = fixedRows.Select(f => f.WorkOrderNo)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // 2. 读模型基础信息（每工单一行，主号下各工单基础信息一致）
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

        // 2b. 工单三字段（标准牌号/交态附录/壁厚类型）：读模型无列，回查源 WorkOrder（Option B，零迁移、恒实时）
        var workOrderFields = await _context.WorkOrders.AsNoTracking()
            .Where(w => workOrderNos.Contains(w.WorkOrderNo))
            .Select(w => new { w.WorkOrderNo, w.StandardGrade, w.DeliveryStateAppendix, w.WallThicknessType })
            .ToListAsync();
        var workOrderFieldMap = workOrderFields
            .GroupBy(w => w.WorkOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // 3. 工单级批次（全部批次最小投影，内存过滤出涉及工单）
        var involvedWorkOrderNos = fixedRows
            .Select(f => f.WorkOrderNo)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var allBatches = await _context.ProductionBatches
            .Select(b => new { b.Id, b.WorkOrderNo, b.TheoreticalOutputQty, b.CutRequirement })
            .ToListAsync();
        var batchWorkOrderNoMap = new Dictionary<int, string>();
        var batchCutReqMap = new Dictionary<int, bool>();
        var batchesByWorkOrderNo = new Dictionary<string, List<BatchBrief>>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in allBatches)
        {
            var key = b.WorkOrderNo;
            if (!involvedWorkOrderNos.Contains(key)) continue;
            batchWorkOrderNoMap[b.Id] = key;
            batchCutReqMap[b.Id] = b.CutRequirement;
            if (!batchesByWorkOrderNo.TryGetValue(key, out var list))
                batchesByWorkOrderNo[key] = list = new List<BatchBrief>();
            list.Add(new BatchBrief { Id = b.Id, TheoreticalOutputQty = b.TheoreticalOutputQty ?? 0 });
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

        // 5. 工单级成检记录（检验项目=表检 + 成检类型=正式成检 + 定尺长度有值）
        //    2026-10-18：「尺寸」已并入「表检」，原按尺寸聚合恒空，改为表检
        var inspections = new List<InspectionRecord>();
        foreach (var chunk in Chunk(batchIds, BatchInChunkSize))
        {
            inspections.AddRange(await _context.QualityInspectionRecords
                .Where(f => chunk.Contains(f.ProductionBatchId)
                    && f.SectionName == nameof(SectionKeys.Inspection)
                    // 正式成检（2026-10-18 起由生产模式名称判定）：名称为空或「成检」
                    && (f.ProcessName == null || f.ProcessName == "" || f.ProcessName == ProcessKeys.AdditionalFinalInspection)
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

        // 6. 预计算工单级聚合（每工单：长度级切割/成检 + 总现况）
        var cutAggByWorkOrderNo = new Dictionary<string, Dictionary<decimal, LengthCutAgg>>(StringComparer.OrdinalIgnoreCase);
        var inspAggByWorkOrderNo = new Dictionary<string, Dictionary<decimal, LengthInspAgg>>(StringComparer.OrdinalIgnoreCase);
        var workOrderAggByKey = new Dictionary<string, WorkOrderAgg>(StringComparer.OrdinalIgnoreCase);

        foreach (var rec in cutRecords)
        {
            if (!batchWorkOrderNoMap.TryGetValue(rec.ProductionBatchId, out var key)) continue;

            if (!workOrderAggByKey.TryGetValue(key, out var agg))
                workOrderAggByKey[key] = agg = new WorkOrderAgg();
            agg.CutBatchIds.Add(rec.ProductionBatchId);
            agg.CutActual += rec.PostCutQuantity ?? 0;

            var len = rec.FinishedCutLength ?? 0;
            if (!cutAggByWorkOrderNo.TryGetValue(key, out var dict))
                cutAggByWorkOrderNo[key] = dict = new Dictionary<decimal, LengthCutAgg>();
            if (!dict.TryGetValue(len, out var cutAgg))
                dict[len] = cutAgg = new LengthCutAgg();
            cutAgg.CutQuantity += rec.PostCutQuantity ?? 0;
            if (rec.ExecDate != default && (cutAgg.CutDeadline == null || rec.ExecDate > cutAgg.CutDeadline))
                cutAgg.CutDeadline = rec.ExecDate;
        }

        foreach (var rec in inspections)
        {
            if (!batchWorkOrderNoMap.TryGetValue(rec.ProductionBatchId, out var key)) continue;

            if (!workOrderAggByKey.TryGetValue(key, out var agg))
                workOrderAggByKey[key] = agg = new WorkOrderAgg();
            agg.Defect += rec.DefectQuantity ?? 0;

            var len = ParseLength(rec.FixedLength) ?? 0;
            if (!inspAggByWorkOrderNo.TryGetValue(key, out var dict))
                inspAggByWorkOrderNo[key] = dict = new Dictionary<decimal, LengthInspAgg>();
            if (!dict.TryGetValue(len, out var inspAgg))
                dict[len] = inspAgg = new LengthInspAgg();
            inspAgg.ArrivedQuantity += rec.Quantity ?? 0;
            if (batchCutReqMap.TryGetValue(rec.ProductionBatchId, out var isCut) && isCut)
                inspAgg.CutArrivedQuantity += rec.Quantity ?? 0;
            else
                inspAgg.NonCutArrivedQuantity += rec.Quantity ?? 0;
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

        // 6.5 仓库成品入库（工单级聚合：按入库批次工单号归集）
        var inboundAggByWorkOrderNo = new Dictionary<string, Dictionary<decimal, InboundAgg>>(StringComparer.OrdinalIgnoreCase);
        var inboundBatches = await _context.InventoryBatches
                                    .Where(ib => ib.WorkOrderNo != null
                                        && (ib.MaterialType == InventoryMaterialTypes.OrderFinished
                                            || ib.MaterialType == InventoryMaterialTypes.CriticalFinished)
                                        && ib.MaxLength.HasValue)
                                    .Select(ib => new
                                    {
                                        ib.WorkOrderNo,
                                        ib.MaterialType,
                                        ib.MaxLength,
                                        ib.InitialQuantity,
                                        ib.InboundDate
                                    })
                                    .ToListAsync();
        foreach (var ib in inboundBatches)
        {
            var woKey = ib.WorkOrderNo!;
            if (!involvedWorkOrderNos.Contains(woKey)) continue;
            var len = ib.MaxLength!.Value;
            if (!inboundAggByWorkOrderNo.TryGetValue(woKey, out var inDict))
                inboundAggByWorkOrderNo[woKey] = inDict = new Dictionary<decimal, InboundAgg>();
            if (!inDict.TryGetValue(len, out var inAgg))
                inDict[len] = inAgg = new InboundAgg();
            if (ib.MaterialType == InventoryMaterialTypes.CriticalFinished)
            {
                inAgg.SpecialQty += ib.InitialQuantity;
                if (ib.InboundDate != default && (inAgg.SpecialDate == null || ib.InboundDate > inAgg.SpecialDate))
                    inAgg.SpecialDate = ib.InboundDate;
            }
            else
            {
                inAgg.OrderFinishedQty += ib.InitialQuantity;
                if (ib.InboundDate != default && (inAgg.OrderFinishedDate == null || ib.InboundDate > inAgg.OrderFinishedDate))
                    inAgg.OrderFinishedDate = ib.InboundDate;
            }
        }

        // 7. 组装明细行（每行 = 工单号 + 长度，切割/成检为该工单该长度聚合）
        var result = new List<FixedLengthWorkOrderListDto>(fixedRows.Count);
        foreach (var f in fixedRows)
        {
            var woKey = f.WorkOrderNo;

            var summary = summaryMap.GetValueOrDefault(f.WorkOrderNo);
            var woFields = workOrderFieldMap.GetValueOrDefault(f.WorkOrderNo);
            var mainAgg = workOrderAggByKey.GetValueOrDefault(woKey);
            var batches = batchesByWorkOrderNo.GetValueOrDefault(woKey);
            var cutBatchIds = mainAgg?.CutBatchIds ?? new HashSet<int>();

            var cutQty = 0;
            DateTime? cutDeadline = null;
            if (cutAggByWorkOrderNo.TryGetValue(woKey, out var cutDict)
                && cutDict.TryGetValue(f.Length, out var cutAgg))
            {
                cutQty = cutAgg.CutQuantity;
                cutDeadline = cutAgg.CutDeadline;
            }

            var arrQty = 0;
            var cutArrQty = 0;
            var nonCutArrQty = 0;
            var defectQty = 0;
            DateTime? inspDeadline = null;
            if (inspAggByWorkOrderNo.TryGetValue(woKey, out var inspDict)
                && inspDict.TryGetValue(f.Length, out var inspAgg))
            {
                arrQty = inspAgg.ArrivedQuantity;
                cutArrQty = inspAgg.CutArrivedQuantity;
                nonCutArrQty = inspAgg.NonCutArrivedQuantity;
                defectQty = inspAgg.DefectQuantity;
                inspDeadline = inspAgg.InspectionDeadline;
            }

            // 成品入库（工单+长度 级，与成检口径一致；物料类型按**交态附录**区分：U型管=CriticalFinished，非U型管=OrderFinished）
            // 2026-10-16：原按交货状态枚举判 U型管（枚举已收窄为 4 档、形状归交态附录）→ 改判附录 = "U型管"
            var isUTube = string.Equals(woFields?.DeliveryStateAppendix, DeliveryStateAppendixKeys.UTube, StringComparison.OrdinalIgnoreCase);
            var inboundQty = 0;
            DateTime? inboundDeadline = null;
            if (inboundAggByWorkOrderNo.TryGetValue(woKey, out var inDict)
                && inDict.TryGetValue(f.Length, out var inAgg))
            {
                if (isUTube)
                {
                    inboundQty = inAgg.SpecialQty;
                    inboundDeadline = inAgg.SpecialDate;
                }
                else
                {
                    inboundQty = inAgg.OrderFinishedQty;
                    inboundDeadline = inAgg.OrderFinishedDate;
                }
            }

            // 总现况分析（工单级；三档划分：无需切割 + 需切未切 + 切割理论 = 总投料）
            var totalInput = batches?.Sum(b => b.TheoreticalOutputQty) ?? 0;
            var noCutQty = batches?
                .Where(b => batchCutReqMap.TryGetValue(b.Id, out var noCutReq) && !noCutReq)
                .Sum(b => b.TheoreticalOutputQty) ?? 0;
            var needCutUncutQty = batches?
                .Where(b => !cutBatchIds.Contains(b.Id)
                    && batchCutReqMap.TryGetValue(b.Id, out var needCutReq) && needCutReq)
                .Sum(b => b.TheoreticalOutputQty) ?? 0;
            var cutTheoretical = batches?
                .Where(b => cutBatchIds.Contains(b.Id)
                    && batchCutReqMap.TryGetValue(b.Id, out var cutReq) && cutReq)
                .Sum(b => b.TheoreticalOutputQty) ?? 0;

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
                ScheduleStage = summary?.ScheduleStage ?? 0,
                UrgencyLevel = summary?.UrgencyLevel,
                CutDeadline = cutDeadline,
                CutQuantity = cutQty,
                InspectionDeadline = inspDeadline,
                ArrivedQuantity = arrQty,
                CutArrivedQuantity = cutArrQty,
                NonCutArrivedQuantity = nonCutArrQty,
                DefectQuantity = defectQty,
                InboundDeadline = inboundDeadline,
                InboundQuantity = inboundQty,
                TotalRequirement = totalRequirementByKey.GetValueOrDefault(woKey),
                TotalInput = totalInput,
                NoCutQty = noCutQty,
                NeedCutUncutQty = needCutUncutQty,
                CutTheoretical = cutTheoretical,
                CutActual = mainAgg?.CutActual ?? 0,
                Defect = mainAgg?.Defect ?? 0,
                CutDeviationRatio = cutDeviationRatio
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

    /// <summary>主号切割偏差判定阈值：读 ConfigParameter 类目 FixedLengthCutRatio 键 CutDeviationRatio，缺行用默认 3.5%（每次全量重组列表时读一次，列表缓存 60s 内不重复查询）</summary>
    private async Task<decimal> GetCutDeviationRatioAsync()
    {
        var map = await _configService.GetConfigMapAsync(FixedLengthCutConfigKeys.Category);
        return map.TryGetValue(FixedLengthCutConfigKeys.CutDeviationRatioKey, out var v)
            ? v
            : FixedLengthCutConfigKeys.CutDeviationRatioDefault;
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

    private sealed class BatchBrief
    {
        public int Id { get; set; }
        public int TheoreticalOutputQty { get; set; }
    }

    private sealed class LengthCutAgg
    {
        public int CutQuantity { get; set; }
        public DateTime? CutDeadline { get; set; }
    }

    private sealed class LengthInspAgg
    {
        public int ArrivedQuantity { get; set; }
        public int CutArrivedQuantity { get; set; }
        public int NonCutArrivedQuantity { get; set; }
        public int DefectQuantity { get; set; }
        public DateTime? InspectionDeadline { get; set; }
    }

    private sealed class WorkOrderAgg
    {
        public HashSet<int> CutBatchIds { get; } = new();
        public int CutActual { get; set; }
        public int Defect { get; set; }
    }

    /// <summary>成品入库聚合（按物料类型区分 U型管/非U型管）</summary>
    private sealed class InboundAgg
    {
        public int OrderFinishedQty { get; set; }
        public DateTime? OrderFinishedDate { get; set; }
        public int SpecialQty { get; set; }
        public DateTime? SpecialDate { get; set; }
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
