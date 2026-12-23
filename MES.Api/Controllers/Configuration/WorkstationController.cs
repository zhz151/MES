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
[Route("api/workstation")]
[Authorize]
public class WorkstationController : ControllerBase
{
    private readonly IWorkstationService _workstationService;
    private readonly ICurrentUser _currentUser;

    public WorkstationController(IWorkstationService workstationService, ICurrentUser currentUser)
    {
        _workstationService = workstationService;
        _currentUser = currentUser;
    }

    /// <summary>
    /// 分页查询
    /// </summary>
    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.BasicDataView)]
    public async Task<ActionResult<ApiResponse<PagedResult<WorkstationDto>>>> GetPaged(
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
        var result = await _workstationService.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<WorkstationDto>>.Ok(result));
    }

    /// <summary>
    /// 列头筛选上下文（ExcelFilter 下拉选项）
    /// </summary>
    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.BasicDataView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _workstationService.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 按工位编码查询（扫码用）
    /// </summary>
    [HttpGet("{code}")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<WorkstationDto>>> GetByCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return BadRequest(ApiResponse<WorkstationDto>.Fail("工位编码不能为空"));

        var result = await _workstationService.GetByCodeAsync(code);
        if (result == null)
            return NotFound(ApiResponse<WorkstationDto>.Fail("未找到工位"));

        return Ok(ApiResponse<WorkstationDto>.Ok(result));
    }

    /// <summary>
    /// 工位下拉选项（扫码页「选择工位」用）
    /// </summary>
    /// <remarks>
    /// 2026-12-12：扫码链路的工位选择必须对**所有登录用户**可用（现场人员未必有「基础资料」权限），
    /// 故本端点仅 <c>[Authorize]</c>，不挂 BasicDataView。
    /// 同时按登录员工档案「工段 + 报工职责」过滤：管理员见全部；非管理员无档案或工作范围为空时返回空列表并给出提示。
    /// 2026-12-22：除超级管理员 Admin 外，持有「扫码及看板」Full 权限（<see cref="Roles.Menus.ScanFull"/>，
    /// 甲方管理员预设默认授予）同样视为扫码管理员，返回全部启用工位，不必看员工档案归属。
    /// </remarks>
    [HttpGet("options")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<WorkstationOptionDto>>>> GetOptions()
    {
        var isAdmin = User.IsInRole(Roles.Admin) || User.IsInRole(Roles.Menus.ScanFull);
        var loginName = _currentUser.GetUserName();
        var result = await _workstationService.GetOptionsAsync(loginName, isAdmin);

        if (result.Count == 0)
        {
            var message = isAdmin
                ? "暂无启用的工位，请先维护工位档案"
                : "当前账号未在员工档案中配置工段或报工职责，暂无可选工位，请联系管理员";
            return Ok(ApiResponse<List<WorkstationOptionDto>>.Ok(result, message));
        }

        return Ok(ApiResponse<List<WorkstationOptionDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 新增或更新
    /// </summary>
    [HttpPost("save")]
    [Authorize(Roles = Roles.Policies.BasicDataEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> Save([FromBody] WorkstationDto dto)
    {
        var result = await _workstationService.SaveAsync(dto);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    /// <summary>
    /// 删除
    /// </summary>
    [HttpPost("delete/{id}")]
    [Authorize(Roles = Roles.Policies.BasicDataDelete)]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(int id)
    {
        var result = await _workstationService.DeleteAsync(id);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    // ========== 打印 ==========

    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.BasicDataView)]
    public async Task<IActionResult> PrintBatchFile([FromBody] WorkstationPrintBatchRequest request)
    {
        if (request.Ids.Length == 0)
            return BadRequest(ApiResponse<object>.Fail("请至少选择一条记录"));
        var pdfBytes = await _workstationService.PrintBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "工位信息-选中.pdf");
    }

}
