using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Quality;
using MES.Data.Entities.StandardRegister;
using MES.Services.Helpers;
using Microsoft.Extensions.Caching.Memory;

namespace MES.Services.Quality;

/// <summary>
/// 来料炉号登记服务实现
/// </summary>
public class FurnaceRegistrationService : IFurnaceRegistrationService
{
    private readonly AppDbContext _context;
    private readonly IMemoryCache _cache;
    private readonly IQualityTestAttachmentService _attachments;

    public FurnaceRegistrationService(
        AppDbContext context,
        IMemoryCache cache,
        IQualityTestAttachmentService attachments)
    {
        _context = context;
        _cache = cache;
        _attachments = attachments;
    }

    public async Task<FurnaceRegistrationDto?> GetByIdAsync(int id)
    {
        var r = await _context.FurnaceRegistrations
            .AsNoTracking()
            .Where(x => x.Id == id)
            .FirstOrDefaultAsync();

        if (r == null) return null;

        return new FurnaceRegistrationDto
        {
            Id = r.Id,
            IncomingDate = r.IncomingDate,
            RawMaterialUnit = r.RawMaterialUnit,
            RawMaterialType = r.RawMaterialType,
            RegisteredGrade = r.RegisteredGrade,
            RelatedPlantGrade = r.RelatedPlantGrade,
            FurnaceNumber = r.FurnaceNumber,
            Specification = r.Specification,
            Quantity = r.Quantity,
            Weight = r.Weight,
            Carbon = r.Carbon,
            Silicon = r.Silicon,
            Manganese = r.Manganese,
            Phosphorus = r.Phosphorus,
            Sulfur = r.Sulfur,
            Nickel = r.Nickel,
            Chromium = r.Chromium,
            Molybdenum = r.Molybdenum,
            Copper = r.Copper,
            Nitrogen = r.Nitrogen,
            Niobium = r.Niobium,
            Titanium = r.Titanium,
            Iron = r.Iron,
            Aluminum = r.Aluminum,
            Tungsten = r.Tungsten,
            Vanadium = r.Vanadium,
            PREN = r.PREN,
            Remark = r.Remark,
            CreatedTime = r.CreatedTime,
            UpdatedTime = r.UpdatedTime
        };
    }

    public async Task<PagedResult<FurnaceRegistrationDto>> GetAllAsync(QueryParams query)
    {
        var queryable = _context.FurnaceRegistrations
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword;
            queryable = queryable.Where(r =>
                r.FurnaceNumber.Contains(kw) ||
                r.RawMaterialUnit.Contains(kw) ||
                r.RegisteredGrade.Contains(kw) ||
                (r.RelatedPlantGrade != null && r.RelatedPlantGrade.Contains(kw)) ||
                (r.Specification != null && r.Specification.Contains(kw)) ||
                (r.Remark != null && r.Remark.Contains(kw)));
        }

        if (query.IncomingDateFrom.HasValue)
            queryable = queryable.Where(r => r.IncomingDate >= query.IncomingDateFrom.Value);
        if (query.IncomingDateTo.HasValue)
            queryable = queryable.Where(r => r.IncomingDate < query.IncomingDateTo.Value.AddDays(1));

        queryable = queryable.ApplyFilters(query.Filters);
        var totalCount = await queryable.CountAsync();

        queryable = ApplySorting(queryable, query.SortBy ?? "furnacenumber", query.IsDescending);

        var raw = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(r => new
            {
                r.Id, r.IncomingDate, r.RawMaterialUnit, r.RawMaterialType,
                r.RegisteredGrade, r.RelatedPlantGrade, r.FurnaceNumber, r.Specification,
                r.Quantity, r.Weight, r.Carbon, r.Silicon, r.Manganese, r.Phosphorus, r.Sulfur,
                r.Nickel, r.Chromium, r.Molybdenum, r.Copper, r.Nitrogen, r.Niobium, r.Titanium,
                r.Iron, r.Aluminum, r.Tungsten, r.Vanadium, r.PREN, r.Remark, r.CreatedTime, r.UpdatedTime
            })
            .ToListAsync();

        var items = raw.Select(r => new FurnaceRegistrationDto
        {
            Id = r.Id,
            IncomingDate = r.IncomingDate,
            RawMaterialUnit = r.RawMaterialUnit,
            RawMaterialType = r.RawMaterialType,
            RegisteredGrade = r.RegisteredGrade,
            RelatedPlantGrade = r.RelatedPlantGrade,
            FurnaceNumber = r.FurnaceNumber,
            Specification = r.Specification,
            Quantity = r.Quantity,
            Weight = r.Weight,
            Carbon = r.Carbon,
            Silicon = r.Silicon,
            Manganese = r.Manganese,
            Phosphorus = r.Phosphorus,
            Sulfur = r.Sulfur,
            Nickel = r.Nickel,
            Chromium = r.Chromium,
            Molybdenum = r.Molybdenum,
            Copper = r.Copper,
            Nitrogen = r.Nitrogen,
            Niobium = r.Niobium,
            Titanium = r.Titanium,
            Iron = r.Iron,
            Aluminum = r.Aluminum,
            Tungsten = r.Tungsten,
            Vanadium = r.Vanadium,
            PREN = r.PREN,
            Remark = r.Remark,
            CreatedTime = r.CreatedTime,
            UpdatedTime = r.UpdatedTime
        }).ToList();

        return new PagedResult<FurnaceRegistrationDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<List<FurnaceRegistrationDto>> BatchCreateAsync(List<CreateFurnaceRegistrationRequest> requests)
    {
        if (requests.Count == 0)
            return new List<FurnaceRegistrationDto>();

        var plantGradeMap = await LoadPlantGradeMapAsync();

        var entities = requests.Select(r =>
        {
            var gradeKey = (r.RegisteredGrade ?? string.Empty).Trim();
            return new FurnaceRegistration
            {
                IncomingDate = r.IncomingDate,
                RawMaterialUnit = r.RawMaterialUnit,
                RawMaterialType = r.RawMaterialType,
                RegisteredGrade = r.RegisteredGrade!,
                RelatedPlantGrade = plantGradeMap.TryGetValue(gradeKey, out var plantGrade) ? plantGrade : null,
                FurnaceNumber = r.FurnaceNumber,
                Specification = r.Specification,
                Quantity = r.Quantity,
                Weight = r.Weight,
                Carbon = r.Carbon,
                Silicon = r.Silicon,
                Manganese = r.Manganese,
                Phosphorus = r.Phosphorus,
                Sulfur = r.Sulfur,
                Nickel = r.Nickel,
                Chromium = r.Chromium,
                Molybdenum = r.Molybdenum,
                Copper = r.Copper,
                Nitrogen = r.Nitrogen,
                Niobium = r.Niobium,
                Titanium = r.Titanium,
                Iron = r.Iron,
                Aluminum = r.Aluminum,
                Tungsten = r.Tungsten,
                Vanadium = r.Vanadium,
                PREN = CalculatePREN(r.Chromium, r.Molybdenum, r.Nitrogen),
                Remark = r.Remark
            };
        }).ToList();

        _context.FurnaceRegistrations.AddRange(entities);
        await _context.SaveChangesAsync();

        return entities.Select(e => new FurnaceRegistrationDto
        {
            Id = e.Id,
            IncomingDate = e.IncomingDate,
            RawMaterialUnit = e.RawMaterialUnit,
            RawMaterialType = e.RawMaterialType,
            RegisteredGrade = e.RegisteredGrade,
            RelatedPlantGrade = e.RelatedPlantGrade,
            FurnaceNumber = e.FurnaceNumber,
            Specification = e.Specification,
            Quantity = e.Quantity,
            Weight = e.Weight,
            Carbon = e.Carbon,
            Silicon = e.Silicon,
            Manganese = e.Manganese,
            Phosphorus = e.Phosphorus,
            Sulfur = e.Sulfur,
            Nickel = e.Nickel,
            Chromium = e.Chromium,
            Molybdenum = e.Molybdenum,
            Copper = e.Copper,
            Nitrogen = e.Nitrogen,
            Niobium = e.Niobium,
            Titanium = e.Titanium,
            Iron = e.Iron,
            Aluminum = e.Aluminum,
            Tungsten = e.Tungsten,
            Vanadium = e.Vanadium,
            PREN = e.PREN,
            Remark = e.Remark,
            CreatedTime = e.CreatedTime,
            UpdatedTime = e.UpdatedTime
        }).ToList();
    }

    public async Task<FurnaceRegistrationDto> UpdateAsync(int id, UpdateFurnaceRegistrationRequest request)
    {
        var entity = await _context.FurnaceRegistrations.FindAsync(id)
            ?? throw new BusinessException($"来料炉号登记记录不存在(Id={id})");

        entity.IncomingDate = request.IncomingDate;
        entity.RawMaterialUnit = request.RawMaterialUnit;
        entity.RawMaterialType = request.RawMaterialType;
        entity.RegisteredGrade = request.RegisteredGrade;
        entity.RelatedPlantGrade = await LookupPlantGradeAsync(entity.RegisteredGrade);
        entity.FurnaceNumber = request.FurnaceNumber;
        entity.Specification = request.Specification ?? entity.Specification;
        entity.Quantity = request.Quantity ?? entity.Quantity;
        entity.Weight = request.Weight ?? entity.Weight;
        entity.Carbon = request.Carbon ?? entity.Carbon;
        entity.Silicon = request.Silicon ?? entity.Silicon;
        entity.Manganese = request.Manganese ?? entity.Manganese;
        entity.Phosphorus = request.Phosphorus ?? entity.Phosphorus;
        entity.Sulfur = request.Sulfur ?? entity.Sulfur;
        entity.Nickel = request.Nickel ?? entity.Nickel;
        entity.Chromium = request.Chromium ?? entity.Chromium;
        entity.Molybdenum = request.Molybdenum ?? entity.Molybdenum;
        entity.Copper = request.Copper ?? entity.Copper;
        entity.Nitrogen = request.Nitrogen ?? entity.Nitrogen;
        entity.Niobium = request.Niobium ?? entity.Niobium;
        entity.Titanium = request.Titanium ?? entity.Titanium;
        entity.Iron = request.Iron ?? entity.Iron;
        entity.Aluminum = request.Aluminum ?? entity.Aluminum;
        entity.Tungsten = request.Tungsten ?? entity.Tungsten;
        entity.Vanadium = request.Vanadium ?? entity.Vanadium;
        // PREN 腐蚀当量自动计算：Cr + 3.3*Mo + 16*N（Cr 为空则为空）
        entity.PREN = CalculatePREN(entity.Chromium, entity.Molybdenum, entity.Nitrogen);
        entity.Remark = request.Remark ?? entity.Remark;

        await _context.SaveChangesAsync();

        return new FurnaceRegistrationDto
        {
            Id = entity.Id,
            IncomingDate = entity.IncomingDate,
            RawMaterialUnit = entity.RawMaterialUnit,
            RawMaterialType = entity.RawMaterialType,
            RegisteredGrade = entity.RegisteredGrade,
            RelatedPlantGrade = entity.RelatedPlantGrade,
            FurnaceNumber = entity.FurnaceNumber,
            Specification = entity.Specification,
            Quantity = entity.Quantity,
            Weight = entity.Weight,
            Carbon = entity.Carbon,
            Silicon = entity.Silicon,
            Manganese = entity.Manganese,
            Phosphorus = entity.Phosphorus,
            Sulfur = entity.Sulfur,
            Nickel = entity.Nickel,
            Chromium = entity.Chromium,
            Molybdenum = entity.Molybdenum,
            Copper = entity.Copper,
            Nitrogen = entity.Nitrogen,
            Niobium = entity.Niobium,
            Titanium = entity.Titanium,
            Iron = entity.Iron,
            Aluminum = entity.Aluminum,
            Tungsten = entity.Tungsten,
            Vanadium = entity.Vanadium,
            PREN = entity.PREN,
            Remark = entity.Remark,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime
        };
    }

    public async Task DeleteAsync(int id)
    {
        var entity = await _context.FurnaceRegistrations.FindAsync(id)
            ?? throw new BusinessException($"来料炉号登记记录不存在(Id={id})");

        _context.FurnaceRegistrations.Remove(entity);
        await _context.SaveChangesAsync();
        await _attachments.DeleteAllForRecordAsync(QualityTestType.FurnaceRegistration, id);
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        return await _cache.GetOrCreateAsync(CacheKeys.FurnaceRegistrationFilterContexts, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDefaults.MemoryCacheExpiry;

            var all = await _context.FurnaceRegistrations
                .AsNoTracking()
                .Select(r => new
                {
                    r.RawMaterialUnit,
                    r.RawMaterialType,
                    r.RegisteredGrade,
                    r.RelatedPlantGrade,
                    r.FurnaceNumber,
                    r.Specification,
                    r.IncomingDate,
                    r.Remark,
                    r.Quantity,
                    r.Weight,
                    r.Carbon,
                    r.Silicon,
                    r.Manganese,
                    r.Phosphorus,
                    r.Sulfur,
                    r.Nickel,
                    r.Chromium,
                    r.Molybdenum,
                    r.Copper,
                    r.Nitrogen,
                    r.Niobium,
                    r.Titanium,
                    r.Iron,
                    r.Aluminum,
                    r.Tungsten,
                    r.Vanadium,
                    r.PREN
                })
                .ToListAsync();

            static List<string> Num(IEnumerable<decimal?> values) => values
                .Where(v => v.HasValue)
                .Select(v => v!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Distinct()
                .OrderBy(v => decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture))
                .ToList();

            return new Dictionary<string, List<string>>
            {
                ["RawMaterialUnit"] = all.Select(x => x.RawMaterialUnit).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList(),
                ["RawMaterialType"] = all.Select(x => x.RawMaterialType.ToString()).Distinct().OrderBy(v => v).ToList(),
                ["RegisteredGrade"] = all.Select(x => x.RegisteredGrade).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList(),
                ["RelatedPlantGrade"] = all.Select(x => x.RelatedPlantGrade ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["FurnaceNumber"] = all.Select(x => x.FurnaceNumber).Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v).ToList(),
                ["Specification"] = all.Select(x => x.Specification ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["IncomingDate"] = all.Select(x => x.IncomingDate.ToString("yyyy-MM-dd")).Distinct().OrderBy(v => v).ToList(),
                ["Remark"] = all.Select(x => x.Remark ?? "").Where(v => v != "").Distinct().OrderBy(v => v).ToList(),
                ["Quantity"] = all.Where(x => x.Quantity.HasValue).Select(x => x.Quantity!.Value).Distinct().OrderBy(v => v).Select(v => v.ToString()).ToList(),
                ["Weight"] = Num(all.Select(x => x.Weight)),
                ["Carbon"] = Num(all.Select(x => x.Carbon)),
                ["Silicon"] = Num(all.Select(x => x.Silicon)),
                ["Manganese"] = Num(all.Select(x => x.Manganese)),
                ["Phosphorus"] = Num(all.Select(x => x.Phosphorus)),
                ["Sulfur"] = Num(all.Select(x => x.Sulfur)),
                ["Nickel"] = Num(all.Select(x => x.Nickel)),
                ["Chromium"] = Num(all.Select(x => x.Chromium)),
                ["Molybdenum"] = Num(all.Select(x => x.Molybdenum)),
                ["Copper"] = Num(all.Select(x => x.Copper)),
                ["Nitrogen"] = Num(all.Select(x => x.Nitrogen)),
                ["Niobium"] = Num(all.Select(x => x.Niobium)),
                ["Titanium"] = Num(all.Select(x => x.Titanium)),
                ["Iron"] = Num(all.Select(x => x.Iron)),
                ["Aluminum"] = Num(all.Select(x => x.Aluminum)),
                ["Tungsten"] = Num(all.Select(x => x.Tungsten)),
                ["Vanadium"] = Num(all.Select(x => x.Vanadium)),
                ["PREN"] = Num(all.Select(x => x.PREN))
            };

        }) ?? new Dictionary<string, List<string>>();
    }

    public async Task<string?> LookupPlantGradeAsync(string registeredGrade)
    {
        var key = registeredGrade?.Trim();
        if (string.IsNullOrEmpty(key))
            return null;

        // 忽略首尾空格与大小写（Trim/ToUpper 由 EF 翻译为 LTRIM/RTRIM + UPPER）
        var upperKey = key.ToUpper();
        var mapping = await _context.StandardGradeMappings
            .AsNoTracking()
            .Where(m => m.StandardGrade.Trim().ToUpper() == upperKey)
            .OrderBy(m => m.Id)
            .Select(m => m.PlantGrade)
            .FirstOrDefaultAsync();

        return mapping;
    }

    public async Task<FurnaceRegistrationDto?> LookupByFurnaceNumberAsync(string furnaceNumber)
    {
        if (string.IsNullOrWhiteSpace(furnaceNumber))
            return null;

        var number = furnaceNumber.Trim();
        var entity = await _context.FurnaceRegistrations
            .AsNoTracking()
            .Where(r => r.FurnaceNumber == number)
            .OrderByDescending(r => r.IncomingDate)
            .ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync();

        if (entity == null) return null;

        return new FurnaceRegistrationDto
        {
            Id = entity.Id,
            IncomingDate = entity.IncomingDate,
            RawMaterialUnit = entity.RawMaterialUnit,
            RawMaterialType = entity.RawMaterialType,
            RegisteredGrade = entity.RegisteredGrade,
            RelatedPlantGrade = entity.RelatedPlantGrade,
            FurnaceNumber = entity.FurnaceNumber,
            Specification = entity.Specification,
            Quantity = entity.Quantity,
            Weight = entity.Weight,
            Carbon = entity.Carbon,
            Silicon = entity.Silicon,
            Manganese = entity.Manganese,
            Phosphorus = entity.Phosphorus,
            Sulfur = entity.Sulfur,
            Nickel = entity.Nickel,
            Chromium = entity.Chromium,
            Molybdenum = entity.Molybdenum,
            Copper = entity.Copper,
            Nitrogen = entity.Nitrogen,
            Niobium = entity.Niobium,
            Titanium = entity.Titanium,
            Iron = entity.Iron,
            Aluminum = entity.Aluminum,
            Tungsten = entity.Tungsten,
            Vanadium = entity.Vanadium,
            PREN = entity.PREN,
            Remark = entity.Remark,
            CreatedTime = entity.CreatedTime,
            UpdatedTime = entity.UpdatedTime
        };
    }

    public async Task<List<FurnaceCompositionCheckResult>> CheckCompositionAsync(List<FurnaceCompositionCheckRow> rows)
    {
        var results = new List<FurnaceCompositionCheckResult>();
        if (rows == null || rows.Count == 0) return results;

        var all = await _context.GradeChemicalCompositions.AsNoTracking().ToListAsync();
        var byGrade = new Dictionary<string, List<GradeChemicalComposition>>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in all)
        {
            var key = (g.StandardGrade ?? string.Empty).Trim();
            if (key.Length == 0) continue;
            if (!byGrade.TryGetValue(key, out var list))
            {
                list = new List<GradeChemicalComposition>();
                byGrade[key] = list;
            }
            list.Add(g);
        }

        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var result = new FurnaceCompositionCheckResult { RowIndex = row.RowIndex > 0 ? row.RowIndex : i + 1 };
            var gradeKey = (row.RegisteredGrade ?? string.Empty).Trim();
            if (gradeKey.Length == 0)
            {
                results.Add(result);
                continue;
            }

            if (!byGrade.TryGetValue(gradeKey, out var categories) || categories.Count == 0)
            {
                result.Messages.Add($"登记牌号「{gradeKey}」不是标准牌号（标准牌号化学成分中未找到），未校验化学成分及PREN腐蚀当量，请确认！");
                results.Add(result);
                continue;
            }

            var matched = new List<string>();
            var unmatched = new List<(string Label, List<string> Elements)>();
            foreach (var c in categories)
            {
                var label = string.IsNullOrWhiteSpace(c.StandardGradeCategory) ? "（无类别）" : c.StandardGradeCategory!.Trim();
                var mismatches = GetMismatchedElements(c, row);
                if (mismatches.Count == 0) matched.Add(label);
                else unmatched.Add((label, mismatches));
            }

            if (matched.Count == 0)
            {
                if (unmatched.Count == 1)
                    result.Messages.Add($"不符合{unmatched[0].Label}（{string.Join("、", unmatched[0].Elements)}），请确认");
                else
                    result.Messages.Add($"不符合任何类目（{string.Join("；", unmatched.Select(u => $"{u.Label}：{string.Join("、", u.Elements)}"))}），请确认");
            }
            else if (unmatched.Count > 0)
            {
                result.Messages.Add($"符合{string.Join("、", matched)}，不符合{string.Join("；", unmatched.Select(u => $"{u.Label}（{string.Join("、", u.Elements)}）"))}，请确认");
            }

            // PREN 腐蚀当量要求检查
            var pren = CalculatePREN(row.Chromium, row.Molybdenum, row.Nitrogen);
            if (pren.HasValue)
            {
                var thresholds = categories
                    .Select(c => GradeCompositionParser.ParseLowerBoundRequirement(c.PREN))
                    .Where(v => v.HasValue)
                    .Select(v => v!.Value)
                    .Distinct()
                    .OrderBy(v => v)
                    .ToList();
                var cr = (row.Chromium ?? 0m).ToString("G29");
                var mo = (row.Molybdenum ?? 0m).ToString("G29");
                var n = (row.Nitrogen ?? 0m).ToString("G29");
                foreach (var t in thresholds)
                {
                    if (pren.Value < t)
                        result.Messages.Add($"PREN腐蚀当量({pren.Value:G29}) 小于标准牌号要求(≥{t:G29})（Cr={cr}、Mo={mo}、N={n}），请确认");
                }
            }

            results.Add(result);
        }

        return results;
    }

    /// <summary>
    /// 返回该标准类目下不符合的元素明细（元素符号 实测 标准原文[=公式计算值]），空列表=符合
    /// </summary>
    private static List<string> GetMismatchedElements(GradeChemicalComposition c, FurnaceCompositionCheckRow r)
    {
        var carbon = r.Carbon;
        var nitrogen = r.Nitrogen;
        var mismatches = new List<string>();

        void Check(string symbol, string? standardRaw, decimal? actual)
        {
            if (GradeCompositionParser.CheckValue(standardRaw, actual, carbon, nitrogen)
                == GradeCompositionParser.CheckOutcome.NotMatched)
            {
                var text = GradeCompositionParser.FormatStandardText(standardRaw, carbon, nitrogen);
                mismatches.Add($"{symbol} 实测 {actual!.Value:G29}，标准 {text}");
            }
        }

        Check("C", c.Carbon, r.Carbon);
        Check("Si", c.Silicon, r.Silicon);
        Check("Mn", c.Manganese, r.Manganese);
        Check("P", c.Phosphorus, r.Phosphorus);
        Check("S", c.Sulfur, r.Sulfur);
        Check("Ni", c.Nickel, r.Nickel);
        Check("Cr", c.Chromium, r.Chromium);
        Check("Mo", c.Molybdenum, r.Molybdenum);
        Check("Cu", c.Copper, r.Copper);
        Check("N", c.Nitrogen, r.Nitrogen);
        Check("Nb", c.Niobium, r.Niobium);
        Check("Ti", c.Titanium, r.Titanium);
        Check("Fe", c.Iron, r.Iron);
        Check("Al", c.Aluminum, r.Aluminum);
        Check("W", c.Tungsten, r.Tungsten);
        Check("V", c.Vanadium, r.Vanadium);

        return mismatches;
    }

    private async Task<Dictionary<string, string>> LoadPlantGradeMapAsync()
    {
        var mappings = await _context.StandardGradeMappings
            .AsNoTracking()
            .OrderBy(m => m.Id)
            .ToListAsync();

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mappings)
        {
            var key = (m.StandardGrade ?? string.Empty).Trim();
            if (key.Length == 0 || string.IsNullOrWhiteSpace(m.PlantGrade)) continue;
            map.TryAdd(key, m.PlantGrade!);
        }
        return map;
    }

    /// <summary>
    /// 计算 PREN 腐蚀当量：PREN = Cr + 3.3*Mo + 16*N
    /// </summary>
    private static decimal? CalculatePREN(decimal? chromium, decimal? molybdenum, decimal? nitrogen)
    {
        if (!chromium.HasValue)
            return null;
        return chromium.Value + 3.3m * (molybdenum ?? 0m) + 16m * (nitrogen ?? 0m);
    }

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var query = new QueryParams { PageIndex = 1, PageSize = int.MaxValue };
        var result = await GetAllAsync(query);
        var selected = result.Items.Where(i => ids.Contains(i.Id)).ToList();
        return FurnaceRegistrationPrintHelper.GenerateBatchPdf(selected, columns);
    }

    private static IQueryable<FurnaceRegistration> ApplySorting(IQueryable<FurnaceRegistration> queryable, string sortBy, bool isDescending)
    {
        return queryable.ApplySort(sortBy, isDescending);
    }
}
