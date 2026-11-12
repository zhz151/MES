using Microsoft.EntityFrameworkCore;
using MES.Core.Enums;
using MES.Data;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Warehouse;

namespace MES.Services.Helpers;

/// <summary>
/// 采购单状态判定的**唯一出口**。
/// 入库同步（InventorySyncService）、采购单编辑 / 强制完成切换 / 数据修复（PurchaseOrderService）
/// 必须共用同一口径，否则同一张单会被两套算法交替改写、在「已完成」和「超量到货」之间来回跳
/// （2026-11-10 修复 CG260301075：入库走支数口径判 Completed，编辑走重量口径判 OverReceived）。
/// 口径 = 净到货重量（已到货重量 − 退货重量）。
/// </summary>
public static class PurchaseOrderStatusHelper
{
    /// <summary>
    /// 按净到货重量重算采购单状态：Open / Partial / Completed / OverReceived。
    /// 超量判定优先于完成判定；IsForceCompleted 由调用方提前判断，本方法不处理强制完成。
    /// </summary>
    public static void Recalc(PurchaseOrder order, decimal completeRatio, decimal completeDeviation,
        decimal overRatio, decimal overDeviation, decimal returnWeight)
    {
        var received = Math.Max(0, order.ReceivedWeight - returnWeight);
        if (received == 0)
            order.Status = PurchaseOrderStatus.Open;
        else if (received > order.Weight * overRatio
                 && received - order.Weight > overDeviation)
            order.Status = PurchaseOrderStatus.OverReceived;
        else if (IsThresholdMet(received, order.Weight, completeRatio, completeDeviation))
            order.Status = PurchaseOrderStatus.Completed;
        else
            order.Status = PurchaseOrderStatus.Partial;
    }

    /// <summary>
    /// 判断执行量是否达到完成阈值：
    /// total ≥ planWeight × ratio 且 total ≥ planWeight − deviation。
    /// </summary>
    public static bool IsThresholdMet(decimal total, decimal planWeight,
        decimal purchaseCompleteRatio, decimal purchaseCompleteDeviation)
        => total >= planWeight * purchaseCompleteRatio && total >= planWeight - purchaseCompleteDeviation;

    /// <summary>
    /// 按采购单号汇总退货量（仅统计退货出库 ReturnOut 的出库支数/重量）。
    /// 关联链：采购单号 → 仓库批（InventoryBatch.SourceOrderNo）→ 退货出库记录（ReturnSourceInventoryBatchNo）。
    /// </summary>
    public static async Task<Dictionary<string, (int Quantity, decimal Weight)>> GetReturnSummaryByOrderNoAsync(
        AppDbContext context, IReadOnlyCollection<string> orderNos)
    {
        var result = new Dictionary<string, (int, decimal)>(StringComparer.OrdinalIgnoreCase);
        if (orderNos.Count == 0) return result;
        foreach (var no in orderNos.Distinct(StringComparer.OrdinalIgnoreCase))
            result[no] = (0, 0m);

        // 按采购单号查其采购入库的仓库批，建立「原仓库批批次号 → 采购单号」映射
        var batches = await context.InventoryBatches.AsNoTracking()
            .Where(b => b.SourceOrderNo != null && orderNos.Contains(b.SourceOrderNo))
            .Select(b => new { b.InventoryBatchNo, b.SourceOrderNo })
            .ToListAsync();

        var batchNoToOrderNo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in batches.Where(b => !string.IsNullOrEmpty(b.InventoryBatchNo) && !string.IsNullOrEmpty(b.SourceOrderNo)))
            batchNoToOrderNo[b.InventoryBatchNo!] = b.SourceOrderNo!;
        if (batchNoToOrderNo.Count == 0) return result;

        // 退货出库以「退货-原仓库批（ReturnSourceInventoryBatchNo）」反查原仓库批再关联采购单
        var batchNos = batchNoToOrderNo.Keys.ToList();
        foreach (var chunk in batchNos.Chunk(1000))
        {
            var outbounds = await context.OutboundRecords.AsNoTracking()
                .Where(o => o.OutboundType == OutboundType.ReturnOut
                         && o.ReturnSourceInventoryBatchNo != null
                         && chunk.Contains(o.ReturnSourceInventoryBatchNo))
                .ToListAsync();
            foreach (var o in outbounds)
            {
                if (!batchNoToOrderNo.TryGetValue(o.ReturnSourceInventoryBatchNo!, out var orderNo)) continue;
                var (q, w) = result[orderNo];
                result[orderNo] = (q + o.OutboundQuantity, w + o.OutboundWeight);
            }
        }
        return result;
    }
}
