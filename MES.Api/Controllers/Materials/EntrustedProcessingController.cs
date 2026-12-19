using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;
using MES.Core.Interfaces.Materials;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Materials;

/// <summary>受托加工登记（扁平单表，单号 + 项次；不走工单）</summary>
[ApiController]
[Route("api/entrusted-processing")]
[Authorize]
public class EntrustedProcessingController : ControllerBase
{
    private readonly IEntrustedProcessingService _service;

    public EntrustedProcessingController(IEntrustedProcessingService service)
    {
        _service = service;
    }

    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.OrderView)]
    public async Task<ActionResult<ApiResponse<PagedResult<EntrustedProcessingDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] string? status = null,
        [FromQuery] DateTime? dateFrom = null,
        [FromQuery] DateTime? dateTo = null,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        var query = new EntrustedProcessingQueryParams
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
        var result = await _service.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<EntrustedProcessingDto>>.Ok(result, "查询成功"));
    }

    [HttpPost]
    [Authorize(Roles = Roles.Policies.OrderEdit)]
    public async Task<ActionResult<ApiResponse<List<EntrustedProcessingDto>>>> CreateBatch([FromBody] CreateEntrustedProcessingBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<List<EntrustedProcessingDto>>.Fail("请求参数无效"));
        var result = await _service.CreateBatchAsync(request);
        return Ok(ApiResponse<List<EntrustedProcessingDto>>.Ok(result, "登记成功"));
    }

    [HttpGet("{orderNo}/batch")]
    [Authorize(Roles = Roles.Policies.OrderView)]
    public async Task<ActionResult<ApiResponse<List<EntrustedProcessingDto>>>> GetBatch(string orderNo)
    {
        var result = await _service.GetBatchByOrderNoAsync(orderNo);
        return Ok(ApiResponse<List<EntrustedProcessingDto>>.Ok(result, "查询成功"));
    }

    [HttpPut]
    [Authorize(Roles = Roles.Policies.OrderEdit)]
    public async Task<ActionResult<ApiResponse<List<EntrustedProcessingDto>>>> UpdateBatch([FromBody] UpdateEntrustedProcessingBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<List<EntrustedProcessingDto>>.Fail("请求参数无效"));
        var result = await _service.UpdateBatchAsync(request);
        return Ok(ApiResponse<List<EntrustedProcessingDto>>.Ok(result, "保存成功"));
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.OrderDelete)]
    public async Task<ActionResult<ApiResponse>> Delete(int id)
    {
        await _service.DeleteAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    // ========== 打印 ==========

    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.OrderView)]
    public async Task<IActionResult> PrintBatchFile([FromBody] OrderPrintBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "受托加工登记列表.pdf");
    }
}
