using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Helpers;
using MES.Data;

namespace MES.Services.Order;

/// <summary>
/// 投料产出总况查询服务（只读）。口径与订单进度树（<see cref="OrderProgressQueryService"/>）完结工单
/// 「投料产出」分支同源，差别只在聚合维度：本服务按「订单完成月」跨订单聚合，另提供「订单数」单元格下钻明细。
///
/// 1) 订单完成月 = 该订单**全部工单完成**（订单级 ScheduleStage==1，归并序同 OrderService.RefreshByOrderIdAsync）
///    时各工单 WarehousingEndDate 的最大值 —— 即订单列表「执行关注=工单完成」档下「预计完成」列
///    （绿色 Chip）的同一取值，业务上是真实入库完成时点（WarehousingEndDate = Max(InventoryBatch.InboundDate)）。
/// 2) 生产投料 = Σ 该订单生产批次工艺卡领料重 InputWeight，按生产类型范围过滤
///    （「全部」= 除「对外加工」外的六种生产类型，2026-11-25 起含委外成检）。
/// 3) 成品入库（2026-12-06 起按「归属 × 入库来源」四列呈现，与工单执行现况 G17 四组对称口径一致）：
///    - 「全部」口径走 InventoryBatch 自带订单号直取（成品+合格），与订单进度树完全一致；
///    - 其余口径（纯生产/单一生产类型）经 InventoryBatch.ProductionBatchNo 反查生产批次后按生产类型过滤。
///    - 归属拆分：库存批制造状态+制态附录 vs 工单交货状态+交态附录，**完全一致 = 订单成品**（正式交付态），
///      否则（不一致或未绑定工单）= 临界成品。
///    - 来源再二分：<c>InboundSource == ExemptTransferIn</c>（免检转入）= 免检转入入库，其余 = 检验入库。
///      四列之和 = 拆分前的「订单成品入库」合计，比率仍按四者之和计算。
/// 4) 余库料入库 / 次品入库 / 备料成品：三类入库行自身不带订单号，一律经 ProductionBatchNo 反查生产批次
///    取订单归属，并按生产类型范围过滤。次品入库自 2026-11-17 六库划分起为「全部库房 +
///    QualityStatus ∈ {次品, 报废} + 形态非空」（非合格料随形态分散，与订单进度树同口径）。
/// 5) 退货 = 非合格料出库类型 ReturnOut（2026-11-17 起不限成品不合格区），经生产批号反查归属订单后按生产类型范围过滤；
///    按用户拍板，退货分别从「生产投料」与「次品入库」中扣减，同时单列展示供核对。
/// 6) 订单数 = 该完成月中**在本生产类型范围内有生产批次**的订单数（与行内其它列同口径，非「该月完成订单总数」）；
///    「全部」口径下 = 该月完成且有「荒管/半成品/库料改制/库料成检/外购成检/委外成检」六类之一生产批次的订单数。
///    因此某月若该口径下无任何相关订单，则该月整行不显示。
///
/// 2026-09-16：全部查询一次性带出 <c>WorkOrderNo</c>，聚合改为「订单 → 工单」两级
/// （<see cref="LoadScopeAggregateAsync"/>），月度行在订单级求和、
/// <see cref="GetOrderDetailsAsync"/> 直接用工单级明细，两者共用同一批数据故口径恒一致。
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
        string? scope, DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        var key = ProductionScopeKeys.Resolve(scope);
        var result = new OrderThroughputSummaryDto { Scope = key };

        // 日期区间模式：任一端有值即启用（按订单真实完成日落入 [from, to] 闭区间）；两端皆空 = 默认最近 12 个月
        var rangeMode = dateFrom.HasValue || dateTo.HasValue;

        var agg = await LoadScopeAggregateAsync(key, dateFrom, dateTo);
        if (agg == null)
            return result;

        // 区间模式：整个所选区间聚合为**同一行**（首列显示所选范围）；默认模式：按「完成月」分行
        var byMonth = new Dictionary<string, OrderThroughputMonthDto>(StringComparer.Ordinal);
        foreach (var (order, doneAt) in agg.DoneByOrder)
        {
            var month = rangeMode ? RangeRowKey : doneAt.ToString("yyyy-MM");
            if (!byMonth.TryGetValue(month, out var row))
            {
                row = new OrderThroughputMonthDto { Month = month };
                byMonth[month] = row;
            }

            // 退货按用户拍板分别从「生产投料」与「次品入库」中扣减（退货列保留原值供核对）
            var returns = OrderSum(agg.Return, order);
            // 订单数只计「本口径内有生产批次」的订单（agg.Input 的键集恰好 = 本口径下有生产批次的订单集合，
            // 因投料查询已按生产类型范围过滤且 InputWeight 为空也会成行）；产出/退货经同一批次反查，必为该集合子集。
            if (agg.Input.ContainsKey(order))
                row.OrderCount++;
            row.InputWeight += OrderSum(agg.Input, order) - returns;
            row.CriticalInboundWeight += OrderSum(agg.CriticalInbound, order);
            row.CriticalExemptTransferWeight += OrderSum(agg.CriticalExemptTransfer, order);
            row.OrderInboundWeight += OrderSum(agg.OrderInbound, order);
            row.OrderExemptTransferWeight += OrderSum(agg.OrderExemptTransfer, order);
            row.SurplusWeight += OrderSum(agg.Surplus, order);
            row.DefectWeight += OrderSum(agg.Defect, order) - returns;
            row.PreparedWeight += OrderSum(agg.Prepared, order);
            row.ReturnWeight += returns;
        }

        // 比率：投料产出率 = 总产出 ÷ 生产投料净量；产出成品比 = 成品合计（四组入库）÷ 总产出（分母 ≤0 不渲染）
        foreach (var row in byMonth.Values)
        {
            (row.InputOutputRate, row.FinishedOutputRate) = ComputeRates(
                row.InputWeight,
                row.CriticalInboundWeight + row.CriticalExemptTransferWeight
                    + row.OrderInboundWeight + row.OrderExemptTransferWeight,
                row.SurplusWeight, row.DefectWeight, row.PreparedWeight);
        }

        // 该口径下无相关订单的月整行不显示（非全部口径下某月可能全是外购/委外等不在范围内的批次）
        result.Months = byMonth.Values
            .Where(r => r.OrderCount > 0)
            .OrderBy(r => r.Month, StringComparer.Ordinal)
            .ToList();

        // 区间模式：聚合行首列改显示所选范围文本（未指定端显示「不限」）
        if (rangeMode && byMonth.TryGetValue(RangeRowKey, out var rangeRow))
            rangeRow.Month = BuildRangeText(dateFrom, dateTo);

        return result;
    }

    public async Task<List<OrderThroughputOrderDto>> GetOrderDetailsAsync(
        string? scope, string? month = null, DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        var key = ProductionScopeKeys.Resolve(scope);
        var rangeMode = dateFrom.HasValue || dateTo.HasValue;

        // 默认模式必须给出月度行键（yyyy-MM）；区间模式由 dateFrom/dateTo 界定，忽略 month
        if (!rangeMode && string.IsNullOrWhiteSpace(month))
            return [];

        var agg = await LoadScopeAggregateAsync(key, dateFrom, dateTo);
        if (agg == null)
            return [];

        // 命中该行的订单：① 必须在本口径内有生产批次（与月度行 OrderCount 同一判据，
        // 否则非全部口径下会把「该月完成但全部批次都不在范围内」的订单错误列入，与行内单数对不上）；
        // ② 区间模式 = 区间内全部订单；默认模式 = 完成月相符者。
        var matched = agg.DoneByOrder
            .Where(kv => agg.Input.ContainsKey(kv.Key))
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
            var returns = OrderSum(agg.Return, order);
            headByOrder.TryGetValue(order, out var head);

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

                InputWeight = OrderSum(agg.Input, order) - returns,
                CriticalInboundWeight = OrderSum(agg.CriticalInbound, order),
                CriticalExemptTransferWeight = OrderSum(agg.CriticalExemptTransfer, order),
                OrderInboundWeight = OrderSum(agg.OrderInbound, order),
                OrderExemptTransferWeight = OrderSum(agg.OrderExemptTransfer, order),
                SurplusWeight = OrderSum(agg.Surplus, order),
                DefectWeight = OrderSum(agg.Defect, order) - returns,
                PreparedWeight = OrderSum(agg.Prepared, order),
                ReturnWeight = returns,

                WorkOrders = BuildWorkOrders(agg, order),
            };
            (dto.InputOutputRate, dto.FinishedOutputRate) = ComputeRates(
                dto.InputWeight,
                dto.CriticalInboundWeight + dto.CriticalExemptTransferWeight
                    + dto.OrderInboundWeight + dto.OrderExemptTransferWeight,
                dto.SurplusWeight, dto.DefectWeight, dto.PreparedWeight);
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

    /// <summary>该口径下的全部原始聚合数据；口径下无任何完成订单时返回 null</summary>
    private sealed class ScopeAggregate
    {
        /// <summary>订单 → 完成日（订单全部工单完成时各工单 WarehousingEndDate 最大值）</summary>
        public Dictionary<string, DateTime> DoneByOrder { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>订单 → 工单 → 生产投料（工单空串 = 无工单号批次）</summary>
        public Dictionary<string, Dictionary<string, decimal>> Input { get; } = NewOrderWorkOrderMap();

        /// <summary>订单成品-检验入库（与工单交货状态一致 + 入库来源 ≠ 免检转入）</summary>
        public Dictionary<string, Dictionary<string, decimal>> OrderInbound { get; } = NewOrderWorkOrderMap();

        /// <summary>订单成品-免检转入入库（与工单交货状态一致 + 入库来源 = 免检转入）</summary>
        public Dictionary<string, Dictionary<string, decimal>> OrderExemptTransfer { get; } = NewOrderWorkOrderMap();

        /// <summary>临界成品-检验入库（成品合格但制造状态/附录与工单不一致，或未绑定工单 + 入库来源 ≠ 免检转入）</summary>
        public Dictionary<string, Dictionary<string, decimal>> CriticalInbound { get; } = NewOrderWorkOrderMap();

        /// <summary>临界成品-免检转入入库（上述临界成品 + 入库来源 = 免检转入）</summary>
        public Dictionary<string, Dictionary<string, decimal>> CriticalExemptTransfer { get; } = NewOrderWorkOrderMap();

        public Dictionary<string, Dictionary<string, decimal>> Return { get; } = NewOrderWorkOrderMap();
        public Dictionary<string, Dictionary<string, decimal>> Surplus { get; } = NewOrderWorkOrderMap();
        public Dictionary<string, Dictionary<string, decimal>> Defect { get; } = NewOrderWorkOrderMap();
        public Dictionary<string, Dictionary<string, decimal>> Prepared { get; } = NewOrderWorkOrderMap();
    }

    /// <summary>
    /// 按生产类型口径取数并做「订单 → 工单」两级聚合（月度行与下钻明细共用，保证两者口径恒一致）。
    /// </summary>
    /// <param name="key">已归一的生产类型口径 Key</param>
    /// <param name="dateFrom">完成日期区间-起（与 dateTo 同时为空 = 默认近 12 个月窗口）</param>
    /// <param name="dateTo">完成日期区间-止</param>
    private async Task<ScopeAggregate?> LoadScopeAggregateAsync(string key, DateTime? dateFrom, DateTime? dateTo)
    {
        var types = ProductionScopeKeys.TypesOf(key);
        // 「全部」口径只计交付态成品（与订单进度树同源）；其余口径计「该范围实际产出的订单成品」，含临界成品
        var includeCriticalFinished = key != ProductionScopeKeys.All;

        var agg = new ScopeAggregate();

        // 1) 完成订单 → 完成日（订单级档位归并序与 OrderService.RefreshByOrderIdAsync 一致，确保与订单列表绿 Chip 同源）
        var wes = await _context.WorkOrderExecutionSummaries.AsNoTracking()
            .Select(e => new { e.SalesOrderNo, e.ScheduleStage, e.WarehousingEndDate })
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
                // 按订单「真实完成日」直比 [起, 止] 闭区间（2026-09-14 修正）：
                // 原实现以「完成月月首」锚定，起/止日非月初月末时会整月误删/误纳 ——
                // 例 起=2026-01-15 会把 1 月 15 日之后完成的订单因「月首 01-01 < 01-15」整月剔除。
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

        var orders = agg.DoneByOrder.Keys.ToList();

        // 2) 生产投料：生产批次自带订单号与工单号，零 join
        var inputRows = await _context.ProductionBatches.AsNoTracking()
            .Where(b => b.SalesOrderNo != null && orders.Contains(b.SalesOrderNo)
                && b.ProductionType != null && types.Contains(b.ProductionType!))
            .Select(b => new { b.SalesOrderNo, b.WorkOrderNo, Weight = b.InputWeight ?? 0m })
            .ToListAsync();
        foreach (var r in inputRows)
            AddTo(agg.Input, r.SalesOrderNo, r.WorkOrderNo, r.Weight);

        // 3) 成品入库（「全部」经工单号反查订单号；其余口径按生产批号反查 + 生产类型过滤）
        //    归属二分：取库存批制造状态+制态附录与工单交货状态+交态附录比对，
        //    完全一致 = 订单成品（正式交付态），否则（不一致或未绑定工单）= 临界成品。
        //    来源二分（2026-12-06）：InboundSource = ExemptTransferIn = 免检转入入库，其余 = 检验入库 → 四桶。
        //    四桶之和 = 拆分前的合计口径，比率仍按四者之和计算。
        //    订单号已不落库存批；两条分支的工单号一律优先取生产批次（借料：A 生产、B 发货）。
        //    2026-12-06 例外：免检转入批（备料成品区一律无归属工单）归目标工单 B / 订单 Y，
        //    不按源生产批工单 A 归集，否则会记到 A 的订单。
        // 2026-11-20：「订单成品入库」只认订单成品区（FG）；外来成品待检区（EXTERNAL_FG）本质是原料来料，不计入。
        var finishedRows = includeCriticalFinished
            ? await (from ib in _context.InventoryBatches.AsNoTracking()
                     join pb in _context.ProductionBatches.AsNoTracking() on ib.ProductionBatchNo equals pb.ProductionBatchNo
                     join w in _context.WorkOrders.AsNoTracking()
                         on (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                                 ? ib.WorkOrderNo
                                 : (pb.WorkOrderNo ?? ib.WorkOrderNo)) equals w.WorkOrderNo into wj
                     from w in wj.DefaultIfEmpty()
                     where (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                             ? w.SalesOrderNo != null && orders.Contains(w.SalesOrderNo)
                             : pb.SalesOrderNo != null && orders.Contains(pb.SalesOrderNo))
                         && pb.ProductionType != null && types.Contains(pb.ProductionType!)
                         && ib.MaterialForm == MaterialForm.Finished
                         && ib.QualityStatus == QualityStatus.Qualified
                         && ib.Warehouse.Code == WarehouseCodes.FinishedGoods
                     select new
                     {
                         SalesOrderNo = ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                             ? w.SalesOrderNo
                             : pb.SalesOrderNo,
                         MapWorkOrderNo = ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                             ? ib.WorkOrderNo
                             : pb.WorkOrderNo,
                         ProdWorkOrderNo = ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                             ? ib.WorkOrderNo
                             : pb.WorkOrderNo,
                         BatchWorkOrderNo = ib.WorkOrderNo,
                         ib.ManufacturingStatus,
                         ib.ManufacturingStatusAppendix,
                         ib.InboundSource,
                         WoDeliveryState = (DeliveryState?)w.DeliveryState,
                         WoDeliveryAppendix = w.DeliveryStateAppendix,
                         Weight = ib.InitialWeight,
                     })
                     .ToListAsync()
            // 2026-11-19 借料：生产统计一律按生产批次工单（A）归集；无生产批号（外购成品等）回落入库工单号。
            : await (from ib in _context.InventoryBatches.AsNoTracking()
                     join pb in _context.ProductionBatches.AsNoTracking()
                         on ib.ProductionBatchNo equals pb.ProductionBatchNo into pbs
                     from pb in pbs.DefaultIfEmpty()
                     join w in _context.WorkOrders.AsNoTracking()
                         on (ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                                 ? ib.WorkOrderNo
                                 : (pb.WorkOrderNo ?? ib.WorkOrderNo)) equals w.WorkOrderNo
                     where w.SalesOrderNo != null && orders.Contains(w.SalesOrderNo)
                         // 「全部」口径只计已绑定归属工单（B）的成品；未绑定的临界成品只进「非全部」口径
                         && ib.WorkOrderNo != null
                         && ib.MaterialForm == MaterialForm.Finished
                         && ib.QualityStatus == QualityStatus.Qualified
                         && ib.Warehouse.Code == WarehouseCodes.FinishedGoods
                     select new
                     {
                         SalesOrderNo = w.SalesOrderNo,
                         MapWorkOrderNo = w.WorkOrderNo,
                         ProdWorkOrderNo = ib.InboundSource == InboundSourceKeys.ExemptTransferIn
                             ? ib.WorkOrderNo
                             : pb.WorkOrderNo,
                         BatchWorkOrderNo = ib.WorkOrderNo,
                         ib.ManufacturingStatus,
                         ib.ManufacturingStatusAppendix,
                         ib.InboundSource,
                         WoDeliveryState = (DeliveryState?)w.DeliveryState,
                         WoDeliveryAppendix = w.DeliveryStateAppendix,
                         Weight = ib.InitialWeight,
                     })
                     .ToListAsync();
        foreach (var r in finishedRows)
        {
            // 成品归属：制造状态/制态附录 vs 工单交货状态/交态附录（未绑定工单 → 非 Order，计入临界）
            var effectiveWo = r.ProdWorkOrderNo ?? r.BatchWorkOrderNo;
            var manufacturingStatus = EnumHelper.TryParse<DeliveryState>(r.ManufacturingStatus);
            var match = OrderMatchHelper.Resolve(
                MaterialForm.Finished, effectiveWo, manufacturingStatus, r.ManufacturingStatusAppendix,
                r.WoDeliveryState, r.WoDeliveryAppendix);
            // 来源二分：免检转入（InboundSource = ExemptTransferIn）单列，其余一律计入「检验入库」
            var isExemptTransfer = string.Equals(r.InboundSource, InboundSourceKeys.ExemptTransferIn, StringComparison.Ordinal);
            var bucket = (match == OrderMatch.Order, isExemptTransfer) switch
            {
                (true, false) => agg.OrderInbound,
                (true, true) => agg.OrderExemptTransfer,
                (false, false) => agg.CriticalInbound,
                (false, true) => agg.CriticalExemptTransfer,
            };
            AddTo(bucket, r.SalesOrderNo, r.MapWorkOrderNo, r.Weight);
        }

        // 4) 余库料 / 次品 / 备料：三类入库行不带订单号，经生产批号反查归属后按生产类型过滤
        //    2026-11-16 阶段 6：旧物料类型条件改二维（余料=余料库余料且合格；备料成品=备料成品区成品合格）
        //    2026-11-17 六库划分：次品入库不再只看成品不合格区——非合格料随形态分散在圆棒库/荒管库/余料库/成品不合格区，
        //    改为「全部库房 + 质量等级 ∈ {次品, 报废}」（形态 2026-11-25 起恒非空，无需再判），与订单进度树「形态+质量」叶同口径。
        var outputRows = await (from ib in _context.InventoryBatches.AsNoTracking()
                                join w in _context.Warehouses.AsNoTracking() on ib.WarehouseId equals w.Id
                                join pb in _context.ProductionBatches.AsNoTracking() on ib.ProductionBatchNo equals pb.ProductionBatchNo
                                where ib.ProductionBatchNo != null
                                    && pb.SalesOrderNo != null && orders.Contains(pb.SalesOrderNo)
                                    && pb.ProductionType != null && types.Contains(pb.ProductionType!)
                                    && ((ib.QualityStatus == QualityStatus.Defect || ib.QualityStatus == QualityStatus.Scrap)
                                        || (w.Code == WarehouseCodes.WorkInProgress
                                            && ib.MaterialForm == MaterialForm.Surplus
                                            && ib.QualityStatus == QualityStatus.Qualified)
                                        || (w.Code == WarehouseCodes.FinishedStock
                                            && ib.MaterialForm == MaterialForm.Finished
                                            && ib.QualityStatus == QualityStatus.Qualified
                                            // 2026-11-17 六库划分：「订单成品 / 备用成品」已分库，
                                            // 带订单号的已计入「订单成品」行，此处只计备用成品，保六项量互斥
                                            // （订单号由工单号派生，无工单号即无订单号）
                                            && ib.WorkOrderNo == null))
                                select new
                                {
                                    pb.SalesOrderNo,
                                    pb.WorkOrderNo,
                                    // 分桶：非合格料优先（全部库房），其次余料库余料、备料成品区备料成品
                                    Bucket = (ib.QualityStatus == QualityStatus.Defect || ib.QualityStatus == QualityStatus.Scrap)
                                        ? "Defect"
                                        : w.Code == WarehouseCodes.WorkInProgress ? "Surplus" : "Prepared",
                                    ib.InitialWeight,
                                })
                                .ToListAsync();
        foreach (var r in outputRows)
        {
            var bucket = r.Bucket == "Defect" ? agg.Defect
                : r.Bucket == "Surplus" ? agg.Surplus
                : agg.Prepared;
            AddTo(bucket, r.SalesOrderNo, r.WorkOrderNo, r.InitialWeight);
        }

        // 5) 退货：非合格料 ReturnOut 出库（2026-11-17 起不限成品不合格区，与「形态+质量」叶同口径），同样经生产批号反查归属
        var returnRows = await (from o in _context.OutboundRecords.AsNoTracking()
                                join ib in _context.InventoryBatches.AsNoTracking() on o.InventoryBatchId equals ib.Id
                                join pb in _context.ProductionBatches.AsNoTracking() on ib.ProductionBatchNo equals pb.ProductionBatchNo
                                where o.OutboundType == OutboundType.ReturnOut
                                    && (ib.QualityStatus == QualityStatus.Defect || ib.QualityStatus == QualityStatus.Scrap)
                                    && ib.ProductionBatchNo != null
                                    && pb.SalesOrderNo != null && orders.Contains(pb.SalesOrderNo)
                                    && pb.ProductionType != null && types.Contains(pb.ProductionType!)
                                select new { pb.SalesOrderNo, pb.WorkOrderNo, o.OutboundWeight })
                                .ToListAsync();
        foreach (var r in returnRows)
            AddTo(agg.Return, r.SalesOrderNo, r.WorkOrderNo, r.OutboundWeight);

        return agg;
    }

    /// <summary>该订单的工单级明细（工单键取六项量并集，按工单号序；各量口径与订单级同源）</summary>
    private static List<OrderThroughputWorkOrderDto> BuildWorkOrders(ScopeAggregate agg, string order)
    {
        var workOrders = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var map in new[] { agg.Input, agg.OrderInbound, agg.OrderExemptTransfer, agg.CriticalInbound, agg.CriticalExemptTransfer, agg.Return, agg.Surplus, agg.Defect, agg.Prepared })
        {
            if (map.TryGetValue(order, out var inner))
            {
                foreach (var wo in inner.Keys)
                    workOrders.Add(wo);
            }
        }

        var rows = new List<OrderThroughputWorkOrderDto>(workOrders.Count);
        foreach (var wo in workOrders)
        {
            var returns = GetWeight(agg.Return, order, wo);
            var dto = new OrderThroughputWorkOrderDto
            {
                WorkOrderNo = wo,
                InputWeight = GetWeight(agg.Input, order, wo) - returns,
                CriticalInboundWeight = GetWeight(agg.CriticalInbound, order, wo),
                CriticalExemptTransferWeight = GetWeight(agg.CriticalExemptTransfer, order, wo),
                OrderInboundWeight = GetWeight(agg.OrderInbound, order, wo),
                OrderExemptTransferWeight = GetWeight(agg.OrderExemptTransfer, order, wo),
                SurplusWeight = GetWeight(agg.Surplus, order, wo),
                DefectWeight = GetWeight(agg.Defect, order, wo) - returns,
                PreparedWeight = GetWeight(agg.Prepared, order, wo),
                ReturnWeight = returns,
            };
            (dto.InputOutputRate, dto.FinishedOutputRate) = ComputeRates(
                dto.InputWeight,
                dto.CriticalInboundWeight + dto.CriticalExemptTransferWeight
                    + dto.OrderInboundWeight + dto.OrderExemptTransferWeight,
                dto.SurplusWeight, dto.DefectWeight, dto.PreparedWeight);
            rows.Add(dto);
        }
        return rows;
    }

    /// <summary>两比率（订单级与工单级同一公式，避免两处漂移）：投料产出率 = 总产出 ÷ 生产投料净量；产出成品比 = 成品合计（四组入库之和）÷ 总产出</summary>
    private static (decimal? InputOutputRate, decimal? FinishedOutputRate) ComputeRates(
        decimal inputWeight, decimal finishedWeight, decimal surplusWeight, decimal defectWeight, decimal preparedWeight)
    {
        var totalOutput = finishedWeight + surplusWeight + defectWeight + preparedWeight;
        return (inputWeight > 0m ? totalOutput / inputWeight : null,
                totalOutput > 0m ? finishedWeight / totalOutput : null);
    }

    /// <summary>所选范围文本（如 `2026-02-01 - 2026-09-14`；未指定的端点显示「不限」）</summary>
    private static string BuildRangeText(DateTime? from, DateTime? to)
        => $"{(from.HasValue ? from.Value.ToString("yyyy-MM-dd") : "不限")} - {(to.HasValue ? to.Value.ToString("yyyy-MM-dd") : "不限")}";

    /// <summary>空「订单 → 工单」两级累加表（订单号/工单号跨表比较后分桶，内存比较用 OrdinalIgnoreCase）</summary>
    private static Dictionary<string, Dictionary<string, decimal>> NewOrderWorkOrderMap()
        => new(StringComparer.OrdinalIgnoreCase);

    private static void AddTo(Dictionary<string, Dictionary<string, decimal>> map, string? order, string? workOrder, decimal weight)
    {
        var orderKey = order ?? "";
        var workOrderKey = workOrder ?? "";
        if (!map.TryGetValue(orderKey, out var workOrders))
        {
            workOrders = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            map[orderKey] = workOrders;
        }
        workOrders[workOrderKey] = workOrders.GetValueOrDefault(workOrderKey) + weight;
    }

    /// <summary>订单级合计（该订单各工单求和）</summary>
    private static decimal OrderSum(Dictionary<string, Dictionary<string, decimal>> map, string order)
        => map.TryGetValue(order, out var workOrders) ? workOrders.Values.Sum() : 0m;

    private static decimal GetWeight(Dictionary<string, Dictionary<string, decimal>> map, string order, string workOrder)
        => map.TryGetValue(order, out var workOrders) ? workOrders.GetValueOrDefault(workOrder) : 0m;
}
