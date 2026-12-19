using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Data;

namespace MES.Services.Order;

/// <summary>
/// 生产投料产出查询服务（只读，2026-12 改版：完全对齐订单进度树简化口径）。
/// 聚合维度：按「订单完成月」跨订单聚合，另提供「工单数」单元格下钻明细。
///
/// 1) 订单完成月 = 该订单**全部工单完成**（订单级 ScheduleStage==1，归并序同 OrderService.RefreshByOrderIdAsync）
///    时各工单 WarehousingEndDate 的最大值 —— 即订单列表「执行关注=工单完成」档下「预计完成」列
///    （绿色 Chip）的同一取值，业务上是真实入库完成时点（WarehousingEndDate = Max(InventoryBatch.InboundDate)）。
/// 2) 口径（与订单进度树「生产投料产出」同源，仅三类生产批次：荒管生产 + 半成品生产 + 库料改制）：
///    - 投料量 = Σ 三类生产批次 InputWeight（null 视为 0，不扣退货、不扣源批来自成品区/余料库部分）；
///    - 产出按库存批主批号/附加批号命中三类生产批次 → 整包归所命中批次工单：
///      产出成品 = 订单成品区（FG）合格成品（订+临合计）、备料 = 备料成品区（FG_STOCK）合格成品、
///      余料 = 余料库（WIP）合格、次品/废品 = 相关库房 Defect / Scrap 合计（已合并 8 叶为两列，不扣退货）；
///    - 非合格料 QualityStatus=null 不计；InitialWeight ≤0 跳过。
/// 3) 四比率（前端显示；分母均为投料量，投料量 ≤0 时全部 null）：
///    总产出率 =（产出成品+备料+余料+次品+废品）÷ 投料量；正品率 = 产出成品 ÷ 投料量；
///    余备率 =（余料+备料）÷ 投料量；次废率 =（次品+废品）÷ 投料量。
/// 4) 工单数 = 该完成月（或区间）内完成订单中拥有三类生产批次的工单数；某月无此类工单则整行不显示。
/// </summary>
public class OrderThroughputQueryService : IOrderThroughputQueryService
{
    private readonly AppDbContext _context;
    private readonly IConfigParameterService? _configService;

    public OrderThroughputQueryService(AppDbContext context, IConfigParameterService? configService = null)
    {
        _context = context;
        _configService = configService;
    }

    /// <summary>默认报表窗口：最近 N 个月（含当月，配置 OrderThreshold/ThroughputWindowMonths，默认 12）；未传日期区间时生效</summary>
    private async Task<int> ResolveWindowMonthsAsync()
    {
        if (_configService == null) return OrderThresholdKeys.ResolveThroughputWindowMonths(null);
        var map = await _configService.GetConfigMapAsync(OrderThresholdKeys.Category);
        return OrderThresholdKeys.ResolveThroughputWindowMonths(
            map.TryGetValue(OrderThresholdKeys.ThroughputWindowMonthsKey, out var v) ? v : null);
    }

    public async Task<OrderThroughputSummaryDto> GetMonthlySummaryAsync(
        DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        var result = new OrderThroughputSummaryDto();

        // 日期区间模式：任一端有值即启用（按订单真实完成日落入 [from, to] 闭区间）；两端皆空 = 默认最近 12 个月
        var rangeMode = dateFrom.HasValue || dateTo.HasValue;

        var agg = await LoadAggregateAsync(dateFrom, dateTo);
        if (agg == null)
            return result;

        // 区间模式：整个所选区间聚合为**同一行**（首列显示所选范围）；默认模式：按「完成月」分行
        var byMonth = new Dictionary<string, OrderThroughputMonthDto>(StringComparer.Ordinal);
        foreach (var (order, doneAt) in agg.DoneByOrder)
        {
            var workOrderBuckets = agg.GetOrderBuckets(order);
            if (workOrderBuckets.Count == 0)
                continue;

            var month = rangeMode ? RangeRowKey : doneAt.ToString("yyyy-MM");
            if (!byMonth.TryGetValue(month, out var row))
            {
                row = new OrderThroughputMonthDto { Month = month };
                byMonth[month] = row;
            }

            foreach (var bucket in workOrderBuckets.Values)
            {
                row.WorkOrderCount++;
                row.InputWeight += bucket.InputWeight;
                row.FinishedWeight += bucket.FinishedWeight;
                row.PreparedWeight += bucket.PreparedWeight;
                row.SurplusWeight += bucket.SurplusWeight;
                row.DefectWeight += bucket.DefectWeight;
                row.ScrapWeight += bucket.ScrapWeight;
            }
        }

        foreach (var row in byMonth.Values)
        {
            (row.TotalOutputRate, row.QualifiedRate, row.SurplusPreparedRate, row.DefectScrapRate) = ComputeRates(
                row.InputWeight, row.FinishedWeight, row.PreparedWeight,
                row.SurplusWeight, row.DefectWeight, row.ScrapWeight);
        }

        result.Months = byMonth.Values
            .Where(r => r.WorkOrderCount > 0)
            .OrderBy(r => r.Month, StringComparer.Ordinal)
            .ToList();

        // 区间模式：聚合行首列改显示所选范围文本（未指定端显示「不限」）
        if (rangeMode && byMonth.TryGetValue(RangeRowKey, out var rangeRow))
            rangeRow.Month = BuildRangeText(dateFrom, dateTo);

        return result;
    }

    public async Task<List<OrderThroughputOrderDto>> GetOrderDetailsAsync(
        string? month = null, DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        var rangeMode = dateFrom.HasValue || dateTo.HasValue;

        // 默认模式必须给出月度行键（yyyy-MM）；区间模式由 dateFrom/dateTo 界定，忽略 month
        if (!rangeMode && string.IsNullOrWhiteSpace(month))
            return [];

        var agg = await LoadAggregateAsync(dateFrom, dateTo);
        if (agg == null)
            return [];

        // 命中该行的订单：① 必须拥有三类生产批次的工单（与月度行 WorkOrderCount 同一判据）；
        // ② 区间模式 = 区间内全部订单；默认模式 = 完成月相符者。
        var matched = agg.DoneByOrder
            .Where(kv => agg.GetOrderBuckets(kv.Key).Count > 0)
            .Where(kv => rangeMode || string.Equals(kv.Value.ToString("yyyy-MM"), month!.Trim(), StringComparison.Ordinal))
            .ToList();
        if (matched.Count == 0)
            return [];

        var orderNos = matched.Select(kv => kv.Key).ToList();

        // 订单头字段（订单号 → OrderListSummary；读模型缺行时头字段留空，不影响各量）
        var summaries = await _context.OrderListSummaries.AsNoTracking()
            .Where(s => orderNos.Contains(s.OrderNumber))
            .Select(s => new
            {
                s.OrderId,
                s.OrderNumber,
                s.SignDate,
                s.Salesman,
                s.CustomerShortName,
                s.DeliveryEnd,
                s.HasDelayPenalty,
                s.TotalContractWeight,
                s.ItemCount,
            })
            .ToListAsync();
        var headByOrder = new Dictionary<string, OrderHead>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in summaries)
        {
            headByOrder[s.OrderNumber] = new OrderHead(
                s.OrderId, s.SignDate, s.Salesman, s.CustomerShortName, s.DeliveryEnd,
                s.HasDelayPenalty, s.TotalContractWeight, s.ItemCount);
        }

        var rows = new List<OrderThroughputOrderDto>(matched.Count);
        foreach (var (order, doneAt) in matched)
        {
            headByOrder.TryGetValue(order, out var head);
            var workOrderBuckets = agg.GetOrderBuckets(order);
            var dto = new OrderThroughputOrderDto
            {
                OrderId = head?.OrderId ?? 0,
                OrderNumber = order,
                CompletedDate = doneAt,
                SignDate = head?.SignDate ?? default,
                Salesman = head?.Salesman,
                CustomerShortName = head?.CustomerShortName,
                DeliveryEnd = head?.DeliveryEnd,
                HasDelayPenalty = head?.HasDelayPenalty ?? false,
                TotalContractWeight = head?.TotalContractWeight ?? 0,
                ItemCount = head?.ItemCount ?? 0,
                WorkOrders = BuildWorkOrders(workOrderBuckets),
            };

            foreach (var w in dto.WorkOrders)
            {
                dto.InputWeight += w.InputWeight;
                dto.FinishedWeight += w.FinishedWeight;
                dto.PreparedWeight += w.PreparedWeight;
                dto.SurplusWeight += w.SurplusWeight;
                dto.DefectWeight += w.DefectWeight;
                dto.ScrapWeight += w.ScrapWeight;
            }
            (dto.TotalOutputRate, dto.QualifiedRate, dto.SurplusPreparedRate, dto.DefectScrapRate) = ComputeRates(
                dto.InputWeight, dto.FinishedWeight, dto.PreparedWeight,
                dto.SurplusWeight, dto.DefectWeight, dto.ScrapWeight);
            rows.Add(dto);
        }

        // 行序：完成日早 → 晚，同日按订单号（与报表行内其它下钻弹窗的稳定排序一致）
        return rows
            .OrderBy(r => r.CompletedDate)
            .ThenBy(r => r.OrderNumber, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>区间模式聚合行的临时键（不参与排序展示，最终替换为范围文本）</summary>
    private const string RangeRowKey = "__range__";

    /// <summary>下钻明细的订单头字段（OrderListSummary 读模型投影；读模型缺行时整组缺省为 0/null）</summary>
    private sealed record OrderHead(
        int OrderId, DateTime SignDate, string? Salesman, string? CustomerShortName,
        DateTime? DeliveryEnd, bool HasDelayPenalty, int TotalContractWeight, int ItemCount);

    /// <summary>单个工单的投料产出六项量</summary>
    private sealed class ThroughputBucket
    {
        public decimal InputWeight { get; set; }
        public decimal FinishedWeight { get; set; }
        public decimal PreparedWeight { get; set; }
        public decimal SurplusWeight { get; set; }
        public decimal DefectWeight { get; set; }
        public decimal ScrapWeight { get; set; }
    }

    /// <summary>全部完成订单的聚合数据（订单 → 工单 → 六项量）；无完成订单时返回 null</summary>
    private sealed class ThroughputAggregate
    {
        /// <summary>订单 → 完成日（订单全部工单完成时各工单 WarehousingEndDate 最大值）</summary>
        public Dictionary<string, DateTime> DoneByOrder { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>订单 → 工单 → 六项量（键集 = 拥有三类生产批次的工单）</summary>
        private Dictionary<string, Dictionary<string, ThroughputBucket>> ByOrder { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ThroughputBucket GetOrCreate(string order, string workOrder)
        {
            if (!ByOrder.TryGetValue(order, out var inner))
            {
                inner = new Dictionary<string, ThroughputBucket>(StringComparer.OrdinalIgnoreCase);
                ByOrder[order] = inner;
            }
            if (!inner.TryGetValue(workOrder, out var bucket))
            {
                bucket = new ThroughputBucket();
                inner[workOrder] = bucket;
            }
            return bucket;
        }

        public IReadOnlyDictionary<string, ThroughputBucket> GetOrderBuckets(string order)
            => ByOrder.TryGetValue(order, out var inner)
                ? inner
                : (IReadOnlyDictionary<string, ThroughputBucket>)EmptyBuckets;

        private static readonly Dictionary<string, ThroughputBucket> EmptyBuckets = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 取数并做「订单 → 工单 → 六项量」两级聚合（月度行与下钻明细共用，保证两者口径恒一致）。
    /// 口径完全对齐订单进度树简化版：仅三类生产批次；产出按批号归属工单。
    /// </summary>
    private async Task<ThroughputAggregate?> LoadAggregateAsync(DateTime? dateFrom, DateTime? dateTo)
    {
        var agg = new ThroughputAggregate();

        // 1) 完成订单 → 完成日（订单级档位归并序与 OrderService.RefreshByOrderIdAsync 一致，确保与订单列表绿 Chip 同源）
        var wes = await _context.WorkOrderExecutionSummaries.AsNoTracking()
            .Select(e => new { e.WorkOrderNo, e.SalesOrderNo, e.ScheduleStage, e.WarehousingEndDate })
            .ToListAsync();

        var rangeMode = dateFrom.HasValue || dateTo.HasValue;
        var rangeFrom = (dateFrom ?? DateTime.MinValue).Date;
        var rangeTo = (dateTo ?? DateTime.MaxValue).Date;

        var today = DateTime.Today;
        var windowMonths = await ResolveWindowMonthsAsync();
        var windowStart = new DateTime(today.Year, today.Month, 1).AddMonths(-(windowMonths - 1));

        foreach (var group in wes.GroupBy(e => e.SalesOrderNo ?? "", StringComparer.OrdinalIgnoreCase))
        {
            if (group.Key.Length == 0)
                continue;

            var stage = group.Any(e => e.ScheduleStage == 0) ? 0
                : group.Any(e => e.ScheduleStage == 2) ? 2
                : group.Any(e => e.ScheduleStage == 3) ? 3
                : group.Any(e => e.ScheduleStage == 4) ? 4
                : 1;
            if (stage != 1)
                continue;

            var doneAt = group.Max(e => e.WarehousingEndDate);
            if (!doneAt.HasValue)
                continue;

            if (rangeMode)
            {
                // 按订单「真实完成日」直比 [起, 止] 闭区间（起止当日均含）
                var doneDate = doneAt.Value.Date;
                if (doneDate < rangeFrom || doneDate > rangeTo)
                    continue;
            }
            else if (doneAt.Value < windowStart)
            {
                continue;
            }

            agg.DoneByOrder[group.Key] = doneAt.Value;
        }

        if (agg.DoneByOrder.Count == 0)
            return null;

        // 工单 → 订单 映射（仅命中筛选条件〔近 N 个月窗口或日期区间〕的完成订单的 WES 行；与进度树工单枚举源同源）
        var woToOrder = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in wes)
        {
            var order = e.SalesOrderNo ?? "";
            if (order.Length == 0 || !agg.DoneByOrder.ContainsKey(order))
                continue;
            if (string.IsNullOrWhiteSpace(e.WorkOrderNo))
                continue;
            woToOrder.TryAdd(e.WorkOrderNo.Trim(), order);
        }
        if (woToOrder.Count == 0)
            return agg;

        var workOrderNos = woToOrder.Keys.ToList();

        // 2) 三类生产批次：既是投料来源，也是产出归属锚点（批号 → 工单）
        var batches = await _context.ProductionBatches.AsNoTracking()
            .Where(b => b.WorkOrderNo != null
                && workOrderNos.Contains(b.WorkOrderNo)
                && (b.ProductionType == ProductionTypeKeys.RoughTube
                    || b.ProductionType == ProductionTypeKeys.SemiFinished
                    || b.ProductionType == ProductionTypeKeys.InProcess))
            .Select(b => new { b.ProductionBatchNo, b.WorkOrderNo, b.InputWeight })
            .ToListAsync();

        var ownerByBatchNo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in batches)
        {
            var wo = b.WorkOrderNo!.Trim();
            if (!woToOrder.TryGetValue(wo, out var order))
                continue;

            var bucket = agg.GetOrCreate(order, wo);
            bucket.InputWeight += b.InputWeight ?? 0m;

            if (!string.IsNullOrWhiteSpace(b.ProductionBatchNo))
                ownerByBatchNo.TryAdd(b.ProductionBatchNo.Trim(), wo);
        }

        if (ownerByBatchNo.Count == 0)
            return agg;

        // 3) 产出：库存批主批号/附加批号命中三类生产批次 → 整包归所命中批次工单
        string[] outputWarehouses =
        [
            WarehouseCodes.FinishedGoods,
            WarehouseCodes.FinishedStock,
            WarehouseCodes.Defect,
            WarehouseCodes.Raw,
            WarehouseCodes.SemiFinished,
            WarehouseCodes.WorkInProgress,
        ];

        var inventoryRows = await (from ib in _context.InventoryBatches.AsNoTracking()
                                   join wh in _context.Warehouses.AsNoTracking() on ib.WarehouseId equals wh.Id
                                   where outputWarehouses.Contains(wh.Code)
                                       && ib.QualityStatus != null
                                       && (ib.ProductionBatchNo != null || ib.AdditionalBatchEntries != null)
                                   select new
                                   {
                                       ib.Id,
                                       WhCode = wh.Code,
                                       ib.MaterialForm,
                                       ib.QualityStatus,
                                       ib.ProductionBatchNo,
                                       ib.AdditionalBatchEntries,
                                       ib.InitialWeight,
                                   })
                                   .ToListAsync();

        var seen = new HashSet<int>();
        foreach (var r in inventoryRows)
        {
            if (!seen.Add(r.Id))
                continue;

            var weight = r.InitialWeight;
            if (weight <= 0m)
                continue;

            var owner = ResolveProductionOutputOwner(r.ProductionBatchNo, r.AdditionalBatchEntries, ownerByBatchNo);
            if (owner == null || !woToOrder.TryGetValue(owner, out var order))
                continue;

            var bucket = agg.GetOrCreate(order, owner);

            if (r.QualityStatus == QualityStatus.Qualified)
            {
                if (r.WhCode == WarehouseCodes.FinishedGoods && r.MaterialForm == MaterialForm.Finished)
                {
                    // 订 + 临 合计为「产出成品」
                    bucket.FinishedWeight += weight;
                }
                else if (r.WhCode == WarehouseCodes.FinishedStock && r.MaterialForm == MaterialForm.Finished)
                {
                    bucket.PreparedWeight += weight;
                }
                else if (r.WhCode == WarehouseCodes.WorkInProgress)
                {
                    bucket.SurplusWeight += weight;
                }
                continue;
            }

            if (r.QualityStatus == QualityStatus.Defect)
                bucket.DefectWeight += weight;
            else if (r.QualityStatus == QualityStatus.Scrap)
                bucket.ScrapWeight += weight;
        }

        return agg;
    }

    /// <summary>产出归属（简单版）：主批号命中优先 → 附加批号逐个命中取首个；均不命中返 null。</summary>
    private static string? ResolveProductionOutputOwner(
        string? mainBatchNo,
        string? additionalBatchEntries,
        IReadOnlyDictionary<string, string> ownerByBatchNo)
    {
        if (!string.IsNullOrWhiteSpace(mainBatchNo)
            && ownerByBatchNo.TryGetValue(mainBatchNo.Trim(), out var mainOwner))
            return mainOwner;

        foreach (var entry in BatchEntryHelper.Parse(additionalBatchEntries))
        {
            if (string.IsNullOrWhiteSpace(entry.ProductionBatchNo))
                continue;
            if (ownerByBatchNo.TryGetValue(entry.ProductionBatchNo.Trim(), out var addOwner))
                return addOwner;
        }
        return null;
    }

    /// <summary>该订单的工单级明细（按工单号升序；各量口径与订单级同源）</summary>
    private static List<OrderThroughputWorkOrderDto> BuildWorkOrders(
        IReadOnlyDictionary<string, ThroughputBucket> workOrderBuckets)
    {
        var rows = new List<OrderThroughputWorkOrderDto>(workOrderBuckets.Count);
        foreach (var wo in workOrderBuckets.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var b = workOrderBuckets[wo];
            var dto = new OrderThroughputWorkOrderDto
            {
                WorkOrderNo = wo,
                InputWeight = b.InputWeight,
                FinishedWeight = b.FinishedWeight,
                PreparedWeight = b.PreparedWeight,
                SurplusWeight = b.SurplusWeight,
                DefectWeight = b.DefectWeight,
                ScrapWeight = b.ScrapWeight,
            };
            (dto.TotalOutputRate, dto.QualifiedRate, dto.SurplusPreparedRate, dto.DefectScrapRate) = ComputeRates(
                dto.InputWeight, dto.FinishedWeight, dto.PreparedWeight,
                dto.SurplusWeight, dto.DefectWeight, dto.ScrapWeight);
            rows.Add(dto);
        }
        return rows;
    }

    /// <summary>四比率（订单级与工单级同一公式，避免两处漂移）；分母均为投料量，≤0 时全部 null</summary>
    private static (decimal? TotalOutputRate, decimal? QualifiedRate, decimal? SurplusPreparedRate, decimal? DefectScrapRate) ComputeRates(
        decimal inputWeight, decimal finishedWeight, decimal preparedWeight,
        decimal surplusWeight, decimal defectWeight, decimal scrapWeight)
    {
        if (inputWeight <= 0m)
            return (null, null, null, null);
        var totalOutput = finishedWeight + preparedWeight + surplusWeight + defectWeight + scrapWeight;
        return (totalOutput / inputWeight,
                finishedWeight / inputWeight,
                (surplusWeight + preparedWeight) / inputWeight,
                (defectWeight + scrapWeight) / inputWeight);
    }

    /// <summary>所选范围文本（如 `2026-02-01 - 2026-09-14`；未指定的端点显示「不限」）</summary>
    private static string BuildRangeText(DateTime? from, DateTime? to)
        => $"{(from.HasValue ? from.Value.ToString("yyyy-MM-dd") : "不限")} - {(to.HasValue ? to.Value.ToString("yyyy-MM-dd") : "不限")}";
}
