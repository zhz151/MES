using Microsoft.EntityFrameworkCore;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.StandardRegister;
using MES.Services.Helpers;

namespace MES.Services.StandardRegister;

using StdReg = MES.Data.Entities.StandardRegister.StandardRegister;

public class StandardRegisterService : IStandardRegisterService
{
    private readonly AppDbContext _context;

    public StandardRegisterService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<PagedResult<StandardRegisterDto>> GetPagedAsync(QueryParams query)
    {
        var q = _context.StandardRegisters.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var kw = query.Keyword.Trim();
            q = q.Where(e =>
                e.StandardNo.Contains(kw) ||
                e.StandardName.Contains(kw) ||
                (e.RefSpecification != null && e.RefSpecification.Contains(kw)) ||
                (e.StandardLevel != null && e.StandardLevel.Contains(kw)) ||
                (e.ManufactureMethod != null && e.ManufactureMethod.Contains(kw)) ||
                (e.SteelType != null && e.SteelType.Contains(kw)) ||
                (e.Remark != null && e.Remark.Contains(kw)));
        }

        q = q.ApplyFilters(query.Filters);
        q = q.ApplySort(query.SortBy, query.IsDescending);

        var totalCount = await q.CountAsync();
        var items = await q
            .Skip((query.PageIndex - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(e => new StandardRegisterDto
            {
                Id = e.Id,
                StandardNo = e.StandardNo,
                StandardName = e.StandardName,
                RefSpecification = e.RefSpecification,
                StandardLevel = e.StandardLevel,
                ManufactureMethod = e.ManufactureMethod,
                SteelType = e.SteelType,
                Remark = e.Remark
            })
            .ToListAsync();

        return new PagedResult<StandardRegisterDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<StandardRegisterDto?> GetByIdAsync(int id)
    {
        return await _context.StandardRegisters.AsNoTracking()
            .Where(e => e.Id == id)
            .Select(e => new StandardRegisterDto
            {
                Id = e.Id,
                StandardNo = e.StandardNo,
                StandardName = e.StandardName,
                RefSpecification = e.RefSpecification,
                StandardLevel = e.StandardLevel,
                ManufactureMethod = e.ManufactureMethod,
                SteelType = e.SteelType,
                Remark = e.Remark
            })
            .FirstOrDefaultAsync();
    }

    public async Task<int> SaveAsync(StandardRegisterDto dto)
    {
        if (dto.Id > 0)
        {
            var entity = await _context.StandardRegisters.FindAsync(dto.Id);
            if (entity == null) return 0;

            entity.StandardNo = dto.StandardNo;
            entity.StandardName = dto.StandardName;
            entity.RefSpecification = dto.RefSpecification;
            entity.StandardLevel = dto.StandardLevel;
            entity.ManufactureMethod = dto.ManufactureMethod;
            entity.SteelType = dto.SteelType;
            entity.Remark = dto.Remark;

            await _context.SaveChangesAsync();
            return entity.Id;
        }
        else
        {
            var entity = new StdReg
            {
                StandardNo = dto.StandardNo,
                StandardName = dto.StandardName,
                RefSpecification = dto.RefSpecification,
                StandardLevel = dto.StandardLevel,
                ManufactureMethod = dto.ManufactureMethod,
                SteelType = dto.SteelType,
                Remark = dto.Remark
            };
            _context.StandardRegisters.Add(entity);
            await _context.SaveChangesAsync();
            return entity.Id;
        }
    }

    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _context.StandardRegisters.FindAsync(id);
        if (entity == null) return false;

        _context.StandardRegisters.Remove(entity);
        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<List<StandardRegisterDto>> GetAllAsync()
    {
        return await _context.StandardRegisters.AsNoTracking()
            .OrderBy(e => e.StandardNo)
            .Select(e => new StandardRegisterDto
            {
                Id = e.Id,
                StandardNo = e.StandardNo,
                StandardName = e.StandardName,
                RefSpecification = e.RefSpecification,
                StandardLevel = e.StandardLevel,
                ManufactureMethod = e.ManufactureMethod,
                SteelType = e.SteelType,
                Remark = e.Remark
            })
            .ToListAsync();
    }

    /// <summary>
    /// 根据标准号解析标准名称（含容错匹配），用于质保书新建页面前端自动填充
    /// </summary>
    public async Task<string?> ResolveNameAsync(string standardNo)
    {
        if (string.IsNullOrWhiteSpace(standardNo)) return null;

        var std = await _context.StandardRegisters
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.StandardNo == standardNo);
        if (std != null) return std.StandardName;

        // 容错1：去掉年份后缀
        var withoutYear = System.Text.RegularExpressions.Regex.Replace(standardNo, @"-\d{4}$", "");
        if (withoutYear != standardNo)
        {
            std = await _context.StandardRegisters
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.StandardNo == withoutYear);
            if (std != null) return std.StandardName;
        }

        // 容错2：去空白（原始输入去空白 — 键值与输入仅空格不同时）
        var origNoSpace = standardNo.Replace(" ", "").Replace("\t", "");
        std = await _context.StandardRegisters
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.StandardNo!.Replace(" ", "").Replace("\t", "") == origNoSpace);
        if (std != null) return std.StandardName;

        // 容错3：去年份再去空白（键无年份但输入有年份且含空格时）
        var noSpace = withoutYear.Replace(" ", "").Replace("\t", "");
        if (noSpace != withoutYear && noSpace != origNoSpace)
        {
            std = await _context.StandardRegisters
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.StandardNo!.Replace(" ", "").Replace("\t", "") == noSpace);
            if (std != null) return std.StandardName;
        }
        return null;
    }

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var all = await GetAllAsync();
        var selected = all.Where(i => ids.Contains(i.Id)).ToList();
        return StandardRegisterPrintHelper.GenerateBatchPdf(selected, columns);
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        var dict = new Dictionary<string, List<string>>();

        var standardNos = await _context.StandardRegisters.AsNoTracking()
            .Where(e => e.StandardNo != null)
            .Select(e => e.StandardNo)
            .Distinct().ToListAsync();
        if (standardNos.Any()) dict["StandardNo"] = standardNos;

        var standardNames = await _context.StandardRegisters.AsNoTracking()
            .Where(e => e.StandardName != null)
            .Select(e => e.StandardName)
            .Distinct().ToListAsync();
        if (standardNames.Any()) dict["StandardName"] = standardNames;

        var refSpecs = await _context.StandardRegisters.AsNoTracking()
            .Where(e => e.RefSpecification != null)
            .Select(e => e.RefSpecification!)
            .Distinct().ToListAsync();
        if (refSpecs.Any()) dict["RefSpecification"] = refSpecs;

        var levels = await _context.StandardRegisters.AsNoTracking()
            .Where(e => e.StandardLevel != null)
            .Select(e => e.StandardLevel!)
            .Distinct().ToListAsync();
        if (levels.Any()) dict["StandardLevel"] = levels;

        var methods = await _context.StandardRegisters.AsNoTracking()
            .Where(e => e.ManufactureMethod != null)
            .Select(e => e.ManufactureMethod!)
            .Distinct().ToListAsync();
        if (methods.Any()) dict["ManufactureMethod"] = methods;

        var steelTypes = await _context.StandardRegisters.AsNoTracking()
            .Where(e => e.SteelType != null)
            .Select(e => e.SteelType!)
            .Distinct().ToListAsync();
        if (steelTypes.Any()) dict["SteelType"] = steelTypes;

        return dict;
    }

    // ========== 子项目 ==========

    public async Task<List<StandardRegisterItemDto>> GetItemsAsync(int standardRegisterId)
    {
        return await _context.StandardRegisterItems.AsNoTracking()
            .Where(e => e.StandardRegisterId == standardRegisterId)
            .OrderBy(e => e.SeqNo)
            .Select(e => new StandardRegisterItemDto
            {
                Id = e.Id,
                StandardRegisterId = e.StandardRegisterId,
                SeqNo = e.SeqNo,
                InspectionCategory = e.InspectionCategory,
                InspectionItem = e.InspectionItem,
                IsMandatory = e.IsMandatory,
                SamplingRequirement = e.SamplingRequirement,
                ApplicableRange = e.ApplicableRange,
                RefStandard = e.RefStandard,
                DetailRequirement = e.DetailRequirement
            })
            .ToListAsync();
    }

    public async Task<int> SaveItemAsync(StandardRegisterItemDto dto)
    {
        if (dto.Id > 0)
        {
            var entity = await _context.StandardRegisterItems.FindAsync(dto.Id);
            if (entity == null) return 0;

            entity.SeqNo = dto.SeqNo;
            entity.InspectionCategory = dto.InspectionCategory;
            entity.InspectionItem = dto.InspectionItem;
            entity.IsMandatory = dto.IsMandatory;
            entity.SamplingRequirement = dto.SamplingRequirement;
            entity.ApplicableRange = dto.ApplicableRange;
            entity.RefStandard = dto.RefStandard;
            entity.DetailRequirement = dto.DetailRequirement;

            await _context.SaveChangesAsync();
            return entity.Id;
        }
        else
        {
            var entity = new StandardRegisterItem
            {
                StandardRegisterId = dto.StandardRegisterId,
                SeqNo = dto.SeqNo,
                InspectionCategory = dto.InspectionCategory,
                InspectionItem = dto.InspectionItem,
                IsMandatory = dto.IsMandatory,
                SamplingRequirement = dto.SamplingRequirement,
                ApplicableRange = dto.ApplicableRange,
                RefStandard = dto.RefStandard,
                DetailRequirement = dto.DetailRequirement
            };
            _context.StandardRegisterItems.Add(entity);
            await _context.SaveChangesAsync();
            return entity.Id;
        }
    }

    public async Task<bool> DeleteItemAsync(int id)
    {
        var entity = await _context.StandardRegisterItems.FindAsync(id);
        if (entity == null) return false;

        _context.StandardRegisterItems.Remove(entity);
        await _context.SaveChangesAsync();
        return true;
    }
}
