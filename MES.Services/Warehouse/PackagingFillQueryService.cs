using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Data;

namespace MES.Services.Warehouse;

/// <summary>
/// 成品包装记录只读查询（仓库上下文专用）。
/// 跨上下文读 <c>FinishedPackagingRecord</c>，绕过质量角色的授权限制。
/// </summary>
public class PackagingFillQueryService : IPackagingFillQueryService
{
    private readonly AppDbContext _context;
    private readonly IConfigParameterService? _configService;

    public PackagingFillQueryService(AppDbContext context, IConfigParameterService? configService = null)
    {
        _context = context;
        _configService = configService;
    }

    /// <summary>重量比较容差(kg)：读 PackagingThreshold/WeightTolerance，与入库校验同口径（默认 0.05），避免浮点尾差导致「已入完」判断失效。</summary>
    private async Task<decimal> ResolveWeightToleranceAsync()
    {
        if (_configService == null) return PackagingThresholdKeys.WeightToleranceDefault;
        var map = await _configService.GetConfigMapAsync(PackagingThresholdKeys.Category);
        return PackagingThresholdKeys.ResolveWeightTolerance(
            map.TryGetValue(PackagingThresholdKeys.WeightToleranceKey, out var v) ? v : null);
    }

    public async Task<List<PackagingInboundOptionDto>> GetOptionsAsync(string? keyword = null, string? warehouseCode = null, PackagingDestination? destination = null)
    {
        var weightTolerance = await ResolveWeightToleranceAsync();
        var query = _context.FinishedPackagingRecords.AsNoTracking();

        // 「一包一库」：成品库只收成品库去向的包，备料库只收备料库去向的包；
        // 对外库由调用方直接指定去向（无对应仓库编码）
        var resolved = destination ?? TryResolveDestination(warehouseCode);
        if (resolved is { } dest)
            query = query.Where(r => r.PackagingDestination == dest);

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            query = query.Where(r => r.PackagingNo.Contains(kw) || r.ProductionBatchNo.Contains(kw));
        }

        var records = await query
            .OrderByDescending(r => r.PackagingDate)
            .ThenByDescending(r => r.PackagingNo)
            .Select(r => new
            {
                r.PackagingNo,
                r.PackagingDate,
                r.ProductionBatchNo,
                r.AdditionalBatchNos,
                r.PackagingDestination,
                r.Quantity,
                r.Weight,
                r.Meters,
                r.TheoreticalWeight,
                r.HeatNo,
                r.LengthStatus,
                r.MinLength,
                r.MaxLength,
                // 归属工单号与实物属性（工厂牌号 / 名义规格 / 实际规格 / 制造状态 / 制态附录）均读包装记录快照（2026-11-24）
                r.WorkOrderNo,
                r.PlantGrade,
                r.Specification,
                r.ActualSpecification,
                r.ManufacturingStatus,
                r.ManufacturingStatusAppendix
            })
            .ToListAsync();

        if (records.Count == 0) return new List<PackagingInboundOptionDto>();

        // 来料单位 / 生产类型取自生产批次（包装记录本身不存）
        var batchNos = records
            .Select(r => r.ProductionBatchNo)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var batches = new Dictionary<string, (string? SourceName, string? ProductionType)>(StringComparer.OrdinalIgnoreCase);
        if (batchNos.Count > 0)
        {
            var rows = await _context.ProductionBatches.AsNoTracking()
                .Where(b => batchNos.Contains(b.ProductionBatchNo))
                .Select(b => new { b.ProductionBatchNo, b.SourceName, b.ProductionType })
                .ToListAsync();
            foreach (var b in rows)
                batches[b.ProductionBatchNo] = (b.SourceName, b.ProductionType);
        }

        // 同一包装编号 1:N，汇总已入库支数/重量供操作员判断是否已入库
        // 对外库读独立台账 EntrustedInventoryBatch；成品库/备料库读 InventoryBatch
        var packagingNos = records.Select(r => r.PackagingNo).ToList();
        var inboundMap = new Dictionary<string, (int Quantity, decimal Weight)>(StringComparer.OrdinalIgnoreCase);
        if (resolved == PackagingDestination.EntrustedFinished)
        {
            var rows = await _context.EntrustedInventoryBatches.AsNoTracking()
                .Where(b => b.PackagingNo != null && packagingNos.Contains(b.PackagingNo))
                .GroupBy(b => b.PackagingNo!)
                .Select(g => new
                {
                    PackagingNo = g.Key,
                    Quantity = g.Sum(x => x.InitialQuantity),
                    Weight = g.Sum(x => x.InitialWeight)
                })
                .ToListAsync();
            foreach (var x in rows) inboundMap[x.PackagingNo] = (x.Quantity, x.Weight);
        }
        else
        {
            var rows = await _context.InventoryBatches.AsNoTracking()
                .Where(b => b.PackagingNo != null && packagingNos.Contains(b.PackagingNo))
                .GroupBy(b => b.PackagingNo!)
                .Select(g => new
                {
                    PackagingNo = g.Key,
                    Quantity = g.Sum(x => x.InitialQuantity),
                    Weight = g.Sum(x => x.InitialWeight)
                })
                .ToListAsync();
            foreach (var x in rows) inboundMap[x.PackagingNo] = (x.Quantity, x.Weight);
        }

        // 定尺明细（二次查询：上面的匿名投影会丢弃 Include）
        var cutLineRows = await _context.FinishedPackagingCutLines.AsNoTracking()
            .Where(c => packagingNos.Contains(c.FinishedPackagingRecord.PackagingNo))
            .Select(c => new
            {
                c.FinishedPackagingRecord.PackagingNo,
                c.SequenceNumber,
                c.Length,
                c.Quantity,
                c.Weight
            })
            .ToListAsync();
        var cutLineMap = cutLineRows
            .GroupBy(x => x.PackagingNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(x => x.SequenceNumber).ThenBy(x => x.Length).ToList(),
                StringComparer.OrdinalIgnoreCase);

        // 按「包装编号 + 长度」汇总已入库（定尺入库行 MinLength == MaxLength == 长度）
        var lineStats = await _context.InventoryBatches.AsNoTracking()
            .Where(b => b.PackagingNo != null && packagingNos.Contains(b.PackagingNo)
                        && b.MinLength != null && b.MaxLength != null && b.MinLength == b.MaxLength)
            .GroupBy(b => new { b.PackagingNo, b.MinLength })
            .Select(g => new
            {
                g.Key.PackagingNo,
                g.Key.MinLength,
                Quantity = g.Sum(x => x.InitialQuantity),
                Weight = g.Sum(x => x.InitialWeight)
            })
            .ToListAsync();
        var lineStatMap = new Dictionary<(string No, decimal Length), (int Quantity, decimal Weight)>();
        foreach (var s in lineStats)
        {
            if (string.IsNullOrWhiteSpace(s.PackagingNo) || s.MinLength is null) continue;
            lineStatMap[(s.PackagingNo.Trim().ToUpperInvariant(), s.MinLength.Value)] = (s.Quantity, s.Weight);
        }

        var result = new List<PackagingInboundOptionDto>(records.Count);
        foreach (var r in records)
        {
            batches.TryGetValue(r.ProductionBatchNo, out var batch);
            inboundMap.TryGetValue(r.PackagingNo, out var stat);
            var isStock = r.PackagingDestination == PackagingDestination.FinishedStock;

            var dto = new PackagingInboundOptionDto
            {
                PackagingNo = r.PackagingNo,
                PackagingDate = r.PackagingDate,
                ProductionBatchNo = r.ProductionBatchNo,
                AdditionalBatchNos = r.AdditionalBatchNos,
                Quantity = r.Quantity,
                Weight = r.Weight,
                Meters = r.Meters,
                TheoreticalWeight = r.TheoreticalWeight,
                HeatNo = r.HeatNo,
                // 实物属性读包装记录快照（备料库可手改，不回读批次）
                PlantGrade = r.PlantGrade,
                Specification = r.Specification,
                ActualSpecification = r.ActualSpecification,
                ManufacturingStatus = r.ManufacturingStatus,
                ManufacturingStatusAppendix = r.ManufacturingStatusAppendix,
                LengthStatus = r.LengthStatus,
                MinLength = r.MinLength,
                MaxLength = r.MaxLength,
                SourceName = batch.SourceName,
                ProductionType = batch.ProductionType,
                // 备料成品不属于某个工单：工单号不带出
                WorkOrderNo = isStock ? null : r.WorkOrderNo,
                InboundQuantity = stat.Quantity,
                InboundWeight = stat.Weight
            };

            var statKeyPrefix = r.PackagingNo.Trim().ToUpperInvariant();
            if (cutLineMap.TryGetValue(r.PackagingNo, out var lines) && lines.Count > 0)
            {
                // 定尺族：逐长度算剩余量，整包剩余 = 各明细剩余之和
                foreach (var line in lines)
                {
                    lineStatMap.TryGetValue((statKeyPrefix, line.Length), out var lineStat);
                    dto.CutLines.Add(new PackagingInboundLineDto
                    {
                        Length = line.Length,
                        Quantity = line.Quantity,
                        Weight = line.Weight,
                        InboundQuantity = lineStat.Quantity,
                        InboundWeight = lineStat.Weight,
                        RemainingQuantity = Math.Max(0, line.Quantity - lineStat.Quantity),
                        RemainingWeight = Math.Max(0m, line.Weight - lineStat.Weight)
                    });
                }
                dto.RemainingQuantity = dto.CutLines.Sum(x => x.RemainingQuantity);
                dto.RemainingWeight = dto.CutLines.Sum(x => x.RemainingWeight);
            }
            else
            {
                // 非定尺（含对外库整包）：整包 1 行
                dto.RemainingQuantity = Math.Max(0, (r.Quantity ?? 0) - stat.Quantity);
                dto.RemainingWeight = Math.Max(0m, r.Weight - stat.Weight);
            }

            // 入完的包装不再出现在下拉里（定尺按支数判定，非定尺无支数时按重量判定）
            var fullyInbound = dto.CutLines.Count > 0
                ? dto.RemainingQuantity <= 0
                : dto.Quantity.HasValue
                    ? dto.RemainingQuantity <= 0
                    : dto.RemainingWeight <= weightTolerance;
            if (fullyInbound) continue;

            result.Add(dto);
        }

        return result;
    }

    /// <summary>仓库编码 → 入库向；非成品库（含空值）返回 null，不按去向过滤。与入库页卡片共用同一映射。</summary>
    private static PackagingDestination? TryResolveDestination(string? warehouseCode)
        => WarehouseInboundCardRules.TryResolvePackagingDestination(warehouseCode);
}
