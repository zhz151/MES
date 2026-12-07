using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.DTOs.Warehouse;
using MES.Core.Enums;
using MES.Core.Interfaces.Warehouse;
using MES.Data;

namespace MES.Services.Warehouse;

/// <summary>
/// 仓库入库页「未完成待入库」卡片数据源实现（跨上下文只读查询）。
/// <para>
/// 完成判据全部取自既有落库状态，不引入重量容差：
/// 采购单 <see cref="PurchaseOrderStatus"/>（Open / Partial）、
/// 委外穿孔子项 <c>ProcessStatus</c>（Sent / PartialReturned）、
/// 委外制成品 <see cref="SubcontractOrderStatus"/>（Sent / PartialReturned）。
/// </para>
/// </summary>
public class WarehousePendingInboundService : IWarehousePendingInboundService
{
    private readonly AppDbContext _context;

    public WarehousePendingInboundService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<PendingPurchaseInboundDto>> GetPendingPurchasesAsync(string? warehouseCode, string? keyword = null)
    {
        var query = _context.PurchaseOrders.AsNoTracking()
            .Where(o => o.Status == PurchaseOrderStatus.Open || o.Status == PurchaseOrderStatus.Partial);

        // 形态过滤：入库时实收形态必须等于采购单 MaterialCategory（InventoryBatchWriteService 硬校验），
        // 故按目标仓库允许形态过滤，避免圆棒库看到荒管采购单等。
        var forms = GetAllowedForms(warehouseCode);
        if (forms != null)
        {
            var formList = forms.ToList();
            query = query.Where(o => formList.Contains(o.MaterialCategory));
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            query = query.Where(o =>
                o.OrderNo.Contains(kw)
                || (o.SupplierName != null && o.SupplierName.Contains(kw))
                || o.PlantGrade.Contains(kw)
                || o.Specification.Contains(kw)
                || (o.SourceWorkOrderNo != null && o.SourceWorkOrderNo.Contains(kw)));
        }

        var rows = await query
            .OrderBy(o => o.RequiredDate)
            .ThenBy(o => o.OrderNo)
            .ToListAsync();

        return rows.Select(o => new PendingPurchaseInboundDto
        {
            OrderNo = o.OrderNo,
            SupplierName = o.SupplierName,
            MaterialCategory = o.MaterialCategory.ToString(),
            PlantGrade = o.PlantGrade,
            Specification = o.Specification,
            Quantity = o.Quantity,
            Weight = o.Weight,
            ReceivedQuantity = o.ReceivedQuantity,
            ReceivedWeight = o.ReceivedWeight,
            RemainingWeight = Math.Max(0m, o.Weight - o.ReceivedWeight),
            SourceWorkOrderNo = o.SourceWorkOrderNo,
            OrderDate = o.OrderDate,
            RequiredDate = o.RequiredDate,
            Status = o.Status.ToString()
        }).ToList();
    }

    public async Task<List<PendingPiercingInboundDto>> GetPendingPiercingsAsync(string? warehouseCode, string? keyword = null)
    {
        var forms = GetAllowedForms(warehouseCode);

        // 「未发出」不显示：委外穿孔单头必须已有「委外穿孔出库」记录
        var sentOrderNos = await _context.OutboundRecords.AsNoTracking()
            .Where(o => o.OutboundType == OutboundType.SubcontractOut && o.SourceOrderNo != null)
            .Select(o => o.SourceOrderNo!)
            .Distinct()
            .ToListAsync();
        var sentSet = sentOrderNos.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (sentSet.Count == 0) return new List<PendingPiercingInboundDto>();

        var items = await _context.SubcontractReturnItems.AsNoTracking()
            .Include(i => i.SubcontractOrder)
            .Where(i => !i.IsForceCompleted)
            .ToListAsync();

        var kw = string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim();

        // 单号取「子项冗余列 ?? 单头」：OrderNo 冗余列仅数据导入覆盖匹配时回填，
        // 常规建单路径不写入（真库实测全为 NULL），只认子项列会让卡片恒空。
        var result = items
            .Select(i => (Item: i, OrderNo: i.OrderNo ?? i.SubcontractOrder?.OrderNo))
            .Where(x => x.OrderNo is not null && sentSet.Contains(x.OrderNo))
            .Where(x => IsUnfinishedStatus(x.Item.ProcessStatus))
            .Where(x => forms == null || forms.Contains(x.Item.MaterialCategory))
            .Where(x => kw == null
                || Contains(x.OrderNo, kw)
                || Contains(x.Item.SubcontractOrder?.SupplierName, kw)
                || x.Item.MaterialCategory.ToString().Contains(kw, StringComparison.OrdinalIgnoreCase)
                || Contains(x.Item.PlantGrade, kw)
                || Contains(x.Item.ProcessSpecification, kw)
                || Contains(x.Item.SourceWorkOrderNo, kw))
            .Select(x => new PendingPiercingInboundDto
            {
                OrderNo = x.OrderNo!,
                Sequence = x.Item.Sequence,
                SupplierName = x.Item.SubcontractOrder?.SupplierName,
                MaterialCategory = x.Item.MaterialCategory.ToString(),
                PlantGrade = x.Item.PlantGrade,
                ProcessSpecification = x.Item.ProcessSpecification,
                RequiredQuantity = x.Item.RequiredQuantity,
                RequiredWeight = x.Item.RequiredWeight,
                ReturnedQuantity = x.Item.ReturnedQuantity,
                ReturnedWeight = x.Item.ReturnedWeight,
                RemainingWeight = Math.Max(0m, (x.Item.RequiredWeight ?? 0m) - x.Item.ReturnedWeight),
                SourceWorkOrderNo = x.Item.SourceWorkOrderNo,
                OrderDate = x.Item.SubcontractOrder?.OrderDate ?? default,
                ReturnDeadline = x.Item.SubcontractOrder?.ReturnDeadline,
                Status = NormalizeStatus(x.Item.ProcessStatus)
            })
            .ToList();

        // 单头级行（2026-12-07）：仓库允许单头发出形态时列「未加工原料退回」（当前仅圆棒库收圆棒）。
        // 无子项序号 —— 未加工退回不涉及子项；已回收量取该单全部回收批合计。
        // ⚠️ 归属仓库按「实际发出批形态」判定（出库记录 → 原批 MaterialForm）：
        //    单头 OutMaterialCategory 为人工选择，可能与实际发出形态不一致
        //    （真库 WW261207001 单头记 RoughTube，实际发出批为 RoundBar@圆棒库）；
        //    仅在无出库记录可查时回落单头字段。
        if (forms is { Count: > 0 })
        {
            var headers = await _context.SubcontractOrders.AsNoTracking()
                .Where(o => o.Status == SubcontractOrderStatus.Sent || o.Status == SubcontractOrderStatus.PartialReturned)
                .ToListAsync();
            var sentHeaders = headers.Where(o => sentSet.Contains(o.OrderNo)).ToList();

            var outFormRows = await (
                from r in _context.OutboundRecords.AsNoTracking()
                where r.OutboundType == OutboundType.SubcontractOut && r.InventoryBatchNo != null
                join b in _context.InventoryBatches.AsNoTracking()
                    on r.InventoryBatchNo! equals b.InventoryBatchNo
                select new { r.SourceOrderNo, b.MaterialForm })
                .ToListAsync();
            var outFormMap = outFormRows
                .Where(x => x.SourceOrderNo != null)
                .GroupBy(x => x.SourceOrderNo!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(x => x.MaterialForm).ToHashSet(),
                    StringComparer.OrdinalIgnoreCase);

            var candidates = sentHeaders
                .Select(o =>
                {
                    var actualForms = outFormMap.TryGetValue(o.OrderNo, out var fs) && fs.Count > 0
                        ? fs
                        : new HashSet<MaterialForm> { o.OutMaterialCategory };
                    return (Order: o, Matched: actualForms.Where(f => forms.Contains(f)).ToList());
                })
                .Where(x => x.Matched.Count > 0)
                .ToList();

            if (candidates.Count > 0)
            {
                var candidateNos = candidates.Select(x => x.Order.OrderNo).ToList();
                var inSummary = await _context.InventoryBatches.AsNoTracking()
                    .Where(b => b.SourceOrderNo != null && candidateNos.Contains(b.SourceOrderNo))
                    .GroupBy(b => b.SourceOrderNo)
                    .Select(g => new
                    {
                        OrderNo = g.Key!,
                        Quantity = g.Sum(b => (int?)b.InitialQuantity) ?? 0,
                        Weight = g.Sum(b => (decimal?)b.InitialWeight) ?? 0m
                    })
                    .ToListAsync();
                var inMap = inSummary.ToDictionary(x => x.OrderNo, StringComparer.OrdinalIgnoreCase);

                // 实发量（出库汇总）——单头行「应回」= 实际发出量，不取单头计划值
                // （真库 WW260506001 计划 10000kg、实发 4244kg；WW261207001 计划支数 0、实发 13 支）。
                var outSummary = await _context.OutboundRecords.AsNoTracking()
                    .Where(r => r.OutboundType == OutboundType.SubcontractOut
                                && r.SourceOrderNo != null
                                && candidateNos.Contains(r.SourceOrderNo))
                    .GroupBy(r => r.SourceOrderNo)
                    .Select(g => new
                    {
                        OrderNo = g.Key!,
                        Quantity = g.Sum(r => (int?)r.OutboundQuantity) ?? 0,
                        Weight = g.Sum(r => (decimal?)r.OutboundWeight) ?? 0m
                    })
                    .ToListAsync();
                var outMap = outSummary.ToDictionary(x => x.OrderNo, StringComparer.OrdinalIgnoreCase);

                foreach (var candidate in candidates)
                {
                    var o = candidate.Order;
                    if (kw != null
                        && !Contains(o.OrderNo, kw)
                        && !Contains(o.SupplierName, kw)
                        && !Contains(o.OutPlantGrade, kw)
                        && !Contains(o.OutSpecification, kw))
                        continue;

                    inMap.TryGetValue(o.OrderNo, out var inStat);
                    var inQuantity = inStat?.Quantity ?? 0;
                    var inWeight = inStat?.Weight ?? 0m;
                    outMap.TryGetValue(o.OrderNo, out var outStat);
                    var actualOutQuantity = outStat?.Quantity ?? o.OutQuantity;
                    var actualOutWeight = outStat?.Weight ?? o.OutWeight;

                    result.Add(new PendingPiercingInboundDto
                    {
                        OrderNo = o.OrderNo,
                        Sequence = null,
                        SupplierName = o.SupplierName,
                        MaterialCategory = candidate.Matched[0].ToString(),
                        PlantGrade = o.OutPlantGrade,
                        ProcessSpecification = o.OutSpecification,
                        RequiredQuantity = actualOutQuantity,
                        RequiredWeight = actualOutWeight,
                        ReturnedQuantity = inQuantity,
                        ReturnedWeight = inWeight,
                        RemainingWeight = Math.Max(0m, actualOutWeight - inWeight),
                        SourceWorkOrderNo = null,
                        OrderDate = o.OrderDate,
                        ReturnDeadline = o.ReturnDeadline,
                        Status = o.Status.ToString()
                    });
                }
            }
        }

        return result
            .OrderBy(r => r.OrderDate)
            .ThenBy(r => r.OrderNo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Sequence ?? 0)
            .ToList();
    }

    public async Task<List<PendingSubcontractFinishedInboundDto>> GetPendingSubcontractFinishedAsync(string? warehouseCode, string? keyword = null)
    {
        _ = warehouseCode; // 委外制成品单无回收形态字段（MAT-017 回收目标仅登记参考），暂不做形态过滤（用户 2026-12-07 拍板）

        var orders = await _context.SubcontractFinishedOrders.AsNoTracking()
            .Where(o => !o.IsForceCompleted
                && (o.Status == SubcontractOrderStatus.Sent || o.Status == SubcontractOrderStatus.PartialReturned))
            .ToListAsync();
        if (orders.Count == 0) return new List<PendingSubcontractFinishedInboundDto>();

        var orderNos = orders.Select(o => o.OrderNo).ToList();

        // 实发量（出库记录聚合）——「未发出」（实发 0）不显示
        var outSummary = await _context.OutboundRecords.AsNoTracking()
            .Where(r => r.OutboundType == OutboundType.SubcontractManufacturingOut
                        && r.SourceOrderNo != null
                        && orderNos.Contains(r.SourceOrderNo))
            .GroupBy(r => r.SourceOrderNo)
            .Select(g => new
            {
                OrderNo = g.Key!,
                Quantity = g.Sum(r => (int?)r.OutboundQuantity) ?? 0,
                Weight = g.Sum(r => (decimal?)r.OutboundWeight) ?? 0m
            })
            .ToListAsync();
        var outMap = outSummary.ToDictionary(x => x.OrderNo, StringComparer.OrdinalIgnoreCase);

        // 已回收量（入库批聚合，两档合计）
        var inSummary = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.SourceOrderNo != null && orderNos.Contains(b.SourceOrderNo))
            .GroupBy(b => b.SourceOrderNo)
            .Select(g => new
            {
                OrderNo = g.Key!,
                Quantity = g.Sum(b => (int?)b.InitialQuantity) ?? 0,
                Weight = g.Sum(b => (decimal?)b.InitialWeight) ?? 0m
            })
            .ToListAsync();
        var inMap = inSummary.ToDictionary(x => x.OrderNo, StringComparer.OrdinalIgnoreCase);

        var kw = string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim();

        var result = new List<PendingSubcontractFinishedInboundDto>(orders.Count);
        foreach (var o in orders)
        {
            if (!outMap.TryGetValue(o.OrderNo, out var outStat) || outStat.Weight <= 0m) continue;

            inMap.TryGetValue(o.OrderNo, out var inStat);
            var inQuantity = inStat?.Quantity ?? 0;
            var inWeight = inStat?.Weight ?? 0m;
            var completionLine = outStat.Weight * o.RequiredRecoveryRate / 100m;
            var remaining = Math.Max(0m, completionLine - inWeight);

            if (kw != null
                && !Contains(o.OrderNo, kw)
                && !Contains(o.SupplierName, kw)
                && !Contains(o.OutPlantGrade, kw)
                && !Contains(o.OutSpecification, kw)
                && !Contains(o.TargetSpecification, kw)
                && !Contains(o.WorkOrderNo, kw))
                continue;

            result.Add(new PendingSubcontractFinishedInboundDto
            {
                OrderNo = o.OrderNo,
                SupplierName = o.SupplierName,
                OutMaterialForm = o.OutMaterialForm.ToString(),
                OutPlantGrade = o.OutPlantGrade,
                OutSpecification = o.OutSpecification,
                TargetSpecification = o.TargetSpecification,
                RequiredRecoveryRate = o.RequiredRecoveryRate,
                OutQuantity = o.OutQuantity,
                OutWeight = o.OutWeight,
                ActualOutQuantity = outStat.Quantity,
                ActualOutWeight = outStat.Weight,
                InQuantity = inQuantity,
                InWeight = inWeight,
                CompletionLineWeight = completionLine,
                RemainingWeight = remaining,
                WorkOrderNo = o.WorkOrderNo,
                OrderDate = o.OrderDate,
                RequireRecoveryDate = o.RequireRecoveryDate,
                Status = o.Status.ToString()
            });
        }

        return result
            .OrderBy(r => r.RequireRecoveryDate ?? DateTime.MaxValue)
            .ThenBy(r => r.OrderNo, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 取目标仓库允许的物料形态白名单；仓库未知 / 编码为空时返回 null（不过滤）。
    /// 单一真源：<see cref="WarehouseMaterialDimensions.WarehouseAllowedDimensions"/>。
    /// </summary>
    private static IReadOnlyCollection<MaterialForm>? GetAllowedForms(string? warehouseCode)
    {
        if (string.IsNullOrWhiteSpace(warehouseCode)) return null;
        return WarehouseMaterialDimensions.WarehouseAllowedDimensions.TryGetValue(warehouseCode.Trim(), out var rule)
            ? rule.Forms
            : null;
    }

    private static bool IsUnfinishedStatus(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return true;
        return Enum.TryParse<SubcontractOrderStatus>(raw.Trim(), true, out var s)
               && s is SubcontractOrderStatus.Sent or SubcontractOrderStatus.PartialReturned;
    }

    private static string NormalizeStatus(string? raw)
        => Enum.TryParse<SubcontractOrderStatus>(raw?.Trim(), true, out var s)
            ? s.ToString()
            : SubcontractOrderStatus.Sent.ToString();

    private static bool Contains(string? value, string keyword)
        => value != null && value.Contains(keyword, StringComparison.OrdinalIgnoreCase);
}
