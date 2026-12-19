using Microsoft.EntityFrameworkCore;
using MES.Data;
using MES.Data.Entities.Materials;

namespace MES.Services.Helpers;

/// <summary>
/// 受托加工登记聚合与状态派生共享口径（受托加工登记列表与客户往来统计共用，防两条路径漂移）。
/// 聚合维度：按单号 + 项次关联来料区/成品区台账与出库记录；
/// 状态派生：强制完成 → 已完成；其余按实时入库率与要求交付率比对。
/// </summary>
public static class EntrustedProcessingAggregateHelper
{
    // 完成存疑阈值（配置表可调）：实时入库率(成品入库重量÷实收来料重量×100)超过此百分比判「完成存疑」。
    public const string ThresholdCategory = "EntrustedProcessingThreshold";
    public const string InboundOverRatePercentKey = "InboundOverRatePercent";
    public const decimal DefaultInboundOverRatePercent = 105m;

    /// <summary>单条登记项次的派生量聚合容器。</summary>
    public sealed class EntrustedAggregate
    {
        public int ReceivedQty;
        public decimal ReceivedWt;
        public DateTime? LastRawInboundDate;

        public int TargetQty;
        public decimal TargetWt;
        public int NonTargetQty;
        public decimal NonTargetWt;
        public int PendingReturnQty;
        public decimal PendingReturnWt;
        public DateTime? LastFinishedInboundDate;

        public DateTime? LastFinishedOutboundDate;
        public int DeliveredQty;
        public decimal DeliveredWt;
        public int RemainderOutboundQty;
        public decimal RemainderOutboundWt;
        public int UnprocessedReturnQty;
        public decimal UnprocessedReturnWt;
    }

    /// <summary>实时入库率(%) =（加工品重量 + 余次料重量 + 待退货料重量）÷ 实收来料重量 × 100，1 位小数（远离零）；无实收来料时为 null。</summary>
    public static decimal? ComputeRate(EntrustedAggregate a)
        => a.ReceivedWt > 0
            ? decimal.Round((a.TargetWt + a.NonTargetWt + a.PendingReturnWt) / a.ReceivedWt * 100m, 1, MidpointRounding.AwayFromZero)
            : (decimal?)null;

    /// <summary>
    /// 状态派生四档（不读库存储 Status）：强制完成 → 已完成（最优先）；
    /// 无实收来料且无成品入库 → 已登记；无实收来料但有成品入库（数据异常）→ 完成存疑；
    /// 实时入库率 &gt; 配置阈值（默认 105%）→ 完成存疑；≥ 要求交付率 → 已完成；否则 → 加工中。
    /// </summary>
    public static EntrustedProcessingStatus DeriveStatus(EntrustedProcessingOrder entity, EntrustedAggregate? agg,
        decimal overRatePercent)
    {
        if (entity.IsForceCompleted) return EntrustedProcessingStatus.Completed;

        var a = agg ?? new EntrustedAggregate();
        if (a.ReceivedWt <= 0)
        {
            // 无实收来料：已有成品入库（来料全部退回或漏登来料）属数据异常，判「完成存疑」待人工核对；
            // 否则视为尚未开始，判「已登记」。
            return a.TargetWt + a.NonTargetWt + a.PendingReturnWt > 0m
                ? EntrustedProcessingStatus.CompletionDoubt
                : EntrustedProcessingStatus.Registered;
        }

        var rate = ComputeRate(a);
        if (rate is decimal over && over > overRatePercent) return EntrustedProcessingStatus.CompletionDoubt;
        if (rate is decimal r && r >= entity.RequiredDeliveryRate) return EntrustedProcessingStatus.Completed;
        return EntrustedProcessingStatus.Processing;
    }

    /// <summary>
    /// 按单号 + 项次批量聚合派生量：
    /// 来料区入库（实收来料，不扣未加工退货）、成品区入库（加工品 / 余次料 / 待退货料）、
    /// 出库累计（交付加工品 / 余次料出库 / 未加工退货）及两类截止日。
    /// </summary>
    public static async Task<Dictionary<int, EntrustedAggregate>> BuildAggregatesAsync(AppDbContext context, List<EntrustedProcessingOrder> orders)
    {
        var result = new Dictionary<int, EntrustedAggregate>();
        if (orders.Count == 0) return result;

        var orderNos = orders.Select(o => o.OrderNo).Distinct().ToList();
        var batches = await context.EntrustedInventoryBatches.AsNoTracking()
            .Where(b => orderNos.Contains(b.OrderNo))
            .ToListAsync();
        if (batches.Count == 0) return result;

        var orderByKey = new Dictionary<(string, int), EntrustedProcessingOrder>();
        foreach (var o in orders)
            orderByKey.TryAdd((o.OrderNo.ToUpperInvariant(), o.Sequence), o);

        var batchToOrder = new Dictionary<int, (EntrustedProcessingOrder Order, EntrustedInventoryBatch Batch)>();
        foreach (var b in batches)
        {
            if (!orderByKey.TryGetValue((b.OrderNo.ToUpperInvariant(), b.Sequence), out var order)) continue;
            batchToOrder[b.Id] = (order, b);

            if (!result.TryGetValue(order.Id, out var agg))
            {
                agg = new EntrustedAggregate();
                result[order.Id] = agg;
            }

            if (b.Stage == EntrustedInventoryStage.Raw)
            {
                // 实收来料 = 来料区初始入库累计（未加工退货不扣减实收来料）
                agg.ReceivedQty += b.InitialQuantity;
                agg.ReceivedWt += b.InitialWeight;
                if (!agg.LastRawInboundDate.HasValue || b.InboundDate > agg.LastRawInboundDate)
                    agg.LastRawInboundDate = b.InboundDate;
            }
            else
            {
                if (!agg.LastFinishedInboundDate.HasValue || b.InboundDate > agg.LastFinishedInboundDate)
                    agg.LastFinishedInboundDate = b.InboundDate;

                if (b.InboundType == EntrustedInboundType.UnprocessedTransfer)
                {
                    // 未加工转入 → 待退货料
                    agg.PendingReturnQty += b.InitialQuantity;
                    agg.PendingReturnWt += b.InitialWeight;
                }
                else if (MatchesDelivery(order, b))
                {
                    // 交付四要素匹配 → 加工品
                    agg.TargetQty += b.InitialQuantity;
                    agg.TargetWt += b.InitialWeight;
                }
                else if (MatchesIncoming(order, b))
                {
                    // 不符合交付但符合来料四要素 → 待退货原料
                    agg.PendingReturnQty += b.InitialQuantity;
                    agg.PendingReturnWt += b.InitialWeight;
                }
                else
                {
                    // 既不符合加工品也不符合原料 → 余次料
                    agg.NonTargetQty += b.InitialQuantity;
                    agg.NonTargetWt += b.InitialWeight;
                }
            }
        }

        if (batchToOrder.Count == 0) return result;

        // 出库累计：按批次归属到登记项次
        var batchIds = batchToOrder.Keys.ToList();
        foreach (var chunk in batchIds.Chunk(2000))
        {
            var rows = await context.EntrustedOutboundRecords.AsNoTracking()
                .Where(r => chunk.Contains(r.EntrustedInventoryBatchId))
                .Select(r => new { r.EntrustedInventoryBatchId, r.OutboundType, r.OutboundQuantity, r.OutboundWeight, r.OutboundDate })
                .ToListAsync();
            foreach (var r in rows)
            {
                if (!batchToOrder.TryGetValue(r.EntrustedInventoryBatchId, out var map)) continue;
                if (!result.TryGetValue(map.Order.Id, out var agg)) continue;
                var isFinishedBatch = map.Batch.Stage == EntrustedInventoryStage.Finished;

                switch (r.OutboundType)
                {
                    case EntrustedOutboundType.FinishedDeliver:
                        if (!isFinishedBatch) break;
                        agg.DeliveredQty += r.OutboundQuantity;
                        agg.DeliveredWt += r.OutboundWeight;
                        break;
                    case EntrustedOutboundType.RemainderMaterialOut:
                        if (!isFinishedBatch) break;
                        agg.RemainderOutboundQty += r.OutboundQuantity;
                        agg.RemainderOutboundWt += r.OutboundWeight;
                        break;
                    case EntrustedOutboundType.RawReturn:
                        agg.UnprocessedReturnQty += r.OutboundQuantity;
                        agg.UnprocessedReturnWt += r.OutboundWeight;
                        break;
                    default:
                        continue;
                }

                if (isFinishedBatch
                    && (r.OutboundType == EntrustedOutboundType.FinishedDeliver
                        || r.OutboundType == EntrustedOutboundType.RemainderMaterialOut
                        || r.OutboundType == EntrustedOutboundType.RawReturn)
                    && (!agg.LastFinishedOutboundDate.HasValue || r.OutboundDate > agg.LastFinishedOutboundDate))
                    agg.LastFinishedOutboundDate = r.OutboundDate;
            }
        }

        return result;
    }

    /// <summary>
    /// 交付四要素（形态 + 规格 + 制造状态 + 制态附录）匹配即加工品；不比牌号。
    /// 交付要求字段为空 = 不约束该要素（通配），非空则须相等。
    /// </summary>
    public static bool MatchesDelivery(EntrustedProcessingOrder order, EntrustedInventoryBatch batch)
    {
        if (order.DeliveryMaterialForm is MaterialForm form && form != batch.MaterialForm) return false;
        if (!StringMatchOrWildcard(order.DeliverySpecification, batch.Specification)) return false;
        if (order.DeliveryManufacturingStatus is DeliveryState status && status != batch.ManufacturingStatus) return false;
        if (!StringMatchOrWildcard(order.DeliveryManufacturingStatusAppendix, batch.ManufacturingStatusAppendix)) return false;
        return true;
    }

    /// <summary>
    /// 来料四要素（形态 + 规格 + 制造状态 + 制态附录）匹配 → 待退货原料；不比牌号。
    /// 来料字段为空 = 不约束该要素（通配），非空则须相等。
    /// </summary>
    public static bool MatchesIncoming(EntrustedProcessingOrder order, EntrustedInventoryBatch batch)
    {
        if (order.IncomingMaterialForm != batch.MaterialForm) return false;
        if (!StringMatchOrWildcard(order.IncomingSpecification, batch.Specification)) return false;
        if (order.IncomingManufacturingStatus is DeliveryState status && status != batch.ManufacturingStatus) return false;
        if (!StringMatchOrWildcard(order.IncomingManufacturingStatusAppendix, batch.ManufacturingStatusAppendix)) return false;
        return true;
    }

    /// <summary>交付要求字段比较：要求为空 → 通配（不约束）；否则忽略大小写 + 去空格相等。</summary>
    public static bool StringMatchOrWildcard(string? required, string? actual)
    {
        var req = required?.Trim();
        if (string.IsNullOrEmpty(req)) return true;
        return string.Equals(req, actual?.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
