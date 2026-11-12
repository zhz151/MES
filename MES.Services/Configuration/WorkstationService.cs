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
using MES.Core.Constants;
using MES.Core.Exceptions;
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
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Core.Enums;
using MES.Services.Helpers;
using MES.Services.Printing;

namespace MES.Services.Configuration;

public class WorkstationService : IWorkstationService
{
    private readonly AppDbContext _context;
    private readonly ISectionNameDisplayService _sectionNameDisplay;

    public WorkstationService(AppDbContext context, ISectionNameDisplayService sectionNameDisplay)
    {
        _context = context;
        _sectionNameDisplay = sectionNameDisplay;
    }

    public async Task<PagedResult<WorkstationDto>> GetPagedAsync(QueryParams query)
    {
        var queryable = _context.Workstations
            .AsNoTracking()
            .AsQueryable();

        // 关键字模糊搜索
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var keywords = query.Keyword.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var kw in keywords)
            {
                var keyword = kw;
                queryable = queryable.Where(w =>
                    w.Code.Contains(keyword) ||
                    (w.Name != null && w.Name.Contains(keyword)) ||
                    (w.EquipmentName != null && w.EquipmentName.Contains(keyword)) ||
                    (w.SectionName != null && w.SectionName.Contains(keyword)) ||
                    (w.ReportType != null && w.ReportType.Contains(keyword)));
            }
        }

        // 通用筛选
        queryable = queryable.ApplyFilters(query.Filters);

        // 排序
        var sortBy = string.IsNullOrEmpty(query.SortBy) || query.SortBy.Equals("CreatedTime", StringComparison.OrdinalIgnoreCase)
            ? "Code"
            : query.SortBy;
        queryable = queryable.ApplySort(sortBy, query.IsDescending);

        var totalCount = await queryable.CountAsync();
        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(w => new
            {
                w.Id,
                w.Code,
                w.Name,
                w.EquipmentName,
                w.SectionName,
                w.ReportType,
                w.IsActive
            })
            .ToListAsync();

        var dtos = items.Select(w => new WorkstationDto
        {
            Id = w.Id,
            Code = w.Code,
            Name = w.Name,
            EquipmentName = w.EquipmentName,
            SectionName = w.SectionName,
            ReportType = Enum.Parse<ReportTemplateType>(w.ReportType),
            IsActive = w.IsActive
        }).ToList();

        return new PagedResult<WorkstationDto>
        {
            Items = dtos,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    public async Task<WorkstationDto?> GetByCodeAsync(string code)
    {
        var entity = await _context.Workstations
            .Where(ws => ws.Code == code && ws.IsActive)
            .Select(ws => new
            {
                ws.Id,
                ws.Code,
                ws.Name,
                ws.EquipmentName,
                ws.SectionName,
                ws.ReportType,
                ws.IsActive
            })
            .FirstOrDefaultAsync();

        if (entity == null) return null;

        return new WorkstationDto
        {
            Id = entity.Id,
            Code = entity.Code,
            Name = entity.Name,
            EquipmentName = entity.EquipmentName,
            SectionName = entity.SectionName,
            ReportType = Enum.Parse<ReportTemplateType>(entity.ReportType),
            IsActive = entity.IsActive
        };
    }

    public async Task<bool> SaveAsync(WorkstationDto dto)
    {
        // 2026-11-04 检验项并入工段列：先归一历史值（枚举名 VisualInspection → 工段 Key Inspection、大小写容错），
        // 再按报工类型校验取值域 —— 工段列是全类型的唯一必填字段，不再有「成检工段选填」例外。
        dto.SectionName = InspectionItemDefs.ToSectionKey(dto.SectionName);

        if (dto.ReportType == ReportTemplateType.FinalInspection)
        {
            // 成品检验工位：工段列存检验项 Key（扫码按此过滤操作人并决定记录的检验项）
            if (!InspectionItemDefs.IsInspectionItemField(dto.SectionName))
                throw new BusinessException("成品检验工位必须绑定检验项目，请在「工段」中选择检验项目");
        }
        else if (dto.ReportType == ReportTemplateType.ProcessInspection)
        {
            // 过程检验工位：固定「表检」（扫码过程检验按工段「表检」写记录）
            if (dto.SectionName != SectionKeys.Inspection)
                throw new BusinessException("过程检验工位必须绑定「表检」工段，请在生产工段中选择「表检」");
        }
        else if (!SectionKeys.IsKey(dto.SectionName))
        {
            // 非法值多为手输/历史中文；取配置表显示名以便识别在库自定义工段（如 EndCutting=切头尾）
            var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
            throw new BusinessException($"工段必须是标准工段，当前值「{SectionDisplayText(dto.SectionName, sectionNameMap)}」不合法，请从工段下拉选择");
        }

        if (dto.Id > 0)
        {
            // 更新
            var entity = await _context.Workstations
                .FirstOrDefaultAsync(w => w.Id == dto.Id);

            if (entity == null)
                throw new BusinessException("工位不存在");

            entity.Code = dto.Code;
            entity.Name = dto.Name;
            entity.EquipmentName = dto.EquipmentName;
            entity.SectionName = dto.SectionName;
            entity.ReportType = dto.ReportType.ToString();
            entity.IsActive = dto.IsActive;
        }
        else
        {
            // 新增
            var entity = new Workstation
            {
                Code = dto.Code,
                Name = dto.Name,
                EquipmentName = dto.EquipmentName,
                SectionName = dto.SectionName,
                ReportType = dto.ReportType.ToString(),
                IsActive = dto.IsActive
            };
            _context.Workstations.Add(entity);
        }

        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _context.Workstations
            .FirstOrDefaultAsync(w => w.Id == id);

        if (entity == null)
            throw new BusinessException("工位不存在");

        _context.Workstations.Remove(entity);
        await _context.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// 列头筛选上下文：自由文本列取存量去重值；工段/报工模板类型取标准选项（前端转中文显示）；
    /// 启用列固定 是/否。筛选值=存储值（英文 Key/枚举名），与 GetPagedAsync 通用筛选匹配。
    /// 2026-11-04 起检验项并入工段列，工段选项已天然覆盖 8 项检验项（同属 SectionKeys 键空间）。
    /// </summary>
    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        var rows = await _context.Workstations
            .AsNoTracking()
            .Select(w => new { w.Name, w.Code, w.EquipmentName, w.SectionName })
            .ToListAsync();

        // 工段选项 = 标准工段 + 存量非标准值补充（历史手输/中文等非法存量仍可筛出以便修正）
        var sectionValues = rows.Select(r => r.SectionName)
            .Where(v => !string.IsNullOrEmpty(v))
            .Select(v => v!)
            .Distinct();
        var sectionOptions = SectionKeys.All
            .Concat(sectionValues.Where(v => !SectionKeys.All.Contains(v, StringComparer.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v)
            .ToList();

        return new Dictionary<string, List<string>>
        {
            ["Name"] = Distinct(rows.Select(r => r.Name)),
            ["Code"] = Distinct(rows.Select(r => r.Code)),
            ["ReportType"] = Enum.GetValues<ReportTemplateType>().Select(e => e.ToString()).ToList(),
            ["SectionName"] = sectionOptions,
            ["IsActive"] = new List<string> { "True", "False" },
            ["EquipmentName"] = Distinct(rows.Select(r => r.EquipmentName))
        };
    }

    private static List<string> Distinct(IEnumerable<string?> values)
        => values.Where(v => !string.IsNullOrEmpty(v))
            .Select(v => v!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(v => v)
            .ToList();

    public async Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns)
    {
        var query = new QueryParams { PageIndex = 1, PageSize = int.MaxValue };
        var all = await GetPagedAsync(query);
        var selected = all.Items.Where(i => ids.Contains(i.Id)).ToList();
        return WorkstationPrintHelper.GenerateBatchPdf(selected, columns);
    }

    /// <summary>工段 Key/中文 → 显示中文（配置表优先，SectionKeys 兜底）</summary>
    private static string SectionDisplayText(string? keyOrName, IReadOnlyDictionary<string, string>? sectionNameMap)
    {
        if (!string.IsNullOrEmpty(keyOrName) && sectionNameMap != null && sectionNameMap.TryGetValue(keyOrName, out var cn))
            return cn;
        return SectionKeys.ToChinese(keyOrName) ?? "";
    }
}
