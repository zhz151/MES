using Microsoft.EntityFrameworkCore;
using MES.Data;
using MES.Data.Entities.Order;
using MES.Data.Entities.WorkOrder;

namespace MES.Services.Helpers;

/// <summary>
/// 「订单阶段 + 订单工单分布」共享计算（2026-12-07）。
/// 消费方：订单列表 / 工单用料 / 工单需求调整 / 定尺单定尺现况（工单执行现况复用同一实现）。
/// 订单阶段来自 OrderListSummary.ScheduleStage；订单工单分布来自 WorkOrderExecutionSummary 的 (订单号, 工单阶段) 分组计数。
/// </summary>
public static class OrderStageDistributionHelper
{
    /// <summary>订单工单分布文本：固定顺序 锁(2)/产(3)/检(4)/停(0)/完(1)，零值省略；全 0 → "-"</summary>
    public static string FormatDistribution(int[] counts)
    {
        var sb = new System.Text.StringBuilder();
        if (counts[2] > 0) sb.Append(counts[2]).Append('锁');
        if (counts[3] > 0) sb.Append(counts[3]).Append('产');
        if (counts[4] > 0) sb.Append(counts[4]).Append('检');
        if (counts[0] > 0) sb.Append(counts[0]).Append('停');
        if (counts[1] > 0) sb.Append(counts[1]).Append('完');
        return sb.Length == 0 ? "-" : sb.ToString();
    }

    /// <summary>批量读取订单阶段（订单号 → OrderListSummary.ScheduleStage，null=未排）。</summary>
    public static async Task<Dictionary<string, int?>> LoadOrderStageMapAsync(AppDbContext context, IEnumerable<string?> salesOrderNos)
    {
        var orderNos = Normalize(salesOrderNos);
        if (orderNos.Count == 0) return new(StringComparer.OrdinalIgnoreCase);

        var rows = await context.Set<OrderListSummary>().AsNoTracking()
            .Where(o => orderNos.Contains(o.OrderNumber))
            .Select(o => new { o.OrderNumber, o.ScheduleStage })
            .ToListAsync();

        // SQL Server 排序规则不区分大小写；内存字典仍显式忽略大小写
        var map = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows) map[r.OrderNumber] = r.ScheduleStage;
        return map;
    }

    /// <summary>批量计算订单工单分布（订单号 → 分布文本）。无工单行时不出现在结果中（调用方按 null 显示 "-"）。</summary>
    public static async Task<Dictionary<string, string>> LoadDistributionMapAsync(AppDbContext context, IEnumerable<string?> salesOrderNos)
    {
        var orderNos = Normalize(salesOrderNos);
        if (orderNos.Count == 0) return new(StringComparer.OrdinalIgnoreCase);

        var buckets = await context.Set<WorkOrderExecutionSummary>().AsNoTracking()
            .Where(e => orderNos.Contains(e.SalesOrderNo))
            .GroupBy(e => new { e.SalesOrderNo, e.ScheduleStage })
            .Select(g => new { g.Key.SalesOrderNo, g.Key.ScheduleStage, Count = g.Count() })
            .ToListAsync();

        var countsByOrder = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in buckets)
        {
            if (b.ScheduleStage < 0 || b.ScheduleStage > 4) continue;
            if (!countsByOrder.TryGetValue(b.SalesOrderNo, out var counts))
            {
                counts = new int[5]; // 下标=阶段：0暂停 1完成 2原锁 3在产 4成检
                countsByOrder[b.SalesOrderNo] = counts;
            }
            counts[b.ScheduleStage] = b.Count;
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in countsByOrder) result[kv.Key] = FormatDistribution(kv.Value);
        return result;
    }

    private static List<string> Normalize(IEnumerable<string?> salesOrderNos) =>
        salesOrderNos.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
