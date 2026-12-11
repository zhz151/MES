using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Shared.Constants;
using MES.Core.DTOs.Configuration;
using MES.Core.Interfaces.Configuration;
using MES.Core.Interfaces.Infrastructure;
using System.Text.Json;

namespace MES.Api.Controllers.Configuration;

[ApiController]
[Route("api/employee")]
[Authorize]
public class EmployeeController : ControllerBase
{
    private readonly IEmployeeService _employeeService;
    private readonly ICurrentUser _currentUser;

    public EmployeeController(IEmployeeService employeeService, ICurrentUser currentUser)
    {
        _employeeService = employeeService;
        _currentUser = currentUser;
    }

    /// <summary>
    /// 分页查询。⚠️ 有意保持「仅需登录」不入基础资料档：扫码报工 / 生产记录 / 去油酸洗等
    /// 生产侧页面按工段、检验项筛选操作工时全走本端点（EmployeeService.GetBySectionAsync 等），
    /// 收紧到 BasicDataView 会打断这些流程。可见性由「基础资料」菜单门控，本端点为跨域共享读端点。
    /// </summary>
    [HttpGet("list")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<PagedResult<EmployeeDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        QueryParams query = new() { PageIndex = pageIndex, PageSize = pageSize, Keyword = keyword, SortBy = string.IsNullOrEmpty(sortBy) ? "CreatedTime" : sortBy, IsDescending = isDescending };
        if (!string.IsNullOrEmpty(filters))
            query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        var result = await _employeeService.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<EmployeeDto>>.Ok(result));
    }

    /// <summary>
    /// 列头筛选上下文（ExcelFilter 下拉选项）
    /// </summary>
    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.BasicDataView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _employeeService.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 当前登录账号对应的员工档案（扫码默认操作人，用户名=工号）。
    /// 找不到档案时 Data=null（管理员代录等场景），由前端回退登录名。
    /// </summary>
    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<EmployeeDto?>>> GetCurrentEmployee()
    {
        var loginName = _currentUser.GetUserName();
        var result = string.IsNullOrWhiteSpace(loginName) ? null : await _employeeService.GetByCodeAsync(loginName);
        return Ok(ApiResponse<EmployeeDto?>.Ok(result));
    }

    /// <summary>
    /// 按工号查询（扫码用）
    /// </summary>
    [HttpGet("{code}")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<EmployeeDto>>> GetByCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return BadRequest(ApiResponse<EmployeeDto>.Fail("工号不能为空"));

        var result = await _employeeService.GetByCodeAsync(code);
        if (result == null)
            return NotFound(ApiResponse<EmployeeDto>.Fail("未找到员工"));

        return Ok(ApiResponse<EmployeeDto>.Ok(result));
    }

    /// <summary>
    /// 新增或更新
    /// </summary>
    [HttpPost("save")]
    [Authorize(Roles = Roles.Policies.BasicDataEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> Save([FromBody] EmployeeDto dto)
    {
        var result = await _employeeService.SaveAsync(dto);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    /// <summary>
    /// 删除
    /// </summary>
    [HttpPost("delete/{id}")]
    [Authorize(Roles = Roles.Policies.BasicDataDelete)]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(int id)
    {
        var result = await _employeeService.DeleteAsync(id);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    /// <summary>
    /// 一键补齐存量员工登录账号（用户名=工号、密码=123456、仅 ScanViewer 最小扫码权限）
    /// </summary>
    [HttpPost("sync-accounts")]
    [Authorize(Roles = Roles.Policies.BasicDataEdit)]
    public async Task<ActionResult<ApiResponse<int>>> SyncAccounts()
    {
        var count = await _employeeService.SyncAccountsAsync();
        return Ok(ApiResponse<int>.Ok(count, $"已补齐 {count} 个登录账号"));
    }

    // ========== 打印 ==========

    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.BasicDataView)]
    public async Task<IActionResult> PrintBatchFile([FromBody] EmployeePrintBatchRequest request)
    {
        if (request.Ids.Length == 0)
            return BadRequest(ApiResponse<object>.Fail("请至少选择一条记录"));
        var pdfBytes = await _employeeService.PrintBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "员工信息-选中.pdf");
    }

}
