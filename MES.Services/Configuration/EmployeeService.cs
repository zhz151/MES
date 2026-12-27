using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using MES.Core.Exceptions;
using MES.Core.Constants;
using MES.Core.Interfaces.Auth;
using MES.Core.Models;
using MES.Data;
using MES.Data.Entities.Configuration;
using MES.Services.Helpers;
using MES.Shared.Constants;

namespace MES.Services.Configuration;

public class EmployeeService : IEmployeeService
{
    /// <summary>员工自动创建登录账号的默认密码（明文，登录后建议修改）</summary>
    public const string DefaultAccountPassword = "123456";

    private readonly AppDbContext _context;
    private readonly IUserManagementService _userManagementService;
    private readonly ISectionNameDisplayService _sectionNameDisplay;
    private readonly IProcessDefinitionService _processDefinitionService;

    public EmployeeService(
        AppDbContext context,
        IUserManagementService userManagementService,
        ISectionNameDisplayService sectionNameDisplay,
        IProcessDefinitionService processDefinitionService)
    {
        _context = context;
        _userManagementService = userManagementService;
        _sectionNameDisplay = sectionNameDisplay;
        _processDefinitionService = processDefinitionService;
    }

    public async Task<PagedResult<EmployeeDto>> GetPagedAsync(QueryParams query)
    {
        var queryable = _context.Employees
            .AsNoTracking()
            .AsQueryable();

        // 关键字模糊搜索
        if (!string.IsNullOrEmpty(query.Keyword))
        {
            var keywords = query.Keyword.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var kw in keywords)
            {
                var keyword = kw;
                queryable = queryable.Where(e =>
                    e.Code.Contains(keyword) ||
                    e.Name.Contains(keyword) ||
                    (e.Department != null && e.Department.Contains(keyword)) ||
                    (e.Position != null && e.Position.Contains(keyword)));
            }
        }

        // 通用筛选（SectionName 为逗号分隔的多工段串，equals 按列表任一元素匹配）
        queryable = ApplyEmployeeFilters(queryable, query.Filters);

        // 排序
        var sortBy = string.IsNullOrEmpty(query.SortBy) || query.SortBy.Equals("CreatedTime", StringComparison.OrdinalIgnoreCase)
            ? "Code"
            : query.SortBy;
        queryable = queryable.ApplySort(sortBy, query.IsDescending);

        var totalCount = await queryable.CountAsync();
        var items = await queryable
            .Skip(query.Skip)
            .Take(query.PageSize)
            .Select(e => new EmployeeDto
            {
                Id = e.Id,
                Code = e.Code,
                Name = e.Name,
                Department = e.Department,
                Position = e.Position,
                PositionRemark = e.PositionRemark,
                SectionName = e.SectionName,
                GroupName = e.GroupName,
                ReportDuties = e.ReportDuties,
                IsActive = e.IsActive
            })
            .ToListAsync();

        return new PagedResult<EmployeeDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = query.PageIndex,
            PageSize = query.PageSize
        };
    }

    /// <summary>
    /// 逗号分隔列表字段：SectionName（工段）/ GroupName（生产模式）/ ReportDuties（报工职责）
    /// </summary>
    private static readonly string[] CommaListFields =
    {
        nameof(Employee.SectionName),
        nameof(Employee.GroupName),
        nameof(Employee.ReportDuties)
    };

    /// <summary>
    /// 员工通用筛选：逗号分隔列表字段（SectionName 多工段、GroupName 生产模式）
    /// 的 equals/in 均按「任一元素精确匹配」，避免子串误匹配（如 Welding ⊂ WeldingHead）。
    /// </summary>
    private static IQueryable<Employee> ApplyEmployeeFilters(IQueryable<Employee> queryable, List<FilterDescriptor>? filters)
    {
        if (filters == null || filters.Count == 0)
            return queryable;

        var remaining = filters.ToList();
        foreach (var field in CommaListFields)
        {
            var listFilter = remaining.FirstOrDefault(f =>
                string.Equals(f.Field, field, StringComparison.OrdinalIgnoreCase)
                && string.Equals(f.Operator, "equals", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(f.Value));
            if (listFilter != null)
            {
                queryable = queryable.Where(BuildCommaListContains(field, listFilter.Value!.Trim()));
                remaining.Remove(listFilter);
                continue;
            }

            // ExcelFilter 列头多选（in）：任一选项命中逗号列表任一元素即可
            var inFilter = remaining.FirstOrDefault(f =>
                string.Equals(f.Field, field, StringComparison.OrdinalIgnoreCase)
                && string.Equals(f.Operator, "in", StringComparison.OrdinalIgnoreCase)
                && f.Values is { Count: > 0 });
            if (inFilter != null)
            {
                queryable = queryable.Where(BuildCommaListIn(field, inFilter.Values!));
                remaining.Remove(inFilter);
            }
        }

        if (remaining.Count > 0)
            queryable = queryable.ApplyFilters(remaining);

        return queryable;
    }

    /// <summary>构造逗号列表字段「任一元素精确匹配」表达式（== 或 StartsWith/Contains/EndsWith 逗号边界）</summary>
    private static Expression<Func<Employee, bool>> BuildCommaListContains(string field, string value)
    {
        var e = Expression.Parameter(typeof(Employee), "e");
        var body = BuildCommaListContainsBody(Expression.Property(e, field), value);
        return Expression.Lambda<Func<Employee, bool>>(body, e);
    }

    /// <summary>构造逗号列表字段「任一选项命中任一元素」表达式（多个单值匹配取 OrElse）</summary>
    private static Expression<Func<Employee, bool>> BuildCommaListIn(string field, List<string> values)
    {
        var e = Expression.Parameter(typeof(Employee), "e");
        var member = Expression.Property(e, field);
        var body = values
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => BuildCommaListContainsBody(member, v.Trim()))
            .Aggregate((acc, next) => Expression.OrElse(acc, next));
        return Expression.Lambda<Func<Employee, bool>>(body, e);
    }

    private static Expression BuildCommaListContainsBody(Expression member, string value)
    {
        var notNull = Expression.NotEqual(member, Expression.Constant(null, typeof(string)));
        var eq = Expression.Equal(member, Expression.Constant(value));
        Expression startsWith = Expression.AndAlso(notNull,
            Expression.Call(member, typeof(string).GetMethod("StartsWith", [typeof(string)])!, Expression.Constant(value + ",")));
        Expression contains = Expression.AndAlso(notNull,
            Expression.Call(member, typeof(string).GetMethod("Contains", [typeof(string)])!, Expression.Constant("," + value + ",")));
        Expression endsWith = Expression.AndAlso(notNull,
            Expression.Call(member, typeof(string).GetMethod("EndsWith", [typeof(string)])!, Expression.Constant("," + value)));
        return Expression.OrElse(eq, Expression.OrElse(startsWith, Expression.OrElse(contains, endsWith)));
    }

    public async Task<EmployeeDto?> GetByCodeAsync(string code)
    {
        return await _context.Employees
            .Where(e => e.Code == code && e.IsActive)
            .Select(e => new EmployeeDto
            {
                Id = e.Id,
                Code = e.Code,
                Name = e.Name,
                Department = e.Department,
                Position = e.Position,
                PositionRemark = e.PositionRemark,
                SectionName = e.SectionName,
                GroupName = e.GroupName,
                ReportDuties = e.ReportDuties,
                IsActive = e.IsActive
            })
            .FirstOrDefaultAsync();
    }

    public async Task<bool> SaveAsync(EmployeeDto dto)
    {
        var isNew = dto.Id <= 0;
        var code = (dto.Code ?? string.Empty).Trim();

        // 工号唯一（UK_Emp_Code）：新增/改为已存在工号前给中文业务提示，避免撞唯一索引
        if (!string.IsNullOrWhiteSpace(code))
        {
            var codeTaken = await _context.Employees
                .AnyAsync(e => e.Code == code && (isNew || e.Id != dto.Id));
            if (codeTaken)
                throw new BusinessException($"工号「{code}」已存在");
        }

        // 与账号创建同一 DbContext 事务，保证「建同步建」原子性（账号创建失败回滚员工新增）
        await using var tx = await _context.Database.BeginTransactionAsync();

        var oldCode = string.Empty;
        var oldName = string.Empty;
        var oldIsActive = false;

        if (!isNew)
        {
            // 更新
            var entity = await _context.Employees
                .FirstOrDefaultAsync(e => e.Id == dto.Id);

            if (entity == null)
                throw new BusinessException("员工不存在");

            oldCode = entity.Code ?? string.Empty;
            oldName = entity.Name ?? string.Empty;
            oldIsActive = entity.IsActive;

            entity.Code = code;
            entity.Name = dto.Name;
            entity.Department = dto.Department;
            entity.Position = dto.Position;
            entity.PositionRemark = dto.PositionRemark;
            entity.SectionName = dto.SectionName;
            entity.GroupName = dto.GroupName;
            entity.ReportDuties = dto.ReportDuties;
            entity.IsActive = dto.IsActive;
        }
        else
        {
            // 新增
            var entity = new Employee
            {
                Code = code,
                Name = dto.Name,
                Department = dto.Department,
                Position = dto.Position,
                PositionRemark = dto.PositionRemark,
                SectionName = dto.SectionName,
                GroupName = dto.GroupName,
                ReportDuties = dto.ReportDuties,
                IsActive = dto.IsActive
            };
            _context.Employees.Add(entity);
        }

        await _context.SaveChangesAsync();

        // 建同步建：新增员工自动创建最小扫码账号（用户名=工号、密码=123456、仅 ScanViewer）；工号已存在账号则跳过
        if (isNew && !string.IsNullOrWhiteSpace(code))
            await EnsureAccountAsync(code, dto.Name);

        // 改同改：更新员工时同步其登录账号（工号改名 / 姓名 / 启用状态）
        if (!isNew)
        {
            var accountChanged = !string.Equals(oldCode, code, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(oldName, dto.Name ?? string.Empty, StringComparison.Ordinal)
                || oldIsActive != dto.IsActive;
            if (accountChanged)
            {
                var syncResult = await _userManagementService.SyncAccountByEmployeeAsync(
                    oldCode, code, dto.Name, dto.IsActive);
                if (!syncResult.Success)
                    throw new BusinessException($"同步登录账号失败（工号={code}）: {syncResult.Message}");
            }
        }

        await tx.CommitAsync();
        return true;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        var entity = await _context.Employees
            .FirstOrDefaultAsync(e => e.Id == id);

        if (entity == null)
            throw new BusinessException("员工不存在");

        var code = entity.Code;

        await using var tx = await _context.Database.BeginTransactionAsync();

        _context.Employees.Remove(entity);
        await _context.SaveChangesAsync();

        // 删同步删：删除员工同时删除其自动创建的登录账号（用户名=工号）；账号不存在则跳过
        if (!string.IsNullOrWhiteSpace(code))
        {
            var userId = await _userManagementService.FindIdByUserNameAsync(code);
            if (userId != null)
            {
                var deleteResult = await _userManagementService.DeleteAsync(userId);
                if (!deleteResult.Success)
                    throw new BusinessException($"删除关联登录账号失败（工号={code}）: {deleteResult.Message}");
            }
        }

        await tx.CommitAsync();
        return true;
    }

    /// <summary>
    /// 一键补齐存量启用员工的登录账号（用户名=工号、密码=123456、仅 ScanViewer 最小扫码权限）。
    /// 已存在账号跳过；返回本次新建账号数。
    /// </summary>
    public async Task<int> SyncAccountsAsync()
    {
        var employees = await _context.Employees
            .AsNoTracking()
            .Where(e => e.IsActive)
            .Select(e => new { e.Code, e.Name })
            .ToListAsync();

        var created = 0;
        foreach (var emp in employees)
        {
            if (string.IsNullOrWhiteSpace(emp.Code)) continue;
            if (await _userManagementService.FindIdByUserNameAsync(emp.Code) != null) continue;
            var result = await _userManagementService.CreateAsync(CreateAccountRequest(emp.Code, emp.Name));
            if (result.Success) created++;
        }
        return created;
    }

    /// <summary>为单个员工创建最小扫码登录账号（用户名=工号）；已存在则跳过，创建失败抛业务异常（回滚员工新增）</summary>
    private async Task EnsureAccountAsync(string code, string? name)
    {
        if (await _userManagementService.FindIdByUserNameAsync(code) != null) return;
        var result = await _userManagementService.CreateAsync(CreateAccountRequest(code, name));
        if (!result.Success)
            throw new BusinessException($"创建登录账号失败（用户名={code}）: {result.Message}");
    }

    private static CreateUserRequest CreateAccountRequest(string code, string? name) => new()
    {
        UserName = code,
        Password = DefaultAccountPassword,
        FullName = name,
        Remark = "扫码员工自动创建",
        Roles = new List<string> { Roles.Menus.ScanViewer }
    };

    /// <summary>
    /// 列头筛选上下文：自由文本列取存量去重值；工段取标准选项（前端转中文显示）；
    /// 启用列固定 是/否。筛选值=存储值（英文 Key/bool 串），与 GetPagedAsync 筛选匹配
    /// </summary>
    public async Task<Dictionary<string, List<string>>> GetFilterContextsAsync()
    {
        var rows = await _context.Employees
            .AsNoTracking()
            .Select(e => new { e.Code, e.Name, e.Department, e.Position, e.PositionRemark, e.SectionName, e.GroupName, e.ReportDuties })
            .ToListAsync();

        // 工段选项 = 26 标准工段 + 存量工段片段中非标准值（员工工段为逗号串多工段）
        var sectionValues = rows.Select(r => r.SectionName)
            .Where(v => !string.IsNullOrEmpty(v))
            .SelectMany(v => v!.Split(',', StringSplitOptions.RemoveEmptyEntries))
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var sectionOptions = SectionKeys.All
            .Concat(sectionValues.Where(v => !SectionKeys.All.Contains(v, StringComparer.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v)
            .ToList();

        // 生产模式选项 = 标准生产模式 + 存量生产模式片段中非标准值（员工生产模式为逗号串多生产模式 Key）
        // 2026-08-31 修复：原直接取整串去重，导致列头筛选下拉显示英文逗号串（如 ColdRoll30,ColdRoll20）且无法按单生产模式筛选
        var processValues = rows.Select(r => r.GroupName)
            .Where(v => !string.IsNullOrEmpty(v))
            .SelectMany(v => v!.Split(',', StringSplitOptions.RemoveEmptyEntries))
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var processOptions = ProcessKeys.All
            .Concat(processValues.Where(v => !ProcessKeys.All.Contains(v, StringComparer.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v)
            .ToList();

        // 报工职责选项 = 标准 8 职责 Key + 存量非标片段（员工报工职责为逗号串）
        var dutyValues = rows.Select(r => r.ReportDuties)
            .Where(v => !string.IsNullOrEmpty(v))
            .SelectMany(v => v!.Split(',', StringSplitOptions.RemoveEmptyEntries))
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var dutyOptions = ReportDutyKeys.All
            .Concat(dutyValues.Where(v => !ReportDutyKeys.All.Contains(v, StringComparer.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v)
            .ToList();

        // 岗位选项 = 存量去重值
        var positionOptions = Distinct(rows.Select(r => r.Position));

        // 岗位类别选项 = 存量去重值
        var categoryOptions = Distinct(rows.Select(r => r.Department));

        return new Dictionary<string, List<string>>
        {
            ["Department"] = categoryOptions,
            ["Position"] = positionOptions,
            ["Code"] = Distinct(rows.Select(r => r.Code)),
            ["Name"] = Distinct(rows.Select(r => r.Name)),
            ["SectionName"] = sectionOptions,
            ["GroupName"] = processOptions,
            ["ReportDuties"] = dutyOptions,
            ["IsActive"] = new List<string> { "True", "False" },
            ["PositionRemark"] = Distinct(rows.Select(r => r.PositionRemark))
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
        return EmployeePrintHelper.GenerateBatchPdf(selected, columns,
            await _sectionNameDisplay.GetSectionNameMapAsync(),
            await _processDefinitionService.GetProcessNameMapAsync());
    }
}
