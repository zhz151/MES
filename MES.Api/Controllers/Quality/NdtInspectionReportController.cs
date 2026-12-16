using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Quality;
using MES.Core.Interfaces.Quality;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Quality;

[ApiController]
[Route("api/ndt-inspection-report")]
[Authorize]
public class NdtInspectionReportController : ControllerBase
{
    private readonly INdtInspectionReportService _service;

    public NdtInspectionReportController(INdtInspectionReportService service) => _service = service;

    [HttpGet("{id}")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<NdtInspectionReportDto>>> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        if (result == null) return NotFound(ApiResponse<NdtInspectionReportDto>.Fail("记录不存在"));
        return Ok(ApiResponse<NdtInspectionReportDto>.Ok(result));
    }

    [HttpGet("all")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<PagedResult<NdtInspectionReportDto>>>> GetAll(
        [FromQuery] int pageIndex = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null, [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = false,
        [FromQuery] DateTime? inspectionDateFrom = null, [FromQuery] DateTime? inspectionDateTo = null,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        var query = new QueryParams
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = sortBy ?? "inspectiondate",
            IsDescending = isDescending,
            InspectionDateFrom = inspectionDateFrom,
            InspectionDateTo = inspectionDateTo
        };
        if (!string.IsNullOrEmpty(filters))
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        var result = await _service.GetAllAsync(query);
        return Ok(ApiResponse<PagedResult<NdtInspectionReportDto>>.Ok(result));
    }

    [HttpPost]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse<NdtInspectionReportDto>>> Create([FromBody] CreateNdtInspectionReportRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ApiResponse<NdtInspectionReportDto>.Fail("请求参数无效"));
        var result = await _service.CreateAsync(request);
        return Ok(ApiResponse<NdtInspectionReportDto>.Ok(result, "创建成功"));
    }

    [HttpPut("{id}")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse<NdtInspectionReportDto>>> Update(int id, [FromBody] UpdateNdtInspectionReportRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ApiResponse<NdtInspectionReportDto>.Fail("请求参数无效"));
        var result = await _service.UpdateAsync(id, request);
        return Ok(ApiResponse<NdtInspectionReportDto>.Ok(result, "更新成功"));
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.QualityDelete)]
    public async Task<ActionResult<ApiResponse>> Delete(int id)
    {
        await _service.DeleteAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    [HttpPost("batch")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse<List<NdtInspectionReportDto>>>> BatchCreate([FromBody] List<CreateNdtInspectionReportRequest> requests)
    {
        if (!ModelState.IsValid) return BadRequest(ApiResponse<List<NdtInspectionReportDto>>.Fail("请求参数无效"));
        if (requests == null || requests.Count == 0) return BadRequest(ApiResponse<List<NdtInspectionReportDto>>.Fail("请求数据不能为空"));
        var result = await _service.BatchCreateAsync(requests);
        return Ok(ApiResponse<List<NdtInspectionReportDto>>.Ok(result, "批量创建成功"));
    }

    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _service.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result));
    }

    [HttpGet("pending-records")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse<List<PendingNdtInspectionRecordDto>>>> GetPendingRecords()
    {
        var result = await _service.GetPendingInspectionRecordsAsync();
        return Ok(ApiResponse<List<PendingNdtInspectionRecordDto>>.Ok(result));
    }

    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<IActionResult> PrintBatchFile([FromBody] NdtInspectionReportPrintBatchRequest request)
    {
        if (request.Ids.Length == 0)
            return BadRequest(ApiResponse<object>.Fail("请至少选择一条记录"));
        var pdfBytes = await _service.PrintBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "无损检验报告-选中.pdf");
    }

    /// <summary>打印选中的无损检验报告（单据式 PDF，仿不合格报告「打印选中报告」）</summary>
    [HttpPost("print-selected-file")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<IActionResult> PrintSelectedFile([FromBody] NdtInspectionReportPrintSelectedRequest request)
    {
        if (request.Ids.Length == 0)
            return BadRequest(ApiResponse<object>.Fail("请至少选择一条记录"));
        var pdfBytes = await _service.PrintSelectedAsync(request.Ids);
        return File(pdfBytes, "application/pdf", $"无损检验报告_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
    }
}
