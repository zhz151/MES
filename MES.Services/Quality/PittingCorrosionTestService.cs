using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Quality;
using MES.Services.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.Quality;

public class PittingCorrosionTestService : IPittingCorrosionTestService
{
    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;
    private readonly IQualityTestAttachmentService _attachments;

    public PittingCorrosionTestService(AppDbContext context, IMemoryCache cache, IQualityTestAttachmentService attachments)
    {
        _context = context;
        _cache = cache;
        _attachments = attachments;
    }

    public async Task<PittingCorrosionTestDto?> GetByIdAsync(int id)
    {
        return await _context.PittingCorrosionTests
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(MapToDto())
            .FirstOrDefaultAsync();
    }

    public async Task<PagedResult<PittingCorrosionTestDto>> GetAllAsync(QueryParams query)
    {
        var queryable = _context.PittingCorrosionTests
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(r =>
                r.Inspector.Contains(kw) ||
                r.ProductionBatchNo.Contains(kw) ||
                r.Grade.Contains(kw) ||
                r.Specification.Contains(kw) ||
                (r.InspectionStandard != null && r.InspectionStandard.Contains(kw)) ||
                (r.PolishingGrade != null && r.PolishingGrade.Contains(kw)) ||
                (r.CorrosionSolution != null && r.CorrosionSolution.Contains(kw)) ||
                (r.Judgment != null && r.Judgment.Contains(kw)));
        }

        if (query.InspectionDateFrom.HasValue)
            queryable = queryable.Where(r => r.InspectionDate >= query.InspectionDateFrom.Value);
        if (query.InspectionDateTo.HasValue)
            queryable = queryable.Where(r => r.InspectionDate < query.InspectionDateTo.Value.AddDays(1));

        queryable = queryable.ApplyFilters(query.Filters);
        var totalCount = await queryable.CountAsync();
        queryable = ApplySorting(queryable, query.SortBy ?? "inspectiondate", query.IsDescending);

        var items = await queryable
            .Skip(query.Skip).Take(query.PageSize)
            .Select(MapToDto()).ToListAsync();

        return new PagedResult<PittingCorrosionTestDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<PittingCorrosionTestDto> CreateAsync(CreatePittingCorrosionTestRequest request)
    {
        var entity = MapToEntity(request);
        _context.PittingCorrosionTests.Add(entity);
        await _context.SaveChangesAsync();
        return MapToDto(entity);
    }

    public async Task<PittingCorrosionTestDto> UpdateAsync(int id, UpdatePittingCorrosionTestRequest request)
    {
        var entity = await _context.PittingCorrosionTests.FindAsync(id)
            ?? throw new BusinessException("点腐蚀检验记录不存在");

        entity.InspectionDate = request.InspectionDate;
        entity.Inspector = request.Inspector ?? entity.Inspector;
        entity.ProductionBatchNo = request.ProductionBatchNo ?? entity.ProductionBatchNo;
        entity.Grade = request.Grade ?? entity.Grade;
        entity.Specification = request.Specification ?? entity.Specification;
        entity.SampleNo = request.SampleNo ?? entity.SampleNo;
        entity.SampleSize = request.SampleSize ?? entity.SampleSize;
        entity.InspectionStandard = request.InspectionStandard ?? entity.InspectionStandard;
        entity.PolishingGrade = request.PolishingGrade ?? entity.PolishingGrade;
        entity.RawWeight = request.RawWeight ?? entity.RawWeight;
        entity.CorrosionSolution = request.CorrosionSolution ?? entity.CorrosionSolution;
        entity.CorrosionTemperature = request.CorrosionTemperature ?? entity.CorrosionTemperature;
        entity.CorrosionTime = request.CorrosionTime ?? entity.CorrosionTime;
        entity.FinalWeight = request.FinalWeight ?? entity.FinalWeight;
        entity.CorrosionRate = request.CorrosionRate ?? entity.CorrosionRate;
        entity.MaxPitDepth = request.MaxPitDepth ?? entity.MaxPitDepth;
        entity.Judgment = request.Judgment ?? entity.Judgment;

        await _context.SaveChangesAsync();
        return MapToDto(entity);
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.PittingCorrosionTests.FindAsync(id)
            ?? throw new BusinessException("点腐蚀检验记录不存在");
        _context.PittingCorrosionTests.Remove(entity);
        await _context.SaveChangesAsync();
        await _attachments.DeleteAllForRecordAsync(QualityTestType.PittingCorrosionTest, id);
    }

    public async Task<List<PittingCorrosionTestDto>> BatchCreateAsync(List<CreatePittingCorrosionTestRequest> requests)
    {
        if (requests.Count == 0) return new List<PittingCorrosionTestDto>();
        var entities = requests.Select(MapToEntity).ToList();
        _context.PittingCorrosionTests.AddRange(entities);
        await _context.SaveChangesAsync();
        return entities.Select(e => MapToDto(e)).ToList();
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.PittingCorrosionTestFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var all = await _context.PittingCorrosionTests
                .AsNoTracking()
                .Select(r => new { r.Inspector, r.ProductionBatchNo, r.Grade, r.Specification, r.InspectionStandard, r.Judgment, r.SampleSize, r.PolishingGrade, r.CorrosionSolution, r.CorrosionTemperature, r.CorrosionTime, r.InspectionDate })
                .ToListAsync();

            return new Dictionary<string, List<string>>
            {
                ["Inspector"] = all.Select(x => x.Inspector ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["ProductionBatchNo"] = all.Select(x => x.ProductionBatchNo ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["Grade"] = all.Select(x => x.Grade ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["Specification"] = all.Select(x => x.Specification ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["InspectionStandard"] = all.Select(x => x.InspectionStandard ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["Judgment"] = all.Select(x => x.Judgment ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["SampleSize"] = all.Select(x => x.SampleSize ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["PolishingGrade"] = all.Select(x => x.PolishingGrade ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["CorrosionSolution"] = all.Select(x => x.CorrosionSolution ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["CorrosionTemperature"] = all.Select(x => x.CorrosionTemperature ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["CorrosionTime"] = all.Select(x => x.CorrosionTime ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["InspectionDate"] = all.Select(x => x.InspectionDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList()
            };
        }) ?? new Dictionary<string, List<string>>();
    }

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var query = new QueryParams { PageIndex = 1, PageSize = int.MaxValue };
        var result = await GetAllAsync(query);
        var selected = result.Items.Where(i => ids.Contains(i.Id)).ToList();
        return PittingCorrosionTestPrintHelper.GenerateBatchPdf(selected, columns);
    }

    private static IQueryable<PittingCorrosionTest> ApplySorting(IQueryable<PittingCorrosionTest> queryable, string sortBy, bool isDescending)
        => queryable.ApplySort(sortBy, isDescending);

    private static PittingCorrosionTestDto MapToDto(PittingCorrosionTest e) => new()
    {
        Id = e.Id,
        InspectionDate = e.InspectionDate,
        Inspector = e.Inspector,
        ProductionBatchNo = e.ProductionBatchNo,
        Grade = e.Grade,
        Specification = e.Specification,
        SampleNo = e.SampleNo,
        SampleSize = e.SampleSize,
        InspectionStandard = e.InspectionStandard,
        PolishingGrade = e.PolishingGrade,
        RawWeight = e.RawWeight,
        CorrosionSolution = e.CorrosionSolution,
        CorrosionTemperature = e.CorrosionTemperature,
        CorrosionTime = e.CorrosionTime,
        FinalWeight = e.FinalWeight,
        CorrosionRate = e.CorrosionRate,
        MaxPitDepth = e.MaxPitDepth,
        Judgment = e.Judgment,
        CreatedTime = e.CreatedTime,
        UpdatedTime = e.UpdatedTime
    };

    private static System.Linq.Expressions.Expression<Func<PittingCorrosionTest, PittingCorrosionTestDto>> MapToDto() => e => new PittingCorrosionTestDto
    {
        Id = e.Id,
        InspectionDate = e.InspectionDate,
        Inspector = e.Inspector,
        ProductionBatchNo = e.ProductionBatchNo,
        Grade = e.Grade,
        Specification = e.Specification,
        SampleNo = e.SampleNo,
        SampleSize = e.SampleSize,
        InspectionStandard = e.InspectionStandard,
        PolishingGrade = e.PolishingGrade,
        RawWeight = e.RawWeight,
        CorrosionSolution = e.CorrosionSolution,
        CorrosionTemperature = e.CorrosionTemperature,
        CorrosionTime = e.CorrosionTime,
        FinalWeight = e.FinalWeight,
        CorrosionRate = e.CorrosionRate,
        MaxPitDepth = e.MaxPitDepth,
        Judgment = e.Judgment,
        CreatedTime = e.CreatedTime,
        UpdatedTime = e.UpdatedTime
    };

    private static PittingCorrosionTest MapToEntity(CreatePittingCorrosionTestRequest r) => new()
    {
        InspectionDate = r.InspectionDate,
        Inspector = r.Inspector,
        ProductionBatchNo = r.ProductionBatchNo,
        Grade = r.Grade,
        Specification = r.Specification,
        SampleNo = r.SampleNo,
        SampleSize = r.SampleSize,
        InspectionStandard = r.InspectionStandard,
        PolishingGrade = r.PolishingGrade,
        RawWeight = r.RawWeight,
        CorrosionSolution = r.CorrosionSolution,
        CorrosionTemperature = r.CorrosionTemperature,
        CorrosionTime = r.CorrosionTime,
        FinalWeight = r.FinalWeight,
        CorrosionRate = r.CorrosionRate,
        MaxPitDepth = r.MaxPitDepth,
        Judgment = r.Judgment
    };
}
