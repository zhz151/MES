using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Configuration;
using MES.Core.DTOs.Order;
using MES.Core.Interfaces.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;
using System.Text.Json;

namespace MES.Api.Controllers.Configuration;

/// <summary>
/// 区域车间（本厂车间/区域）维护。属基础资料上下文。
/// </summary>
[ApiController]
[Route("api/workshop-area")]
[Authorize]
public class WorkshopAreaController : ControllerBase
{
    private readonly IWorkshopAreaService _workshopAreaService;

    public WorkshopAreaController(IWorkshopAreaService workshopAreaService)
    {
        _workshopAreaService = workshopAreaService;
    }

    /// <summary>分页查询</summary>
    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.BasicDataView)]
    public async Task<ActionResult<ApiResponse<PagedResult<WorkshopAreaDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = false,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        QueryParams query = new()
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = sortBy ?? "CreatedTime",
            IsDescending = isDescending
        };
        if (!string.IsNullOrEmpty(filters))
            query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        var result = await _workshopAreaService.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<WorkshopAreaDto>>.Ok(result));
    }

    /// <summary>启用车间的名称候选（仅需登录：巡检/设备台账/委外页下拉共用）</summary>
    [HttpGet("options")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<string>>>> GetOptions()
    {
        var result = await _workshopAreaService.GetOptionsAsync();
        return Ok(ApiResponse<List<string>>.Ok(result));
    }

    /// <summary>列头筛选上下文（ExcelFilter 下拉选项）</summary>
    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.BasicDataView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _workshopAreaService.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result, "查询成功"));
    }

    /// <summary>新增或更新</summary>
    [HttpPost("save")]
    [Authorize(Roles = Roles.Policies.BasicDataEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> Save([FromBody] WorkshopAreaDto dto)
    {
        var result = await _workshopAreaService.SaveAsync(dto);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    /// <summary>删除</summary>
    [HttpPost("delete/{id}")]
    [Authorize(Roles = Roles.Policies.BasicDataDelete)]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(int id)
    {
        var result = await _workshopAreaService.DeleteAsync(id);
        return Ok(ApiResponse<bool>.Ok(result));
    }

    /// <summary>批量打印（勾选行）</summary>
    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.BasicDataView)]
    public async Task<IActionResult> PrintBatchFile([FromBody] OrderPrintBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _workshopAreaService.PrintBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "区域车间.pdf");
    }
}
