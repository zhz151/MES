using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Helpers;

namespace MES.Services.Configuration;

/// <summary>
/// 区域车间（本厂车间/区域）服务。
/// 存储复用通用字典 DictValueDefinition（DictKey = WorkshopAreaKeys.DictKey）：
/// Value = 内部英文键（新建自动生成 WAxxx）、DisplayName = 名称、Remark = 备注。
/// </summary>
public class WorkshopAreaService : IWorkshopAreaService
{
    private readonly AppDbContext _context;

    public WorkshopAreaService(AppDbContext context) => _context = context;

    public async Task<PagedResult<WorkshopAreaDto>> GetPagedAsync(QueryParams query)
    {
        var queryable = _context.DictValueDefinitions
            .AsNoTracking()
            .Where(d => d.DictKey == WorkshopAreaKeys.DictKey);

        // 关键字模糊搜索：名称 + 备注，多词 AND
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keywords = query.Keyword.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var kw in keywords)
            {
                var keyword = kw;
                queryable = queryable.Where(d =>
                    d.DisplayName.Contains(keyword) ||
                    (d.Remark != null && d.Remark.Contains(keyword)));
            }
        }

        queryable = queryable.ApplyFilters(MapFilters(query.Filters));
        queryable = queryable.ApplySort(MapSortKey(query.SortBy), query.IsDescending);

        var totalCount = await queryable.CountAsync();
        var rows = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(d => new { d.Id, d.DisplayName, d.Remark, d.IsEnabled, d.DisplayOrder })
            .ToListAsync();

        return new PagedResult<WorkshopAreaDto>
        {
            Items = rows.Select(d => new WorkshopAreaDto
            {
                Id = d.Id,
                Name = d.DisplayName,
                Remark = d.Remark,
                IsEnabled = d.IsEnabled,
                DisplayOrder = d.DisplayOrder
            }).ToList(),
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<List<string>> GetOptionsAsync()
    {
        return await _context.DictValueDefinitions
            .AsNoTracking()
            .Where(d => d.DictKey == WorkshopAreaKeys.DictKey && d.IsEnabled)
            .OrderBy(d => d.DisplayOrder)
            .ThenBy(d => d.DisplayName)
            .Select(d => d.DisplayName)
            .Distinct()
            .ToListAsync();
    }

    public async Task<bool> SaveAsync(WorkshopAreaDto dto)
    {
        var name = dto.Name?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(name))
            throw new BusinessException("区域车间不能为空");
        if (name.Length > 50)
            throw new BusinessException("区域车间不能超过 50 个字符");

        var remark = string.IsNullOrWhiteSpace(dto.Remark) ? null : dto.Remark.Trim();
        if (remark != null && remark.Length > 200)
            throw new BusinessException("备注不能超过 200 个字符");

        // 同字典键下名称唯一（SQL Server 排序规则不区分大小写）
        var duplicated = await _context.DictValueDefinitions.AnyAsync(d =>
            d.DictKey == WorkshopAreaKeys.DictKey && d.Id != dto.Id && d.DisplayName == name);
        if (duplicated)
            throw new BusinessException($"区域车间「{name}」已存在");

        if (dto.Id > 0)
        {
            var entity = await _context.DictValueDefinitions
                .FirstOrDefaultAsync(d => d.Id == dto.Id && d.DictKey == WorkshopAreaKeys.DictKey);
            if (entity == null)
                throw new BusinessException("车间/区域不存在");

            // DictKey / Value 为存储锚点，不允许修改
            entity.DisplayName = name;
            entity.Remark = remark;
            entity.IsEnabled = dto.IsEnabled;
        }
        else
        {
            var maxOrder = await _context.DictValueDefinitions
                .Where(d => d.DictKey == WorkshopAreaKeys.DictKey)
                .Select(d => (int?)d.DisplayOrder)
                .MaxAsync() ?? 0;

            _context.DictValueDefinitions.Add(new DictValueDefinition
            {
                DictKey = WorkshopAreaKeys.DictKey,
                Value = await GenerateValueAsync(),
                DisplayName = name,
                Remark = remark,
                IsEnabled = dto.IsEnabled,
                DisplayOrder = maxOrder + 1
            });
        }

        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _context.DictValueDefinitions
            .FirstOrDefaultAsync(d => d.Id == id && d.DictKey == WorkshopAreaKeys.DictKey);
        if (entity == null)
            throw new BusinessException("车间/区域不存在");

        _context.DictValueDefinitions.Remove(entity);
        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        var rows = await _context.DictValueDefinitions
            .AsNoTracking()
            .Where(d => d.DictKey == WorkshopAreaKeys.DictKey)
            .Select(d => new { d.DisplayName, d.Remark })
            .ToListAsync();

        return new Dictionary<string, List<string>>
        {
            ["Name"] = rows.Select(r => r.DisplayName).Distinct(StringComparer.Ordinal).OrderBy(v => v).ToList(),
            ["Remark"] = rows.Select(r => r.Remark)
                .Where(v => !string.IsNullOrEmpty(v))
                .Select(v => v!)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(v => v)
                .ToList(),
            ["IsEnabled"] = new List<string> { "True", "False" }
        };
    }

    // ========== 打印 ==========

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null)
    {
        if (ids.Length == 0)
            throw new BusinessException("请先选择要打印的区域车间");

        var entities = await _context.DictValueDefinitions
            .AsNoTracking()
            .Where(d => d.DictKey == WorkshopAreaKeys.DictKey && ids.Contains(d.Id))
            .OrderBy(d => d.DisplayOrder).ThenBy(d => d.DisplayName)
            .ToListAsync();

        if (entities.Count == 0)
            throw new BusinessException("未找到选中的数据");

        var rows = entities.Select(d => new Dictionary<string, object>
        {
            ["Name"] = d.DisplayName ?? "",
            ["Remark"] = d.Remark ?? "",
            ["IsEnabled"] = d.IsEnabled ? "启用" : "停用"
        }).ToList();

        // 护栏：前端请求打印列必须已在打印投影中注册，缺列即抛提示，防漏列静默空白
        if (rows.Count > 0 && columns is { Count: > 0 })
        {
            var available = rows[0].Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = columns.Where(c => !available.Contains(c.Key)).Select(c => c.Key).ToList();
            if (missing.Count > 0)
                throw new BusinessException($"打印列 {string.Join("/", missing)} 未在服务端打印投影中注册，请同步补 key，否则打印该列将空白");
        }

        return TablePrintHelper.GeneratePdf("区域车间列表", rows, columns ?? []);
    }

    /// <summary>生成内部英文键：WA001、WA002 …</summary>
    private async Task<string> GenerateValueAsync()
    {
        var values = await _context.DictValueDefinitions
            .Where(d => d.DictKey == WorkshopAreaKeys.DictKey)
            .Select(d => d.Value)
            .ToListAsync();

        var max = 0;
        foreach (var value in values)
        {
            if (value != null
                && value.StartsWith("WA", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(value[2..], out var n)
                && n > max)
                max = n;
        }

        return $"WA{max + 1:D3}";
    }

    /// <summary>DTO 字段名 → 实体属性名（Name ↔ DisplayName）</summary>
    private static List<FilterDescriptor>? MapFilters(List<FilterDescriptor>? filters)
    {
        if (filters == null || filters.Count == 0)
            return filters;

        return filters.Select(f => new FilterDescriptor
        {
            Field = string.Equals(f.Field, "Name", StringComparison.OrdinalIgnoreCase)
                ? nameof(DictValueDefinition.DisplayName)
                : f.Field,
            Operator = f.Operator,
            Value = f.Value,
            Values = f.Values,
            From = f.From,
            To = f.To,
            IncludeNull = f.IncludeNull
        }).ToList();
    }

    /// <summary>DTO 排序键 → 实体属性名（默认按显示顺序）</summary>
    private static string MapSortKey(string? sortBy)
    {
        if (string.IsNullOrWhiteSpace(sortBy) || string.Equals(sortBy, "CreatedTime", StringComparison.OrdinalIgnoreCase))
            return nameof(DictValueDefinition.DisplayOrder);
        if (string.Equals(sortBy, "Name", StringComparison.OrdinalIgnoreCase))
            return nameof(DictValueDefinition.DisplayName);
        return sortBy;
    }
}
