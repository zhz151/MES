// 文件路径: MES.Services/GradeMappingService.cs
using Microsoft.EntityFrameworkCore;
using MES.Core.DTOs.Auth;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Infrastructure;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.StandardRegister;
using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.DataExchange;
using MES.Core.Interfaces.Equipment;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Interfaces.Materials;
using MES.Core.Interfaces.Order;
using MES.Core.Interfaces.StandardRegister;
using MES.Core.Interfaces.Quality;
using MES.Core.Interfaces.Warehouse;
using MES.Core.Interfaces.WorkOrder;
using MES.Core.Models;
using MES.Core.Exceptions;
using MES.Core.Helpers;
using MES.Data;
using MES.Data.Entities;
using MES.Data.Entities.WorkOrder;
using MES.Data.Entities.Warehouse;
using MES.Data.Entities.Quality;
using MES.Data.Entities.Order;
using MES.Data.Entities.Materials;
using MES.Data.Entities.Equipment;
using MES.Data.Entities.Batch;
using MES.Data.Entities.Auth;
using MES.Data.Entities.StandardRegister;
using MES.Services.Helpers;
using MES.Services.Printing;

namespace MES.Services.StandardRegister;

/// <summary>
/// Grade mapping service implementation
/// </summary>
public class GradeMappingService : IGradeMappingService
{
    private readonly AppDbContext _context;

    public GradeMappingService(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// 分页查询牌号对照（支持关键字搜索）
    /// </summary>
    public async Task<PagedResult<StandardGradeMappingDto>> GetPagedAsync(QueryParams query)
    {
        var queryable = _context.StandardGradeMappings
            .AsNoTracking()
            .AsQueryable();

        // 关键字模糊搜索（多关键词AND + 状态中文映射）
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var keywords = query.Keyword.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var kw in keywords)
            {
                var keyword = kw;
                bool? parsedSpecial = keyword switch
                {
                    "是" => true,
                    "特殊" => true,
                    "否" => false,
                    "常规" => false,
                    _ => null
                };
                queryable = queryable.Where(g =>
                    g.StandardGrade.Contains(keyword) ||
                    (g.StandardGradeCategory != null && g.StandardGradeCategory.Contains(keyword)) ||
                    g.PlantGrade.Contains(keyword) ||
                    (g.HeatTreatment != null && g.HeatTreatment.Contains(keyword)) ||
                    (parsedSpecial.HasValue && g.SpecialMaterial == parsedSpecial.Value) ||
                    (g.SpecialNote != null && g.SpecialNote.Contains(keyword)) ||
                    g.SteelProperty.Contains(keyword) ||
                    (g.Remark != null && g.Remark.Contains(keyword)));
            }
        }

        // 通用筛选
        queryable = queryable.ApplyFilters(query.Filters);

        // 排序（默认按 StandardGrade 排序）
        var sortBy = string.IsNullOrEmpty(query.SortBy) || query.SortBy.Equals("CreatedTime", StringComparison.OrdinalIgnoreCase)
            ? "StandardGrade"
            : query.SortBy;
        queryable = queryable.ApplySort(sortBy, query.IsDescending);

        var totalCount = await queryable.CountAsync();
        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(g => new StandardGradeMappingDto
            {
                Id = g.Id,
                StandardGrade = g.StandardGrade,
                StandardGradeCategory = g.StandardGradeCategory,
                PlantGrade = g.PlantGrade,
                Density = g.Density,
                HeatTreatment = g.HeatTreatment,
                SuggestedSolutionTemp = g.SuggestedSolutionTemp,
                SpecialMaterial = g.SpecialMaterial,
                SpecialNote = g.SpecialNote,
                SteelProperty = g.SteelProperty,
                Remark = g.Remark
            })
            .ToListAsync();

        return new PagedResult<StandardGradeMappingDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 按工厂牌号取「建议固溶温度」（供批次生产模式「热处理温度」自动填充）
    /// </summary>
    /// <remarks>
    /// 工厂牌号非唯一索引，可能命中多行 —— 取 Id 最小一行；无匹配或建议固溶温度为 NULL 时返回 null。
    /// </remarks>
    public async Task<decimal?> GetSuggestedSolutionTempAsync(string plantGrade)
    {
        if (string.IsNullOrWhiteSpace(plantGrade)) return null;

        var grade = plantGrade.Trim();
        return await _context.StandardGradeMappings
            .AsNoTracking()
            .Where(g => g.PlantGrade == grade)
            .OrderBy(g => g.Id)
            .Select(g => g.SuggestedSolutionTemp)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Get all grade mappings (for dropdown)
    /// </summary>
    public async Task<List<StandardGradeMappingDto>> GetAllAsync()
    {
        var items = await _context.StandardGradeMappings
            .AsNoTracking()
            .OrderBy(g => g.StandardGrade)
            .Select(g => new StandardGradeMappingDto
            {
                Id = g.Id,
                StandardGrade = g.StandardGrade,
                StandardGradeCategory = g.StandardGradeCategory,
                PlantGrade = g.PlantGrade,
                Density = g.Density,
                HeatTreatment = g.HeatTreatment,
                SuggestedSolutionTemp = g.SuggestedSolutionTemp,
                SpecialMaterial = g.SpecialMaterial,
                SpecialNote = g.SpecialNote,
                SteelProperty = g.SteelProperty,
                Remark = g.Remark
            })
            .ToListAsync();

        return items;
    }

    /// <summary>
    /// Get grade mapping details by ID
    /// </summary>
    public async Task<StandardGradeMappingDto> GetByIdAsync(int id)
    {
        var entity = await _context.StandardGradeMappings
            .AsNoTracking()
            .FirstOrDefaultAsync(g => g.Id == id);

        if (entity == null)
        {
            throw new BusinessException("牌号映射不存在");
        }

        return ToDto(entity);
    }

    /// <summary>
    /// Create grade mapping
    /// </summary>
    public async Task<StandardGradeMappingDto> CreateAsync(CreateGradeMappingRequest request)
    {
        // Check standard grade uniqueness (composite: StandardGrade + StandardGradeCategory)
        var exists = await _context.StandardGradeMappings
            .AnyAsync(g => g.StandardGrade == request.StandardGrade && g.StandardGradeCategory == request.StandardGradeCategory);

        if (exists)
        {
            throw new BusinessException($"标准牌号 '{request.StandardGrade}' 已存在");
        }

        var entity = new StandardGradeMapping
        {
            StandardGrade = request.StandardGrade,
            StandardGradeCategory = request.StandardGradeCategory,
            PlantGrade = request.PlantGrade,
            Density = request.Density,
            HeatTreatment = request.HeatTreatment,
            // 派生值：按热处理温度区间自动取中值（新增入口不接收入参，服务端为唯一出口）
            SuggestedSolutionTemp = SolutionTemperatureHelper.GetMidpoint(request.HeatTreatment),
            SpecialMaterial = request.SpecialMaterial,
            SpecialNote = request.SpecialNote,
            SteelProperty = ComputeSteelProperty(request.PlantGrade),
            Remark = request.Remark
        };

        _context.StandardGradeMappings.Add(entity);
        await _context.SaveChangesAsync();

        return ToDto(entity);
    }

    /// <summary>
    /// Update grade mapping
    /// </summary>
    public async Task<StandardGradeMappingDto> UpdateAsync(int id, UpdateGradeMappingRequest request)
    {
        var entity = await _context.StandardGradeMappings
            .FirstOrDefaultAsync(g => g.Id == id);

        if (entity == null)
        {
            throw new BusinessException("牌号映射不存在");
        }

        // Check standard grade uniqueness (composite, exclude self)
        var gradeChanged = !string.IsNullOrEmpty(request.StandardGrade) &&
            (request.StandardGrade != entity.StandardGrade ||
             request.StandardGradeCategory != entity.StandardGradeCategory);
        if (gradeChanged)
        {
            var exists = await _context.StandardGradeMappings
                .AnyAsync(g => g.StandardGrade == request.StandardGrade && g.StandardGradeCategory == request.StandardGradeCategory && g.Id != id);

            if (exists)
            {
                throw new BusinessException($"标准牌号 '{request.StandardGrade}' 已存在");
            }
            entity.StandardGrade = request.StandardGrade;
            entity.StandardGradeCategory = request.StandardGradeCategory;
        }

        if (!string.IsNullOrEmpty(request.PlantGrade))
        {
            entity.PlantGrade = request.PlantGrade;
            entity.SteelProperty = ComputeSteelProperty(request.PlantGrade);
        }

        if (request.Density.HasValue)
        {
            entity.Density = request.Density.Value;
        }

        if (request.HeatTreatment != null)
        {
            // 热处理温度变化 → 建议固溶温度一律按新区间重算（覆盖传入值）；
            // 未变化 → 传入值生效，允许人工改写
            var heatTreatmentChanged = !string.Equals(request.HeatTreatment, entity.HeatTreatment, StringComparison.Ordinal);
            entity.HeatTreatment = request.HeatTreatment;

            if (heatTreatmentChanged)
            {
                entity.SuggestedSolutionTemp = SolutionTemperatureHelper.GetMidpoint(request.HeatTreatment);
            }
            else if (request.SuggestedSolutionTemp.HasValue)
            {
                entity.SuggestedSolutionTemp = request.SuggestedSolutionTemp.Value;
            }
        }
        else if (request.SuggestedSolutionTemp.HasValue)
        {
            entity.SuggestedSolutionTemp = request.SuggestedSolutionTemp.Value;
        }

        if (request.SpecialMaterial.HasValue)
        {
            entity.SpecialMaterial = request.SpecialMaterial.Value;
        }

        if (request.SpecialNote != null)
        {
            entity.SpecialNote = request.SpecialNote;
        }

        if (request.Remark != null)
        {
            entity.Remark = request.Remark;
        }

        await _context.SaveChangesAsync();

        return ToDto(entity);
    }

    /// <summary>
    /// Delete grade mapping (soft delete)
    /// </summary>
    public async Task DeleteAsync(int id)
    {
        var entity = await _context.StandardGradeMappings
            .FirstOrDefaultAsync(g => g.Id == id);

        if (entity == null)
        {
            throw new BusinessException("牌号映射不存在");
        }

        _context.StandardGradeMappings.Remove(entity);
        await _context.SaveChangesAsync();
    }

    // ========== 打印 ==========

    public async Task<byte[]> PrintGradeMappingBatchAsync(int[] ids, List<PrintColumnDef>? columns = null)
    {
        var result = new List<StandardGradeMappingDto>();
        foreach (var id in ids)
        {
            try
            {
                result.Add(await GetByIdAsync(id));
            }
            catch (BusinessException) { /* 跳过不存在的牌号映射 */ }
        }
        // TablePrintHelper 对强类型 DTO 反射取值（FormatValue 自动处理枚举中文/日期/数值 G29），
        // 仅对口径异于通用格式的列配 resolver，避免手写逐 key 白名单（加列漏同步即静默空白）。
        return TablePrintHelper.GeneratePdf("工厂牌号对照列表", result, columns ?? [],
            new Dictionary<string, Func<object?, string>>
            {
                ["Density"] = v => v is decimal d ? d.ToString("F4") : "",
                ["SpecialMaterial"] = v => v is bool b && b ? "特殊" : "常规",
            });
    }

    // ========== 筛选上下文 ==========

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        var query = _context.StandardGradeMappings.AsNoTracking();
        return new Dictionary<string, List<string>>
        {
            ["StandardGrade"] = await query.Select(x => x.StandardGrade).Distinct().OrderBy(x => x).ToListAsync(),
            ["StandardGradeCategory"] = await query.Where(x => x.StandardGradeCategory != null).Select(x => x.StandardGradeCategory!).Distinct().OrderBy(x => x).ToListAsync(),
            ["PlantGrade"] = await query.Select(x => x.PlantGrade).Distinct().OrderBy(x => x).ToListAsync(),
            ["HeatTreatment"] = await query.Where(x => x.HeatTreatment != null).Select(x => x.HeatTreatment!).Distinct().OrderBy(x => x).ToListAsync(),
            ["SteelProperty"] = await query.Select(x => x.SteelProperty).Distinct().OrderBy(x => x).ToListAsync(),
            ["SpecialNote"] = await query.Where(x => x.SpecialNote != null).Select(x => x.SpecialNote!).Distinct().OrderBy(x => x).ToListAsync(),
            ["Remark"] = await query.Where(x => x.Remark != null).Select(x => x.Remark!).Distinct().OrderBy(x => x).ToListAsync(),
        };
    }

    // ========== 钢性计算 ==========

    /// <summary>
    /// 根据工厂牌号首字计算钢性
    /// 首字为"3"或"9"→奥氏体，"2"→双相钢，其他→镍基合金
    /// </summary>
    internal static string ComputeSteelProperty(string plantGrade)
    {
        if (string.IsNullOrEmpty(plantGrade)) return "镍基合金";
        var firstChar = plantGrade.Trim()[0];
        return firstChar switch
        {
            '3' or '9' => "奥氏体",
            '2' => "双相钢",
            _ => "镍基合金"
        };
    }

    private static StandardGradeMappingDto ToDto(StandardGradeMapping entity) => new()
    {
        Id = entity.Id,
        StandardGrade = entity.StandardGrade,
        StandardGradeCategory = entity.StandardGradeCategory,
        PlantGrade = entity.PlantGrade,
        Density = entity.Density,
        HeatTreatment = entity.HeatTreatment,
        SuggestedSolutionTemp = entity.SuggestedSolutionTemp,
        SpecialMaterial = entity.SpecialMaterial,
        SpecialNote = entity.SpecialNote,
        SteelProperty = entity.SteelProperty,
        Remark = entity.Remark
    };
}
