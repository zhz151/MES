using Microsoft.EntityFrameworkCore;
using MES.Core.Constants;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Helpers;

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
            SectionName = entity.SectionName,
            ReportType = Enum.Parse<ReportTemplateType>(entity.ReportType),
            IsActive = entity.IsActive
        };
    }

    /// <summary>
    /// 工位下拉选项（仅启用工位）。2026-12-12：扫码页步骤1 由「手输编码」改为「按报工类型→工段分组选择」，
    /// 并按登录员工档案工作范围过滤：普通报工/入缸看员工「工段」，巡检/委外收发/轧拉坯称重看「报工职责」，
    /// 自检不限制；管理员看全部。员工无档案或工段与职责皆空时返回空列表（前端提示联系管理员）。
    /// 排序 = 工段配置顺序（StandardWorkDays.DisplayOrder，无工段/未配置排后）→ 工位编码，
    /// 与工段/检验项设置的显示顺序一致（不同报工类型的工段按序号穿插排列，不再按报工类型枚举序分块）；
    /// 前端据此渲染组标题（不新增分组 DTO）。
    /// </summary>
    public async Task<List<WorkstationOptionDto>> GetOptionsAsync(string? loginName, bool isAdmin)
    {
        var options = (await _context.Workstations
                .AsNoTracking()
                .Where(w => w.IsActive)
                .Select(w => new { w.Code, w.Name, w.SectionName, w.ReportType })
                .ToListAsync())
            .Select(w => new WorkstationOptionDto
            {
                Code = w.Code,
                Name = w.Name,
                SectionName = w.SectionName,
                ReportType = Enum.Parse<ReportTemplateType>(w.ReportType)
            });

        // 工段显示顺序（按现场配置的工艺流程顺序，而非英文 Key 字母序）
        var orderRows = await _context.StandardWorkDays
            .AsNoTracking()
            .Where(s => s.SectionKey != null)
            .Select(s => new { s.SectionKey, s.DisplayOrder })
            .ToListAsync();
        var displayOrderMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in orderRows)
            displayOrderMap.TryAdd(row.SectionKey!, row.DisplayOrder);

        if (!isAdmin)
        {
            var employee = string.IsNullOrWhiteSpace(loginName)
                ? null
                : await _context.Employees
                    .AsNoTracking()
                    .Where(e => e.Code == loginName)
                    .Select(e => new { e.SectionName, e.ReportDuties })
                    .FirstOrDefaultAsync();

            var sections = SplitCommaList(employee?.SectionName);
            var duties = SplitCommaList(employee?.ReportDuties);

            // 无档案 / 工段与职责皆空 → 不显示任何工位（严格档，由前端提示联系管理员维护员工档案）
            if (sections.Count == 0 && duties.Count == 0)
                return new List<WorkstationOptionDto>();

            options = options.Where(o => InEmployeeScope(o, sections, duties));
        }

        // 2026-12-23：组顺序改由工段配置顺序（DisplayOrder）主导，工位编码兜底；
        // 无工段类型（称重/巡检/自检/委外收发）与未配置工段排最后，按工位编码排序。
        return options
            .OrderBy(w => string.IsNullOrEmpty(w.SectionName)
                ? int.MaxValue
                : displayOrderMap.GetValueOrDefault(w.SectionName, int.MaxValue))
            .ThenBy(w => w.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>员工工作范围是否覆盖该工位（按报工类型取工段或报工职责）</summary>
    private static bool InEmployeeScope(WorkstationOptionDto option,
        HashSet<string> sections, HashSet<string> duties) => option.ReportType switch
    {
        // 普通报工（工位工段 = 生产工段或检验项）/ 入缸出缸 / 成品包装（工段列可能是历史检验项枚举名，统一归一到工段 Key）
        ReportTemplateType.ProductionRecord or ReportTemplateType.PicklingInOut or ReportTemplateType.FinishedPackaging
            => InspectionItemDefs.ToSectionKey(option.SectionName) is { } key && sections.Contains(key),
        // 巡检 / 委外收发 / 轧拉坯称重按报工职责
        ReportTemplateType.Patrol => duties.Contains(ReportDutyKeys.Patrol),
        ReportTemplateType.SubcontractInOut => duties.Contains(ReportDutyKeys.OutsourceHandling),
        ReportTemplateType.BilletWeighing => duties.Contains(ReportDutyKeys.Weighing),
        // 自检不限制（能走到这里说明员工至少有工段或职责）
        ReportTemplateType.SelfInspection => true,
        // 轧拉首检不限制（仿自检）
        ReportTemplateType.ColdRollDrawFirstInspection => true,
        _ => false
    };

    /// <summary>逗号串拆为集合（大小写不敏感，与 SQL Server 默认排序规则一致）</summary>
    private static HashSet<string> SplitCommaList(string? value)
        => (value ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public async Task<bool> SaveAsync(WorkstationDto dto)
    {
        // 2026-12-11：6 类型模型 —— 普通报工绑定工段或检验项、入缸出缸绑定生产工段，
        // 委外收发/轧拉坯称重/巡检/自检不绑定工段（扫码时现场选择）。
        // 2026-12-12：成品包装绑定生产工段（用于按工段筛选操作人，不能选检验项）。
        dto.SectionName = InspectionItemDefs.ToSectionKey(dto.SectionName);

        if (dto.ReportType is ReportTemplateType.ProductionRecord or ReportTemplateType.PicklingInOut or ReportTemplateType.FinishedPackaging)
        {
            if (string.IsNullOrWhiteSpace(dto.SectionName) || !SectionKeys.IsKey(dto.SectionName))
            {
                // 非法值多为手输/历史中文；取配置表显示名以便识别在库自定义工段（如 EndCutting=切头尾）
                var sectionNameMap = await _sectionNameDisplay.GetSectionNameMapAsync();
                throw new BusinessException($"工段必须是标准工段，当前值「{SectionDisplayText(dto.SectionName, sectionNameMap)}」不合法，请从工段下拉选择");
            }

            if (dto.ReportType == ReportTemplateType.PicklingInOut && InspectionItemDefs.IsInspectionItemField(dto.SectionName))
                throw new BusinessException("入缸出缸工位必须绑定生产工段，不能选择检验项");

            if (dto.ReportType == ReportTemplateType.FinishedPackaging && InspectionItemDefs.IsInspectionItemField(dto.SectionName))
                throw new BusinessException("成品包装工位必须绑定生产工段，不能选择检验项");
        }
        else
        {
            dto.SectionName = null;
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
            .Select(w => new { w.Name, w.Code, w.SectionName })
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
            ["IsActive"] = new List<string> { "True", "False" }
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
