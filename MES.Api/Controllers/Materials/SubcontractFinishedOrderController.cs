using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.Interfaces.Materials;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Materials;

/// <summary>委外制成品单（扁平单行，出库/回收以 WZ 单号关联）</summary>
[ApiController]
[Route("api/subcontract-finished")]
[Authorize]
public class SubcontractFinishedOrderController : ControllerBase
{
    private readonly ISubcontractFinishedOrderService _service;

    public SubcontractFinishedOrderController(ISubcontractFinishedOrderService service)
    {
        _service = service;
    }

    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.MaterialView)]
    public async Task<ActionResult<ApiResponse<PagedResult<SubcontractFinishedOrderDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] string? status = null,
        [FromQuery] DateTime? dateFrom = null,
        [FromQuery] DateTime? dateTo = null,
        [FromQuery] string? filters = null,
        [FromQuery] string? linkFilter = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        var query = new SubcontractFinishedOrderQueryParams
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = string.IsNullOrEmpty(sortBy) ? "CreatedTime" : sortBy,
            IsDescending = isDescending,
            Status = status,
            DateFrom = dateFrom,
            DateTo = dateTo
        };
        if (!string.IsNullOrEmpty(filters))
        {
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        }
        SubcontractFinishedLinkFilterDto? link = null;
        if (!string.IsNullOrEmpty(linkFilter))
        {
            try { link = JsonSerializer.Deserialize<SubcontractFinishedLinkFilterDto>(linkFilter, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        }
        var result = await _service.GetPagedAsync(query, link);
        return Ok(ApiResponse<PagedResult<SubcontractFinishedOrderDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("in-progress")]
    [Authorize(Roles = Roles.Policies.MaterialView)]
    public async Task<ActionResult<ApiResponse<SubcontractFinishedInProgressResultDto>>> GetInProgress()
    {
        var result = await _service.GetInProgressAsync();
        return Ok(ApiResponse<SubcontractFinishedInProgressResultDto>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 委外制成品未完成二维表单元格下钻（一行 = 一张 WZ 单；与 in-progress 格值同源同口径）。
    /// supplierName 省略 = 不限；urgencyKey 省略 = 不限，unclassified=true 或 urgencyKey="" = 仅未分级。
    /// </summary>
    [HttpGet("in-progress-orders")]
    [Authorize(Roles = Roles.Policies.MaterialView)]
    public async Task<ActionResult<ApiResponse<List<SubcontractFinishedInProgressOrderDto>>>> GetInProgressOrders(
        [FromQuery] string? supplierName = null,
        [FromQuery] string? urgencyKey = null,
        [FromQuery] bool unclassified = false)
    {
        var effectiveUrgency = unclassified ? "" : urgencyKey;
        var result = await _service.GetInProgressOrdersAsync(supplierName, effectiveUrgency);
        return Ok(ApiResponse<List<SubcontractFinishedInProgressOrderDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("monthly")]
    [Authorize(Roles = Roles.Policies.MaterialView)]
    public async Task<ActionResult<ApiResponse<SubcontractFinishedMonthlyResultDto>>> GetMonthly()
    {
        var result = await _service.GetMonthlyAsync();
        return Ok(ApiResponse<SubcontractFinishedMonthlyResultDto>.Ok(result, "查询成功"));
    }

    [HttpGet("{id}")]
    [Authorize(Roles = Roles.Policies.MaterialView)]
    public async Task<ActionResult<ApiResponse<SubcontractFinishedOrderDto>>> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        return Ok(ApiResponse<SubcontractFinishedOrderDto>.Ok(result, "查询成功"));
    }

    [HttpPost]
    [Authorize(Roles = Roles.Policies.MaterialEdit)]
    public async Task<ActionResult<ApiResponse<SubcontractFinishedOrderDto>>> Create([FromBody] CreateSubcontractFinishedOrderRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<SubcontractFinishedOrderDto>.Fail("请求参数无效"));
        var result = await _service.CreateAsync(request);
        return Ok(ApiResponse<SubcontractFinishedOrderDto>.Ok(result, "创建成功"));
    }

    [HttpPut("{id}")]
    [Authorize(Roles = Roles.Policies.MaterialEdit)]
    public async Task<ActionResult<ApiResponse<SubcontractFinishedOrderDto>>> Update(int id, [FromBody] UpdateSubcontractFinishedOrderRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<SubcontractFinishedOrderDto>.Fail("请求参数无效"));
        var result = await _service.UpdateAsync(id, request);
        return Ok(ApiResponse<SubcontractFinishedOrderDto>.Ok(result, "更新成功"));
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.MaterialDelete)]
    public async Task<ActionResult<ApiResponse>> Delete(int id)
    {
        await _service.DeleteAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    // ========== 打印 ==========

    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.MaterialView)]
    public async Task<IActionResult> PrintBatchFile([FromBody] OrderPrintBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "委外制成品列表.pdf");
    }
}
