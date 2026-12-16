using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Quality;
using MES.Services.Helpers;

namespace MES.Services.Quality;

/// <summary>
/// 无损检验报告（涡流/超声波）服务（2026-11-01）。
/// <para>
/// 与「检验记录」两笔账：检验记录记流水，本表记 14 项技术参数；
/// 按成品检验记录唯一性同口径（生产批号 + 检验项目 + 检验日期 + 检验员 + 定尺长度）松关联
/// （不建外键，与理化检测 9 类记录同范式）。
/// 2026-12-16 起全部字段均为实体存储列（含炉号/关联工单号/工厂牌号/标准牌号/产品标准，可手工修正）；
/// 新建时上述字段留空则按生产批号默认带出（手工填写值优先）。
/// </para>
/// </summary>
public class NdtInspectionReportService : INdtInspectionReportService
{
    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;

    /// <summary>允许的无损检测类型（检验工段 Key，见 <see cref="SectionKeys"/>）</summary>
    private static readonly string[] AllowedTypes =
    {
        nameof(SectionKeys.EddyCurrent),
        nameof(SectionKeys.Ultrasonic),
    };

    public NdtInspectionReportService(AppDbContext context, IMemoryCache cache)
    {
        _context = context;
        _cache = cache;
    }

    public async Task<NdtInspectionReportDto?> GetByIdAsync(int id)
    {
        return await _context.NdtInspectionReports
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(MapToDtoExpr())
            .FirstOrDefaultAsync();
    }

    public async Task<PagedResult<NdtInspectionReportDto>> GetAllAsync(QueryParams query)
    {
        var queryable = _context.NdtInspectionReports
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(r =>
                r.ProductionBatchNo.Contains(kw) ||
                (r.Inspector != null && r.Inspector.Contains(kw)) ||
                r.InspectionType.Contains(kw) ||
                (r.FurnaceNo != null && r.FurnaceNo.Contains(kw)) ||
                (r.WorkOrderNo != null && r.WorkOrderNo.Contains(kw)) ||
                (r.PlantGrade != null && r.PlantGrade.Contains(kw)) ||
                (r.StandardGrade != null && r.StandardGrade.Contains(kw)) ||
                (r.ProductStandard != null && r.ProductStandard.Contains(kw)) ||
                (r.ManufacturingSpec != null && r.ManufacturingSpec.Contains(kw)) ||
                (r.ProductStatus != null && r.ProductStatus.Contains(kw)) ||
                (r.FixedLength != null && r.FixedLength.Contains(kw)) ||
                (r.DefectDescription != null && r.DefectDescription.Contains(kw)) ||
                (r.QualificationLevel != null && r.QualificationLevel.Contains(kw)) ||
                (r.InspectionStandard != null && r.InspectionStandard.Contains(kw)) ||
                (r.InspectionGrade != null && r.InspectionGrade.Contains(kw)) ||
                (r.InstrumentModel != null && r.InstrumentModel.Contains(kw)) ||
                (r.NdtMethod != null && r.NdtMethod.Contains(kw)) ||
                (r.StandardSampleSize != null && r.StandardSampleSize.Contains(kw)) ||
                (r.StandardSampleDefect != null && r.StandardSampleDefect.Contains(kw)) ||
                (r.ProbeType != null && r.ProbeType.Contains(kw)) ||
                (r.Couplant != null && r.Couplant.Contains(kw)) ||
                (r.CalibrationFrequency != null && r.CalibrationFrequency.Contains(kw)) ||
                (r.DetectionFrequency != null && r.DetectionFrequency.Contains(kw)) ||
                (r.DetectionSensitivity != null && r.DetectionSensitivity.Contains(kw)) ||
                (r.DetectionPhase != null && r.DetectionPhase.Contains(kw)) ||
                (r.DetectionSpeed != null && r.DetectionSpeed.Contains(kw)));
        }

        if (query.InspectionDateFrom.HasValue)
            queryable = queryable.Where(r => r.InspectionDate >= query.InspectionDateFrom.Value);
        if (query.InspectionDateTo.HasValue)
            queryable = queryable.Where(r => r.InspectionDate < query.InspectionDateTo.Value.AddDays(1));

        queryable = queryable.ApplyFilters(query.Filters);

        var totalCount = await queryable.CountAsync();
        queryable = queryable.ApplySort(query.SortBy ?? "inspectiondate", query.IsDescending);

        var items = await queryable
            .Skip(query.Skip).Take(query.PageSize)
            .Select(MapToDtoExpr()).ToListAsync();

        return new PagedResult<NdtInspectionReportDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<NdtInspectionReportDto> CreateAsync(CreateNdtInspectionReportRequest request)
    {
        // 归一后写回请求，避免小写入参落库（显示层按枚举名反查中文）
        request.InspectionType = NormalizeInspectionType(request.InspectionType);
        request.ProductStatus = NormalizeProductStatus(request.ProductStatus);
        if (request.IsFixedLength && string.IsNullOrWhiteSpace(request.FixedLength))
            throw new BusinessException("定尺时定尺长度不能为空");
        if (!request.IsFixedLength)
            request.FixedLength = null;

        await ApplyDefaultsFromBatchAsync(new List<CreateNdtInspectionReportRequest> { request });

        var entity = MapToEntity(request);
        _context.NdtInspectionReports.Add(entity);
        await _context.SaveChangesAsync();
        _cache.Remove(CacheKeys.NdtInspectionReportFilterContexts);
        return MapToDto(entity);
    }

    public async Task<NdtInspectionReportDto> UpdateAsync(int id, UpdateNdtInspectionReportRequest request)
    {
        var entity = await _context.NdtInspectionReports.FindAsync(id)
            ?? throw new BusinessException("无损检验报告不存在");

        if (!string.IsNullOrWhiteSpace(request.InspectionType))
            entity.InspectionType = NormalizeInspectionType(request.InspectionType);
        if (request.ProductStatus != null)
            entity.ProductStatus = NormalizeProductStatus(request.ProductStatus);

        entity.InspectionDate = request.InspectionDate;
        entity.ProductionBatchNo = request.ProductionBatchNo ?? entity.ProductionBatchNo;
        entity.Inspector = request.Inspector ?? entity.Inspector;
        entity.FurnaceNo = request.FurnaceNo ?? entity.FurnaceNo;
        entity.WorkOrderNo = request.WorkOrderNo ?? entity.WorkOrderNo;
        entity.PlantGrade = request.PlantGrade ?? entity.PlantGrade;
        entity.StandardGrade = request.StandardGrade ?? entity.StandardGrade;
        entity.ProductStandard = request.ProductStandard ?? entity.ProductStandard;
        entity.ManufacturingSpec = request.ManufacturingSpec ?? entity.ManufacturingSpec;
        entity.Quantity = request.Quantity ?? entity.Quantity;
        entity.QualifiedQuantity = request.QualifiedQuantity ?? entity.QualifiedQuantity;
        entity.DefectTotalQuantity = request.DefectTotalQuantity ?? entity.DefectTotalQuantity;
        entity.DefectDescription = request.DefectDescription ?? entity.DefectDescription;

        // 定尺三态：IsFixedLength 有值则切换；切为非定尺时清空定尺长度
        if (request.IsFixedLength.HasValue)
        {
            entity.IsFixedLength = request.IsFixedLength.Value;
            if (!entity.IsFixedLength)
                entity.FixedLength = null;
            else
                entity.FixedLength = request.FixedLength ?? entity.FixedLength;
        }
        else if (request.FixedLength != null)
        {
            entity.FixedLength = request.FixedLength;
        }
        if (entity.IsFixedLength && string.IsNullOrWhiteSpace(entity.FixedLength))
            throw new BusinessException("定尺时定尺长度不能为空");

        entity.QualificationLevel = request.QualificationLevel ?? entity.QualificationLevel;
        entity.InspectionStandard = request.InspectionStandard ?? entity.InspectionStandard;
        entity.InspectionGrade = request.InspectionGrade ?? entity.InspectionGrade;
        entity.InstrumentModel = request.InstrumentModel ?? entity.InstrumentModel;
        entity.NdtMethod = request.NdtMethod ?? entity.NdtMethod;
        entity.StandardSampleSize = request.StandardSampleSize ?? entity.StandardSampleSize;
        entity.StandardSampleDefect = request.StandardSampleDefect ?? entity.StandardSampleDefect;
        entity.ProbeType = request.ProbeType ?? entity.ProbeType;
        entity.Couplant = request.Couplant ?? entity.Couplant;
        entity.CalibrationFrequency = request.CalibrationFrequency ?? entity.CalibrationFrequency;
        entity.DetectionFrequency = request.DetectionFrequency ?? entity.DetectionFrequency;
        entity.DetectionSensitivity = request.DetectionSensitivity ?? entity.DetectionSensitivity;
        entity.DetectionPhase = request.DetectionPhase ?? entity.DetectionPhase;
        entity.DetectionSpeed = request.DetectionSpeed ?? entity.DetectionSpeed;

        await _context.SaveChangesAsync();
        _cache.Remove(CacheKeys.NdtInspectionReportFilterContexts);
        return MapToDto(entity);
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.NdtInspectionReports.FindAsync(id)
            ?? throw new BusinessException("无损检验报告不存在");
        _context.NdtInspectionReports.Remove(entity);
        await _context.SaveChangesAsync();
        _cache.Remove(CacheKeys.NdtInspectionReportFilterContexts);
    }

    public async Task<List<NdtInspectionReportDto>> BatchCreateAsync(List<CreateNdtInspectionReportRequest> requests)
    {
        if (requests.Count == 0) return new List<NdtInspectionReportDto>();
        foreach (var r in requests)
        {
            r.InspectionType = NormalizeInspectionType(r.InspectionType);
            r.ProductStatus = NormalizeProductStatus(r.ProductStatus);
            if (r.IsFixedLength && string.IsNullOrWhiteSpace(r.FixedLength))
                throw new BusinessException("定尺时定尺长度不能为空");
            if (!r.IsFixedLength)
                r.FixedLength = null;
        }

        await ApplyDefaultsFromBatchAsync(requests);

        var entities = requests.Select(MapToEntity).ToList();
        _context.NdtInspectionReports.AddRange(entities);
        await _context.SaveChangesAsync();
        _cache.Remove(CacheKeys.NdtInspectionReportFilterContexts);
        return entities.Select(MapToDto).ToList();
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.NdtInspectionReportFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var all = await _context.NdtInspectionReports
                .AsNoTracking()
                .Select(r => new
                {
                    r.Inspector,
                    r.ProductionBatchNo,
                    r.InspectionType,
                    r.FurnaceNo,
                    r.WorkOrderNo,
                    r.PlantGrade,
                    r.StandardGrade,
                    r.ProductStandard,
                    r.ManufacturingSpec,
                    r.ProductStatus,
                    r.FixedLength,
                    r.Quantity,
                    r.QualifiedQuantity,
                    r.DefectTotalQuantity,
                    r.DefectDescription,
                    r.QualificationLevel,
                    r.InspectionStandard,
                    r.InspectionGrade,
                    r.InstrumentModel,
                    r.NdtMethod,
                    r.StandardSampleSize,
                    r.StandardSampleDefect,
                    r.ProbeType,
                    r.Couplant,
                    r.CalibrationFrequency,
                    r.DetectionFrequency,
                    r.DetectionSensitivity,
                    r.DetectionPhase,
                    r.DetectionSpeed,
                    r.InspectionDate,
                })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["Inspector"] = all.Select(x => x.Inspector ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["ProductionBatchNo"] = all.Select(x => x.ProductionBatchNo ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["InspectionType"] = all.Select(x => x.InspectionType ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["FurnaceNo"] = all.Select(x => x.FurnaceNo ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["WorkOrderNo"] = all.Select(x => x.WorkOrderNo ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["PlantGrade"] = all.Select(x => x.PlantGrade ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["StandardGrade"] = all.Select(x => x.StandardGrade ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["ProductStandard"] = all.Select(x => x.ProductStandard ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["ManufacturingSpec"] = all.Select(x => x.ManufacturingSpec ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["ProductStatus"] = all.Select(x => x.ProductStatus ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["FixedLength"] = all.Select(x => x.FixedLength ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["Quantity"] = all.Where(x => x.Quantity.HasValue).Select(x => x.Quantity!.Value).Distinct().OrderBy(v => v).Select(v => v.ToString()).ToList(),
                ["QualifiedQuantity"] = all.Where(x => x.QualifiedQuantity.HasValue).Select(x => x.QualifiedQuantity!.Value).Distinct().OrderBy(v => v).Select(v => v.ToString()).ToList(),
                ["DefectTotalQuantity"] = all.Where(x => x.DefectTotalQuantity.HasValue).Select(x => x.DefectTotalQuantity!.Value).Distinct().OrderBy(v => v).Select(v => v.ToString()).ToList(),
                ["DefectDescription"] = all.Select(x => x.DefectDescription ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["QualificationLevel"] = all.Select(x => x.QualificationLevel ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["InspectionStandard"] = all.Select(x => x.InspectionStandard ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["InspectionGrade"] = all.Select(x => x.InspectionGrade ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["InstrumentModel"] = all.Select(x => x.InstrumentModel ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["NdtMethod"] = all.Select(x => x.NdtMethod ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["StandardSampleSize"] = all.Select(x => x.StandardSampleSize ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["StandardSampleDefect"] = all.Select(x => x.StandardSampleDefect ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["ProbeType"] = all.Select(x => x.ProbeType ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["Couplant"] = all.Select(x => x.Couplant ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["CalibrationFrequency"] = all.Select(x => x.CalibrationFrequency ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["DetectionFrequency"] = all.Select(x => x.DetectionFrequency ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["DetectionSensitivity"] = all.Select(x => x.DetectionSensitivity ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["DetectionPhase"] = all.Select(x => x.DetectionPhase ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["DetectionSpeed"] = all.Select(x => x.DetectionSpeed ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["InspectionDate"] = all.Select(x => x.InspectionDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList(),
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var query = new QueryParams { PageIndex = 1, PageSize = int.MaxValue };
        var result = await GetAllAsync(query);
        var selected = result.Items.Where(i => ids.Contains(i.Id)).ToList();
        return NdtInspectionReportPrintHelper.GenerateBatchPdf(selected, columns);
    }

    public async Task<byte[]> PrintSelectedAsync(int[] ids)
    {
        var items = await _context.NdtInspectionReports
            .AsNoTracking()
            .Where(r => ids.Contains(r.Id))
            .OrderBy(r => r.InspectionDate)
            .ThenBy(r => r.Id)
            .Select(MapToDtoExpr())
            .ToListAsync();

        if (items.Count == 0)
            throw new BusinessException("未找到选中的无损检验报告数据");

        return NdtInspectionReportPrintHelper.GenerateReportPdf(items);
    }

    /// <summary>
    /// 待建无损检验报告的检验记录：检验记录中 SectionName ∈ {EddyCurrent, Ultrasonic}，
    /// 且按「检验记录成品检验唯一性」同口径（生产批号 + 检验项目 + 检验日期 + 检验员 + 定尺长度）
    /// 松关联尚未存在无损检验报告。
    /// 顺带带出工单/批次/子标准速览衍生字段、资格等级默认 Ⅰ、标样尺寸 = 制造规格 + "*3000mm"。
    /// </summary>
    public async Task<List<PendingNdtInspectionRecordDto>> GetPendingInspectionRecordsAsync()
    {
        var records = await _context.QualityInspectionRecords
            .AsNoTracking()
            .Where(r => AllowedTypes.Contains(r.SectionName))
            .Select(r => new
            {
                r.Id,
                r.ProductionBatchId,
                r.ProductionBatchNo,
                r.SectionName,
                r.InspectionDate,
                r.Inspector,
                r.ManufacturingSpec,
                r.ProductStatus,
                r.PlantGrade,
                r.IsFixedLength,
                r.FixedLength,
                r.Quantity,
                r.QualifiedQuantity,
                r.DefectTotalQuantity,
                r.DefectDescription,
            })
            .ToListAsync();
        if (records.Count == 0) return new List<PendingNdtInspectionRecordDto>();

        // 生产批次信息（批号/工单号/炉号/工厂牌号/产品标准兜底）
        var batchIds = records.Select(r => r.ProductionBatchId).Distinct().ToList();
        var batches = await _context.ProductionBatches
            .AsNoTracking()
            .Where(b => batchIds.Contains(b.Id))
            .Select(b => new
            {
                b.Id,
                b.ProductionBatchNo,
                b.WorkOrderNo,
                b.SourceHeatNo,
                b.PlantGrade,
                b.StandardCode,
            })
            .ToListAsync();
        var batchMap = batches
            .GroupBy(b => b.Id)
            .ToDictionary(g => g.Key, g => g.First());

        // 工单信息（产品标准优先 + 标准牌号）
        var workOrderNos = batches
            .Select(b => b.WorkOrderNo)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var workOrderMap = new Dictionary<string, (string? StandardCode, string? StandardGrade)>(
            StringComparer.OrdinalIgnoreCase);
        if (workOrderNos.Count > 0)
        {
            var workOrders = await _context.WorkOrders
                .AsNoTracking()
                .Where(w => workOrderNos.Contains(w.WorkOrderNo))
                .Select(w => new { w.WorkOrderNo, w.StandardCode, w.StandardGrade })
                .ToListAsync();
            foreach (var w in workOrders)
                workOrderMap[w.WorkOrderNo] = (w.StandardCode, w.StandardGrade);
        }

        // 子标准速览（按标准号去空归一匹配，与质量证明书 FindQuickView 同口径）
        var quickViews = await _context.SubStandardQuickViews
            .AsNoTracking()
            .Select(q => new { q.StandardNo, q.EddyCurrent, q.UltrasonicTest })
            .ToListAsync();
        var quickViewMap = new Dictionary<string, (string? EddyCurrent, string? UltrasonicTest)>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var q in quickViews)
        {
            var key = NormalizeStandardNo(q.StandardNo);
            if (key.Length > 0 && !quickViewMap.ContainsKey(key))
                quickViewMap[key] = (q.EddyCurrent, q.UltrasonicTest);
        }

        var pending = new List<(PendingNdtInspectionRecordDto Dto, string BatchNo)>();
        foreach (var r in records)
        {
            batchMap.TryGetValue(r.ProductionBatchId, out var b);
            var batchNo = !string.IsNullOrWhiteSpace(r.ProductionBatchNo)
                ? r.ProductionBatchNo!.Trim()
                : (b?.ProductionBatchNo ?? string.Empty);
            var workOrderNo = b?.WorkOrderNo;

            (string? StandardCode, string? StandardGrade) workOrder = default;
            if (!string.IsNullOrWhiteSpace(workOrderNo))
                workOrderMap.TryGetValue(workOrderNo!, out workOrder);

            var productStandard = !string.IsNullOrWhiteSpace(workOrder.StandardCode)
                ? workOrder.StandardCode
                : b?.StandardCode;

            string? inspectionStandard = null;
            string? inspectionGrade = null;
            if (!string.IsNullOrWhiteSpace(productStandard)
                && quickViewMap.TryGetValue(NormalizeStandardNo(productStandard!), out var qv))
            {
                var isEddy = string.Equals(r.SectionName, nameof(SectionKeys.EddyCurrent), StringComparison.OrdinalIgnoreCase);
                var rawStandard = isEddy ? qv.EddyCurrent : qv.UltrasonicTest;
                (inspectionStandard, inspectionGrade) = SplitInspectionStandard(rawStandard);
            }

            var spec = r.ManufacturingSpec?.Trim();
            var dto = new PendingNdtInspectionRecordDto
            {
                RecordId = r.Id,
                ProductionBatchNo = batchNo,
                InspectionDate = r.InspectionDate,
                InspectionType = NormalizeInspectionType(r.SectionName),
                Inspector = r.Inspector,
                ManufacturingSpec = r.ManufacturingSpec,
                ProductStatus = ProductStatuses.ToKey(r.ProductStatus),
                IsFixedLength = r.IsFixedLength,
                FixedLength = r.FixedLength,
                Quantity = r.Quantity,
                QualifiedQuantity = r.QualifiedQuantity,
                DefectTotalQuantity = r.DefectTotalQuantity,
                DefectDescription = r.DefectDescription,
                WorkOrderNo = workOrderNo,
                FurnaceNo = b?.SourceHeatNo,
                PlantGrade = !string.IsNullOrWhiteSpace(r.PlantGrade) ? r.PlantGrade : b?.PlantGrade,
                StandardGrade = workOrder.StandardGrade,
                ProductStandard = string.IsNullOrWhiteSpace(productStandard) ? null : productStandard,
                QualificationLevel = "Ⅰ",
                InspectionStandard = inspectionStandard,
                InspectionGrade = inspectionGrade,
                StandardSampleSize = string.IsNullOrWhiteSpace(spec) ? null : $"{spec}*3000mm",
            };
            pending.Add((dto, batchNo));
        }

        // 排除「生产批号 + 检验项目 + 检验日期 + 检验员 + 定尺长度」与检验记录成品检验唯一性同口径已有报告的记录
        var pendingBatchNos = pending
            .Select(p => p.BatchNo)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var existingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (pendingBatchNos.Count > 0)
        {
            var reports = await _context.NdtInspectionReports
                .AsNoTracking()
                .Where(x => pendingBatchNos.Contains(x.ProductionBatchNo))
                .Select(x => new
                {
                    x.ProductionBatchNo,
                    x.InspectionType,
                    x.InspectionDate,
                    x.Inspector,
                    x.IsFixedLength,
                    x.FixedLength
                })
                .ToListAsync();
            foreach (var x in reports)
                existingKeys.Add(BuildReportMatchKey(x.ProductionBatchNo, x.InspectionType, x.InspectionDate,
                    x.Inspector, x.IsFixedLength, x.FixedLength));
        }

        return pending
            .Where(p => !existingKeys.Contains(BuildReportMatchKey(p.BatchNo, p.Dto.InspectionType, p.Dto.InspectionDate,
                p.Dto.Inspector, p.Dto.IsFixedLength, p.Dto.FixedLength)))
            .Select(p => p.Dto)
            .OrderByDescending(x => x.InspectionDate)
            .ThenByDescending(x => x.RecordId)
            .ToList();
    }

    /// <summary>
    /// 报告松关联匹配键（与检验记录成品检验唯一性同口径）：
    /// 生产批号 + 检验项目 + 检验日期（yyyy-MM-dd）+ 检验员 + 定尺长度。
    /// 定尺长度仅在「定尺 = 是」时参与，按 <see cref="NormalizeFixedLength"/> 归一（去 "mm"、去尾零）后比较；
    /// 非定尺一律为空（忽略定尺长度）。
    /// </summary>
    private static string BuildReportMatchKey(string? batchNo, string? inspectionType, DateTime inspectionDate,
        string? inspector, bool isFixedLength, string? fixedLength)
        => string.Join("|",
            batchNo?.Trim() ?? string.Empty,
            inspectionType?.Trim() ?? string.Empty,
            inspectionDate.ToString("yyyy-MM-dd"),
            inspector?.Trim() ?? string.Empty,
            isFixedLength ? NormalizeFixedLength(fixedLength) ?? string.Empty : string.Empty);

    /// <summary>
    /// 定尺长度归一（与 QualityInspectionRecordService.NormalizeFixedLength 同口径）：
    /// 容忍存量 "6000mm"，统一为纯数值字符串（去尾零，"6000.0" → "6000"）；无法解析返回 null。
    /// </summary>
    private static string? NormalizeFixedLength(string? fixedLength)
    {
        if (string.IsNullOrWhiteSpace(fixedLength)) return null;
        var s = fixedLength.Trim();
        if (s.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
            s = s[..^2].Trim();
        return decimal.TryParse(s, out var value) ? value.ToString("G29") : null;
    }

    /// <summary>标准号归一：去掉所有空白（真库存在 GB/T14976 与 GB/T 14976 写法差异）。</summary>
    private static string NormalizeStandardNo(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : new string(value.Where(c => !char.IsWhiteSpace(c)).ToArray());

    /// <summary>
    /// 子标准速览值拆「检验标准 + 检验等级」：按最后一个 "-" 拆分（左=检验标准，右=检验等级）。
    /// 空值或 "-" 占位 → 均为空；无 "-" → 整串作检验标准、等级为空。
    /// </summary>
    private static (string? Standard, string? Grade) SplitInspectionStandard(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return (null, null);
        var v = value.Trim();
        if (v == "-") return (null, null);
        var idx = v.LastIndexOf('-');
        if (idx < 0) return (v, null);
        var standard = v[..idx].Trim();
        var grade = v[(idx + 1)..].Trim();
        return (string.IsNullOrEmpty(standard) ? null : standard,
                string.IsNullOrEmpty(grade) ? null : grade);
    }

    /// <summary>
    /// 新建时留空字段按生产批号默认带出：
    /// 炉号 ← ProductionBatch.SourceHeatNo、关联工单号 ← ProductionBatch.WorkOrderNo、
    /// 工厂牌号 ← ProductionBatch.PlantGrade、产品标准 ← ProductionBatch.StandardCode、
    /// 标准牌号 ← WorkOrder.StandardGrade（按有效工单号，请求值优先）。
    /// 仅填充空值，手工填写值优先；内存字典用 OrdinalIgnoreCase 比较。
    /// </summary>
    private async Task ApplyDefaultsFromBatchAsync(List<CreateNdtInspectionReportRequest> requests)
    {
        var pending = requests.Where(r =>
            string.IsNullOrWhiteSpace(r.FurnaceNo) || string.IsNullOrWhiteSpace(r.WorkOrderNo) ||
            string.IsNullOrWhiteSpace(r.PlantGrade) || string.IsNullOrWhiteSpace(r.StandardGrade) ||
            string.IsNullOrWhiteSpace(r.ProductStandard)).ToList();
        if (pending.Count == 0) return;

        var batchNos = pending
            .Select(r => r.ProductionBatchNo)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var batchMap = new Dictionary<string, (string? SourceHeatNo, string? WorkOrderNo, string? PlantGrade, string? StandardCode)>(
            StringComparer.OrdinalIgnoreCase);
        if (batchNos.Count > 0)
        {
            var batches = await _context.ProductionBatches
                .AsNoTracking()
                .Where(b => batchNos.Contains(b.ProductionBatchNo))
                .Select(b => new { b.ProductionBatchNo, b.SourceHeatNo, b.WorkOrderNo, b.PlantGrade, b.StandardCode })
                .ToListAsync();
            foreach (var b in batches)
                batchMap[b.ProductionBatchNo] = (b.SourceHeatNo, b.WorkOrderNo, b.PlantGrade, b.StandardCode);
        }

        // 先生成批号默认值，再用「请求值优先」的有效工单号查标准牌号
        foreach (var r in pending)
        {
            if (string.IsNullOrWhiteSpace(r.ProductionBatchNo)) continue;
            if (!batchMap.TryGetValue(r.ProductionBatchNo, out var b)) continue;
            if (string.IsNullOrWhiteSpace(r.FurnaceNo)) r.FurnaceNo = b.SourceHeatNo;
            if (string.IsNullOrWhiteSpace(r.WorkOrderNo)) r.WorkOrderNo = b.WorkOrderNo;
            if (string.IsNullOrWhiteSpace(r.PlantGrade)) r.PlantGrade = b.PlantGrade;
            if (string.IsNullOrWhiteSpace(r.ProductStandard)) r.ProductStandard = b.StandardCode;
        }

        var workOrderNos = pending
            .Where(r => string.IsNullOrWhiteSpace(r.StandardGrade) && !string.IsNullOrWhiteSpace(r.WorkOrderNo))
            .Select(r => r.WorkOrderNo!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (workOrderNos.Count > 0)
        {
            var workOrders = await _context.WorkOrders
                .AsNoTracking()
                .Where(w => workOrderNos.Contains(w.WorkOrderNo))
                .Select(w => new { w.WorkOrderNo, w.StandardGrade })
                .ToListAsync();
            var gradeMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in workOrders)
                gradeMap[w.WorkOrderNo] = w.StandardGrade;

            foreach (var r in pending)
            {
                if (string.IsNullOrWhiteSpace(r.StandardGrade) && !string.IsNullOrWhiteSpace(r.WorkOrderNo)
                    && gradeMap.TryGetValue(r.WorkOrderNo, out var grade))
                    r.StandardGrade = grade;
            }
        }
    }

    /// <summary>
    /// 校验并归一检验项目：仅允许 EddyCurrent（涡流）/ Ultrasonic（超声波），大小写不敏感、输出枚举名。
    /// </summary>
    private static string NormalizeInspectionType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new BusinessException("检验项目不能为空");

        var matched = AllowedTypes.FirstOrDefault(t => string.Equals(t, value, StringComparison.OrdinalIgnoreCase))
            ?? throw new BusinessException($"检验项目「{value}」无效，仅支持涡流({nameof(SectionKeys.EddyCurrent)})或超声波({nameof(SectionKeys.Ultrasonic)})");

        return matched;
    }

    /// <summary>
    /// 校验并归一产类：空返回 null；否则必须是 <see cref="ProductStatuses"/> 的英文 Key（亦接受中文反查），输出英文 Key。
    /// </summary>
    private static string? NormalizeProductStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return ProductStatuses.ToKey(value)
            ?? throw new BusinessException($"产类「{value}」无效，仅支持荒管/在制/成品");
    }

    private static NdtInspectionReportDto MapToDto(NdtInspectionReport e) => new()
    {
        Id = e.Id,
        ProductionBatchNo = e.ProductionBatchNo,
        InspectionDate = e.InspectionDate,
        Inspector = e.Inspector,
        InspectionType = e.InspectionType,
        FurnaceNo = e.FurnaceNo,
        WorkOrderNo = e.WorkOrderNo,
        PlantGrade = e.PlantGrade,
        StandardGrade = e.StandardGrade,
        ProductStandard = e.ProductStandard,
        ManufacturingSpec = e.ManufacturingSpec,
        ProductStatus = e.ProductStatus,
        IsFixedLength = e.IsFixedLength,
        FixedLength = e.FixedLength,
        Quantity = e.Quantity,
        QualifiedQuantity = e.QualifiedQuantity,
        DefectTotalQuantity = e.DefectTotalQuantity,
        DefectDescription = e.DefectDescription,
        QualificationLevel = e.QualificationLevel,
        InspectionStandard = e.InspectionStandard,
        InspectionGrade = e.InspectionGrade,
        InstrumentModel = e.InstrumentModel,
        NdtMethod = e.NdtMethod,
        StandardSampleSize = e.StandardSampleSize,
        StandardSampleDefect = e.StandardSampleDefect,
        ProbeType = e.ProbeType,
        Couplant = e.Couplant,
        CalibrationFrequency = e.CalibrationFrequency,
        DetectionFrequency = e.DetectionFrequency,
        DetectionSensitivity = e.DetectionSensitivity,
        DetectionPhase = e.DetectionPhase,
        DetectionSpeed = e.DetectionSpeed,
        CreatedTime = e.CreatedTime,
        UpdatedTime = e.UpdatedTime,
    };

    private static Expression<Func<NdtInspectionReport, NdtInspectionReportDto>> MapToDtoExpr() => e => new NdtInspectionReportDto
    {
        Id = e.Id,
        ProductionBatchNo = e.ProductionBatchNo,
        InspectionDate = e.InspectionDate,
        Inspector = e.Inspector,
        InspectionType = e.InspectionType,
        FurnaceNo = e.FurnaceNo,
        WorkOrderNo = e.WorkOrderNo,
        PlantGrade = e.PlantGrade,
        StandardGrade = e.StandardGrade,
        ProductStandard = e.ProductStandard,
        ManufacturingSpec = e.ManufacturingSpec,
        ProductStatus = e.ProductStatus,
        IsFixedLength = e.IsFixedLength,
        FixedLength = e.FixedLength,
        Quantity = e.Quantity,
        QualifiedQuantity = e.QualifiedQuantity,
        DefectTotalQuantity = e.DefectTotalQuantity,
        DefectDescription = e.DefectDescription,
        QualificationLevel = e.QualificationLevel,
        InspectionStandard = e.InspectionStandard,
        InspectionGrade = e.InspectionGrade,
        InstrumentModel = e.InstrumentModel,
        NdtMethod = e.NdtMethod,
        StandardSampleSize = e.StandardSampleSize,
        StandardSampleDefect = e.StandardSampleDefect,
        ProbeType = e.ProbeType,
        Couplant = e.Couplant,
        CalibrationFrequency = e.CalibrationFrequency,
        DetectionFrequency = e.DetectionFrequency,
        DetectionSensitivity = e.DetectionSensitivity,
        DetectionPhase = e.DetectionPhase,
        DetectionSpeed = e.DetectionSpeed,
        CreatedTime = e.CreatedTime,
        UpdatedTime = e.UpdatedTime,
    };

    private static NdtInspectionReport MapToEntity(CreateNdtInspectionReportRequest r) => new()
    {
        ProductionBatchNo = r.ProductionBatchNo,
        InspectionDate = r.InspectionDate,
        Inspector = r.Inspector,
        InspectionType = r.InspectionType,
        FurnaceNo = r.FurnaceNo,
        WorkOrderNo = r.WorkOrderNo,
        PlantGrade = r.PlantGrade,
        StandardGrade = r.StandardGrade,
        ProductStandard = r.ProductStandard,
        ManufacturingSpec = r.ManufacturingSpec,
        ProductStatus = r.ProductStatus,
        IsFixedLength = r.IsFixedLength,
        FixedLength = r.FixedLength,
        Quantity = r.Quantity,
        QualifiedQuantity = r.QualifiedQuantity,
        DefectTotalQuantity = r.DefectTotalQuantity,
        DefectDescription = r.DefectDescription,
        QualificationLevel = r.QualificationLevel,
        InspectionStandard = r.InspectionStandard,
        InspectionGrade = r.InspectionGrade,
        InstrumentModel = r.InstrumentModel,
        NdtMethod = r.NdtMethod,
        StandardSampleSize = r.StandardSampleSize,
        StandardSampleDefect = r.StandardSampleDefect,
        ProbeType = r.ProbeType,
        Couplant = r.Couplant,
        CalibrationFrequency = r.CalibrationFrequency,
        DetectionFrequency = r.DetectionFrequency,
        DetectionSensitivity = r.DetectionSensitivity,
        DetectionPhase = r.DetectionPhase,
        DetectionSpeed = r.DetectionSpeed,
    };
}
