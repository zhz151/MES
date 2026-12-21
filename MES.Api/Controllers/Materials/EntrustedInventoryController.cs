using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Warehouse;
using MES.Core.Interfaces.Materials;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Materials;

/// <summary>受托加工库台账（一张台账表，Stage 区分来料区/成品区）</summary>
[ApiController]
[Route("api/entrusted-inventory")]
[Authorize]
public class EntrustedInventoryController : ControllerBase
{
    private readonly IEntrustedInventoryService _service;

    public EntrustedInventoryController(IEntrustedInventoryService service)
    {
        _service = service;
    }

    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseView)]
    public async Task<ActionResult<ApiResponse<PagedResult<EntrustedInventoryDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] string? stage = null,
        [FromQuery] int? customerId = null,
        [FromQuery] string? orderNo = null,
        [FromQuery] string? processingBatchNo = null,
        [FromQuery] bool? hasRemaining = null,
        [FromQuery] DateTime? inboundDateFrom = null,
        [FromQuery] DateTime? inboundDateTo = null,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        var query = new EntrustedInventoryQueryParams
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = string.IsNullOrEmpty(sortBy) ? "CreatedTime" : sortBy,
            IsDescending = isDescending,
            Stage = stage,
            CustomerId = customerId,
            OrderNo = orderNo,
            ProcessingBatchNo = processingBatchNo,
            HasRemaining = hasRemaining,
            InboundDateFrom = inboundDateFrom,
            InboundDateTo = inboundDateTo
        };
        if (!string.IsNullOrEmpty(filters))
        {
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        }
        var result = await _service.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<EntrustedInventoryDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("outbound-records")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseView)]
    public async Task<ActionResult<ApiResponse<PagedResult<EntrustedOutboundRecordDto>>>> GetOutboundPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] string? stage = null,
        [FromQuery] string? outboundType = null,
        [FromQuery] string? orderNo = null,
        [FromQuery] DateTime? outboundDateFrom = null,
        [FromQuery] DateTime? outboundDateTo = null,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        var query = new EntrustedOutboundQueryParams
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = string.IsNullOrEmpty(sortBy) ? "OutboundDate" : sortBy,
            IsDescending = isDescending,
            Stage = stage,
            OutboundType = outboundType,
            OrderNo = orderNo,
            OutboundDateFrom = outboundDateFrom,
            OutboundDateTo = outboundDateTo
        };
        if (!string.IsNullOrEmpty(filters))
        {
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        }
        var result = await _service.GetOutboundPagedAsync(query);
        return Ok(ApiResponse<PagedResult<EntrustedOutboundRecordDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("order-line")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseView)]
    public async Task<ActionResult<ApiResponse<EntrustedOrderLineDto?>>> LookupOrderLine([FromQuery] string fullOrderNo)
    {
        var result = await _service.LookupOrderLineAsync(fullOrderNo);
        return Ok(ApiResponse<EntrustedOrderLineDto?>.Ok(result, result == null ? "未找到加工单" : "查询成功"));
    }

    /// <summary>按生产批号查询「本厂产检」成品入库所需信息（加工单号 / 普通入库日期 / 是否含普通入库工段）。</summary>
    [HttpGet("production-batch")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseView)]
    public async Task<ActionResult<ApiResponse<EntrustedProductionBatchDto?>>> LookupProductionBatch([FromQuery] string productionBatchNo)
    {
        var result = await _service.LookupProductionBatchAsync(productionBatchNo);
        return Ok(ApiResponse<EntrustedProductionBatchDto?>.Ok(result, result == null ? "未找到生产批次" : "查询成功"));
    }

    /// <summary>可领用的「对外料投产」出库记录（尚未被任何生产批次引用），供生产批次开卡投料候选。</summary>
    [HttpGet("available-raw-issues")]
    [Authorize(Roles = Roles.Policies.EntrustedRawIssueAvailableView)]
    public async Task<ActionResult<ApiResponse<List<AvailableEntrustedRawIssueDto>>>> GetAvailableRawIssues(
        [FromQuery] string? orderNo = null,
        [FromQuery] int? sequence = null)
    {
        var result = await _service.GetAvailableRawIssuesAsync(orderNo, sequence);
        return Ok(ApiResponse<List<AvailableEntrustedRawIssueDto>>.Ok(result, "查询成功"));
    }

    [HttpPost("raw-inbound")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseEdit)]
    public async Task<ActionResult<ApiResponse<EntrustedInventoryDto>>> CreateRawInbound([FromBody] CreateEntrustedRawInboundRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<EntrustedInventoryDto>.Fail("请求参数无效"));
        var result = await _service.CreateRawInboundAsync(request);
        return Ok(ApiResponse<EntrustedInventoryDto>.Ok(result, "来料进库成功"));
    }

    [HttpPost("finished-inbound")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseEdit)]
    public async Task<ActionResult<ApiResponse<EntrustedInventoryDto>>> CreateFinishedInbound([FromBody] CreateEntrustedFinishedInboundRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<EntrustedInventoryDto>.Fail("请求参数无效"));
        var result = await _service.CreateFinishedInboundAsync(request);
        return Ok(ApiResponse<EntrustedInventoryDto>.Ok(result, "成品入库成功"));
    }

    [HttpPost("raw-inbound-batch")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseEdit)]
    public async Task<ActionResult<ApiResponse<List<EntrustedInventoryDto>>>> CreateRawInboundBatch([FromBody] List<CreateEntrustedRawInboundRequest>? requests)
    {
        if (requests == null || requests.Count == 0)
            return BadRequest(ApiResponse<List<EntrustedInventoryDto>>.Fail("请至少填写一条来料进库记录"));
        var result = await _service.CreateRawInboundBatchAsync(requests);
        return Ok(ApiResponse<List<EntrustedInventoryDto>>.Ok(result, $"已进库 {result.Count} 条"));
    }

    [HttpPost("finished-inbound-batch")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseEdit)]
    public async Task<ActionResult<ApiResponse<List<EntrustedInventoryDto>>>> CreateFinishedInboundBatch([FromBody] List<CreateEntrustedFinishedInboundRequest>? requests)
    {
        if (requests == null || requests.Count == 0)
            return BadRequest(ApiResponse<List<EntrustedInventoryDto>>.Fail("请至少填写一条成品入库记录"));
        var result = await _service.CreateFinishedInboundBatchAsync(requests);
        return Ok(ApiResponse<List<EntrustedInventoryDto>>.Ok(result, $"已入库 {result.Count} 条"));
    }

    [HttpPost("finished-delivery")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseEdit)]
    public async Task<ActionResult<ApiResponse<EntrustedInventoryDto>>> CreateFinishedDelivery([FromBody] CreateEntrustedDeliveryRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<EntrustedInventoryDto>.Fail("请求参数无效"));
        var result = await _service.CreateFinishedDeliveryAsync(request);
        return Ok(ApiResponse<EntrustedInventoryDto>.Ok(result, "成品出库成功"));
    }

    [HttpPost("raw-issue")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseEdit)]
    public async Task<ActionResult<ApiResponse<EntrustedInventoryDto>>> CreateRawIssue([FromBody] CreateEntrustedRawIssueRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<EntrustedInventoryDto>.Fail("请求参数无效"));
        var result = await _service.CreateRawIssueAsync(request);
        return Ok(ApiResponse<EntrustedInventoryDto>.Ok(result, "来料出库成功"));
    }

    [HttpPut("batch/{id:int}")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseEdit)]
    public async Task<ActionResult<ApiResponse<EntrustedInventoryDto>>> UpdateBatch(int id, [FromBody] UpdateEntrustedBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<EntrustedInventoryDto>.Fail("请求参数无效"));
        var result = await _service.UpdateBatchAsync(id, request);
        return Ok(ApiResponse<EntrustedInventoryDto>.Ok(result, "台账已更正"));
    }

    [HttpDelete("batch/{id:int}")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseDelete)]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteBatch(int id)
    {
        await _service.DeleteBatchAsync(id);
        return Ok(ApiResponse<bool>.Ok(true, "台账已删除"));
    }

    [HttpPut("outbound/{id:int}")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> UpdateOutbound(int id, [FromBody] UpdateEntrustedOutboundRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<bool>.Fail("请求参数无效"));
        await _service.UpdateOutboundAsync(id, request);
        return Ok(ApiResponse<bool>.Ok(true, "出库记录已更正"));
    }

    [HttpDelete("outbound/{id:int}")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseDelete)]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteOutbound(int id)
    {
        await _service.DeleteOutboundAsync(id);
        return Ok(ApiResponse<bool>.Ok(true, "出库记录已删除"));
    }

    [HttpPost("print-stock-selected-file")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseView)]
    public async Task<IActionResult> PrintStockSelectedFile([FromBody] InventoryPrintSelectedRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintStockSelectedAsync(request);
        return File(pdfBytes, "application/pdf", "受托加工库-库存.pdf");
    }

    [HttpPost("print-inbound-selected-file")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseView)]
    public async Task<IActionResult> PrintInboundSelectedFile([FromBody] InventoryPrintSelectedRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintInboundSelectedAsync(request);
        return File(pdfBytes, "application/pdf", "受托加工库-入库.pdf");
    }

    [HttpPost("print-outbound-selected-file")]
    [Authorize(Roles = Roles.Policies.EntrustedWarehouseView)]
    public async Task<IActionResult> PrintOutboundSelectedFile([FromBody] OutboundPrintSelectedRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintOutboundSelectedAsync(request);
        return File(pdfBytes, "application/pdf", "受托加工库-出库.pdf");
    }
}
