using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MES.Core.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Core.Interfaces.Quality;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Quality;
using MES.Services.Helpers;
using MES.Services.Printing;

namespace MES.Services.Quality;

/// <summary>
/// 无损检验报告（涡流/超声波）服务（2026-11-01）。
/// <para>
/// 与「检验记录」两笔账：检验记录记流水，本表记 14 项技术参数；
/// 按生产批号 + 检验类型 + 检验日期松关联（不建外键，与理化检测 9 类记录同范式）。
/// </para>
/// </summary>
public class NdtInspectionReportService : INdtInspectionReportService
{
    private readonly AppDbContext _context;
    private readonly ILogger<NdtInspectionReportService> _logger;
    private readonly IMemoryCache _cache;

    /// <summary>允许的无损检测类型（<see cref="InspectionItem"/> 枚举名）</summary>
    private static readonly string[] AllowedTypes =
    {
        nameof(SectionKeys.EddyCurrent),
        nameof(SectionKeys.Ultrasonic),
    };

    public NdtInspectionReportService(AppDbContext context, ILogger<NdtInspectionReportService> logger, IMemoryCache cache)
    {
        _context = context;
        _logger = logger;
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
                (r.DetectionSpeed != null && r.DetectionSpeed.Contains(kw)) ||
                (r.Judgment != null && r.Judgment.Contains(kw)) ||
                (r.Remark != null && r.Remark.Contains(kw)));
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

        var entity = new NdtInspectionReport
        {
            ProductionBatchNo = request.ProductionBatchNo,
            InspectionDate = request.InspectionDate,
            Inspector = request.Inspector,
            Shift = request.Shift,
            InspectionType = request.InspectionType,
            QualificationLevel = request.QualificationLevel,
            InspectionStandard = request.InspectionStandard,
            InspectionGrade = request.InspectionGrade,
            InstrumentModel = request.InstrumentModel,
            NdtMethod = request.NdtMethod,
            StandardSampleSize = request.StandardSampleSize,
            StandardSampleDefect = request.StandardSampleDefect,
            ProbeType = request.ProbeType,
            Couplant = request.Couplant,
            CalibrationFrequency = request.CalibrationFrequency,
            DetectionFrequency = request.DetectionFrequency,
            DetectionSensitivity = request.DetectionSensitivity,
            DetectionPhase = request.DetectionPhase,
            DetectionSpeed = request.DetectionSpeed,
            Judgment = request.Judgment,
            Remark = request.Remark,
        };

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

        entity.InspectionDate = request.InspectionDate;
        entity.ProductionBatchNo = request.ProductionBatchNo ?? entity.ProductionBatchNo;
        entity.Inspector = request.Inspector ?? entity.Inspector;
        entity.Shift = request.Shift ?? entity.Shift;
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
        entity.Judgment = request.Judgment ?? entity.Judgment;
        entity.Remark = request.Remark ?? entity.Remark;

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
            r.InspectionType = NormalizeInspectionType(r.InspectionType);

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
                    r.Judgment,
                    r.InspectionDate,
                })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["Inspector"] = all.Select(x => x.Inspector ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["ProductionBatchNo"] = all.Select(x => x.ProductionBatchNo ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["InspectionType"] = all.Select(x => x.InspectionType ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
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
                ["Judgment"] = all.Select(x => x.Judgment ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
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

    /// <summary>
    /// 校验并归一检验类型：仅允许 EddyCurrent（涡流）/ Ultrasonic（超声波），大小写不敏感、输出枚举名。
    /// </summary>
    private static string NormalizeInspectionType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new BusinessException("检验类型不能为空");

        var matched = AllowedTypes.FirstOrDefault(t => string.Equals(t, value, StringComparison.OrdinalIgnoreCase))
            ?? throw new BusinessException($"检验类型「{value}」无效，仅支持涡流({nameof(SectionKeys.EddyCurrent)})或超声波({nameof(SectionKeys.Ultrasonic)})");

        return matched;
    }

    private static NdtInspectionReportDto MapToDto(NdtInspectionReport e) => new()
    {
        Id = e.Id,
        ProductionBatchNo = e.ProductionBatchNo,
        InspectionDate = e.InspectionDate,
        Inspector = e.Inspector,
        Shift = e.Shift,
        InspectionType = e.InspectionType,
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
        Judgment = e.Judgment,
        Remark = e.Remark,
        CreatedTime = e.CreatedTime,
        UpdatedTime = e.UpdatedTime,
    };

    private static Expression<Func<NdtInspectionReport, NdtInspectionReportDto>> MapToDtoExpr() => e => new NdtInspectionReportDto
    {
        Id = e.Id,
        ProductionBatchNo = e.ProductionBatchNo,
        InspectionDate = e.InspectionDate,
        Inspector = e.Inspector,
        Shift = e.Shift,
        InspectionType = e.InspectionType,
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
        Judgment = e.Judgment,
        Remark = e.Remark,
        CreatedTime = e.CreatedTime,
        UpdatedTime = e.UpdatedTime,
    };

    private static NdtInspectionReport MapToEntity(CreateNdtInspectionReportRequest r) => new()
    {
        ProductionBatchNo = r.ProductionBatchNo,
        InspectionDate = r.InspectionDate,
        Inspector = r.Inspector,
        Shift = r.Shift,
        InspectionType = r.InspectionType,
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
        Judgment = r.Judgment,
        Remark = r.Remark,
    };
}
