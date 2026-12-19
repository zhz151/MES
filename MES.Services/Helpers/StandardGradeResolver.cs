using Microsoft.EntityFrameworkCore;
using MES.Data;

namespace MES.Services.Helpers;

/// <summary>
/// 标准牌号（只读计算字段）统一解析器：
/// 1. 有工单号 → 取 WorkOrder.StandardGrade（为空或工单不存在则降级）；
/// 2. 降级/无工单号 → 用工厂牌号查 StandardGradeMapping 对照表，按「国数 → 美数 → 欧数」优先级取 StandardGrade；
/// 3. 兜底 = 工厂牌号本身。
/// 采购订单的「一致」口径（采购工厂牌号与工单工厂牌号去空格忽略大小写相同）由 ResolveForPurchase 提供。
/// </summary>
public static class StandardGradeResolver
{
    public const string CategoryCn = "国数";
    public const string CategoryUs = "美数";
    public const string CategoryEu = "欧数";

    /// <summary>工程牌号快照</summary>
    public readonly record struct WorkOrderGradeSnapshot(string? PlantGrade, string? StandardGrade);

    /// <summary>类别优先级：国数 0 → 美数 1 → 欧数 2 → 其它 3</summary>
    public static int CategoryPriorityOf(string? category)
    {
        var c = category?.Trim();
        if (string.Equals(c, CategoryCn, StringComparison.OrdinalIgnoreCase)) return 0;
        if (string.Equals(c, CategoryUs, StringComparison.OrdinalIgnoreCase)) return 1;
        if (string.Equals(c, CategoryEu, StringComparison.OrdinalIgnoreCase)) return 2;
        return 3;
    }

    /// <summary>
    /// 加载工厂牌号 → 标准牌号对照表（同一工厂牌号按 国数→美数→欧数 取优先级最高的一行）。
    /// key = Trim 后工厂牌号（OrdinalIgnoreCase）。
    /// </summary>
    public static async Task<Dictionary<string, string>> LoadPlantGradeLookupAsync(AppDbContext context)
    {
        var rows = await context.StandardGradeMappings
            .AsNoTracking()
            .Select(m => new { m.PlantGrade, m.StandardGradeCategory, m.StandardGrade })
            .ToListAsync();

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var priorities = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var plantGrade = row.PlantGrade?.Trim();
            var standardGrade = row.StandardGrade?.Trim();
            if (string.IsNullOrEmpty(plantGrade) || string.IsNullOrEmpty(standardGrade))
                continue;

            var priority = CategoryPriorityOf(row.StandardGradeCategory);
            if (priority >= 3) continue; // 只认 国数/美数/欧数
            if (!priorities.TryGetValue(plantGrade, out var existing) || priority < existing)
            {
                map[plantGrade] = standardGrade;
                priorities[plantGrade] = priority;
            }
        }
        return map;
    }

    /// <summary>按工厂牌号查对照表；查不到或工厂牌号为空时兜底返回工厂牌号本身。</summary>
    public static string? ResolveByPlantGrade(string? plantGrade, IReadOnlyDictionary<string, string> lookup)
    {
        if (string.IsNullOrWhiteSpace(plantGrade)) return plantGrade;
        var key = plantGrade.Trim();
        return lookup.TryGetValue(key, out var standardGrade) ? standardGrade : plantGrade;
    }

    /// <summary>按「工单号优先 → 工厂牌号查对照表 → 兜底工厂牌号」解析标准牌号。</summary>
    public static string? Resolve(
        string? workOrderNo,
        string? plantGrade,
        IReadOnlyDictionary<string, WorkOrderGradeSnapshot> workOrders,
        IReadOnlyDictionary<string, string> lookup)
    {
        if (!string.IsNullOrWhiteSpace(workOrderNo))
        {
            var woKey = workOrderNo.Trim();
            if (workOrders.TryGetValue(woKey, out var snapshot) && !string.IsNullOrWhiteSpace(snapshot.StandardGrade))
                return snapshot.StandardGrade;
        }
        return ResolveByPlantGrade(plantGrade, lookup);
    }

    /// <summary>
    /// 采购订单口径：工单命中且工单标准牌号非空，
    /// 并且采购工厂牌号与工单工厂牌号去空格后忽略大小写相同 → 用工单标准牌号；
    /// 否则按采购工厂牌号查对照表 → 兜底采购工厂牌号。
    /// </summary>
    public static string? ResolveForPurchase(
        string? purchasePlantGrade,
        string? workOrderNo,
        IReadOnlyDictionary<string, WorkOrderGradeSnapshot> workOrders,
        IReadOnlyDictionary<string, string> lookup)
    {
        if (!string.IsNullOrWhiteSpace(workOrderNo))
        {
            var woKey = workOrderNo.Trim();
            if (workOrders.TryGetValue(woKey, out var snapshot)
                && !string.IsNullOrWhiteSpace(snapshot.StandardGrade)
                && !string.IsNullOrWhiteSpace(purchasePlantGrade)
                && !string.IsNullOrWhiteSpace(snapshot.PlantGrade)
                && string.Equals(purchasePlantGrade.Trim(), snapshot.PlantGrade.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return snapshot.StandardGrade;
            }
        }
        return ResolveByPlantGrade(purchasePlantGrade, lookup);
    }

    /// <summary>批量加载工单牌号快照（key = Trim 后工单号，OrdinalIgnoreCase；按 1000 分片防 SQL 参数上限）。</summary>
    public static async Task<Dictionary<string, WorkOrderGradeSnapshot>> LoadWorkOrderGradesAsync(
        AppDbContext context,
        IEnumerable<string?> workOrderNos)
    {
        var keys = workOrderNos
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var map = new Dictionary<string, WorkOrderGradeSnapshot>(StringComparer.OrdinalIgnoreCase);
        if (keys.Count == 0) return map;

        foreach (var chunk in keys.Chunk(1000))
        {
            var rows = await context.WorkOrders
                .AsNoTracking()
                .Where(w => chunk.Contains(w.WorkOrderNo))
                .Select(w => new { w.WorkOrderNo, w.PlantGrade, w.StandardGrade })
                .ToListAsync();

            foreach (var row in rows)
            {
                var key = row.WorkOrderNo?.Trim();
                if (!string.IsNullOrEmpty(key))
                    map[key] = new WorkOrderGradeSnapshot(row.PlantGrade, row.StandardGrade);
            }
        }
        return map;
    }
}
