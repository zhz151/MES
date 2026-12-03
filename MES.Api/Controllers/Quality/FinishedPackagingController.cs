using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Quality;
using MES.Core.Interfaces.Quality;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Quality;

/// <summary>
/// 成品包装记录（2026-11-15，一条记录 = 一包）
/// </summary>
[ApiController]
[Route("api/finished-packaging")]
[Authorize]
public class FinishedPackagingController : ControllerBase
{
    private readonly IFinishedPackagingService _service;

    public FinishedPackagingController(IFinishedPackagingService service) => _service = service;

    [HttpGet("{id}")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<FinishedPackagingDto>>> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        if (result == null) return NotFound(ApiResponse<FinishedPackagingDto>.Fail("记录不存在"));
        return Ok(ApiResponse<FinishedPackagingDto>.Ok(result));
    }

    [HttpGet("all")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<PagedResult<FinishedPackagingDto>>>> GetAll(
        [FromQuery] int pageIndex = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null, [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] DateTime? packagingDateFrom = null, [FromQuery] DateTime? packagingDateTo = null,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        var query = new QueryParams
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = sortBy ?? "packagingdate",
            IsDescending = isDescending,
            PackagingDateFrom = packagingDateFrom,
            PackagingDateTo = packagingDateTo
        };
        if (!string.IsNullOrEmpty(filters))
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        var result = await _service.GetAllAsync(query);
        return Ok(ApiResponse<PagedResult<FinishedPackagingDto>>.Ok(result));
    }

    [HttpPost("batch")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse<List<FinishedPackagingDto>>>> BatchCreate([FromBody] List<CreateFinishedPackagingRequest> requests)
    {
        if (!ModelState.IsValid) return BadRequest(ApiResponse<List<FinishedPackagingDto>>.Fail("请求参数无效"));
        if (requests == null || requests.Count == 0) return BadRequest(ApiResponse<List<FinishedPackagingDto>>.Fail("请求数据不能为空"));
        var result = await _service.BatchCreateAsync(requests);
        return Ok(ApiResponse<List<FinishedPackagingDto>>.Ok(result, "批量创建成功"));
    }

    [HttpPut("{id}")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse<FinishedPackagingDto>>> Update(int id, [FromBody] UpdateFinishedPackagingRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ApiResponse<FinishedPackagingDto>.Fail("请求参数无效"));
        var result = await _service.UpdateAsync(id, request);
        return Ok(ApiResponse<FinishedPackagingDto>.Ok(result, "更新成功"));
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.QualityDelete)]
    public async Task<ActionResult<ApiResponse>> Delete(int id)
    {
        await _service.DeleteAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _service.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result));
    }

    /// <summary>按生产批号带出填充组字段 + 定尺长度→项次候选</summary>
    [HttpGet("batch-fill")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<FinishedPackagingBatchFillDto>>> GetBatchFill([FromQuery] string productionBatchNo)
    {
        var result = await _service.GetBatchFillAsync(productionBatchNo ?? "");
        if (result == null) return NotFound(ApiResponse<FinishedPackagingBatchFillDto>.Fail("生产批号不存在"));
        return Ok(ApiResponse<FinishedPackagingBatchFillDto>.Ok(result));
    }

    /// <summary>附加批次候选：同工单号下的其它生产批次（排除主批号），带状态</summary>
    [HttpGet("batch-options")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<List<FinishedPackagingBatchOptionDto>>>> GetBatchOptions(
        [FromQuery] string? workOrderNo = null, [FromQuery] string? excludeBatchNo = null)
    {
        var result = await _service.GetBatchOptionsAsync(workOrderNo ?? "", excludeBatchNo);
        return Ok(ApiResponse<List<FinishedPackagingBatchOptionDto>>.Ok(result));
    }

    /// <summary>全库定尺明细汇总（页面级只读入口）</summary>
    [HttpGet("cut-lines")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<List<FinishedPackagingCutLineSummaryDto>>>> GetAllCutLines()
    {
        var result = await _service.GetAllCutLinesAsync();
        return Ok(ApiResponse<List<FinishedPackagingCutLineSummaryDto>>.Ok(result));
    }

    /// <summary>
    /// 炉号校验（批量）：返回全部问题行；前端据结果弹确认框，用户确认后以 ForceSubmit=true 重提保存。
    /// </summary>
    [HttpPost("heat-no-check")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<List<FinishedPackagingHeatNoIssueDto>>>> CheckHeatNos(
        [FromBody] FinishedPackagingHeatNoCheckRequest request)
    {
        var issues = await _service.ValidateHeatNosAsync(request ?? new FinishedPackagingHeatNoCheckRequest());
        return Ok(ApiResponse<List<FinishedPackagingHeatNoIssueDto>>.Ok(issues));
    }

    /// <summary>按选中记录批量打印 PDF（列 = 前端当前可见列）</summary>
    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<IActionResult> PrintBatchFile([FromBody] FinishedPackagingPrintBatchRequest request)
    {
        if (request == null || request.Ids.Length == 0)
            return BadRequest(ApiResponse<string>.Fail("请先选择要打印的成品包装记录"));

        var pdfBytes = await _service.PrintBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "成品包装打印.pdf");
    }

    // ========== 照片附件 ==========

    /// <summary>查询某条成品包装记录的照片列表</summary>
    [HttpGet("{id}/attachments")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<List<FinishedPackagingAttachmentDto>>>> GetAttachments(int id)
    {
        var result = await _service.GetAttachmentsAsync(id);
        return Ok(ApiResponse<List<FinishedPackagingAttachmentDto>>.Ok(result));
    }

    /// <summary>上传照片（单条上限 4 张，超限返回业务错误）</summary>
    [HttpPost("{id}/attachments")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<FinishedPackagingAttachmentDto>>> UploadAttachment(
        int id, [FromForm] IFormFile? file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(ApiResponse<FinishedPackagingAttachmentDto>.Fail("请选择要上传的图片"));

        await using var stream = file.OpenReadStream();
        var result = await _service.AddAttachmentAsync(id, stream, file.FileName, file.ContentType);
        return Ok(ApiResponse<FinishedPackagingAttachmentDto>.Ok(result, "上传成功"));
    }

    /// <summary>读取照片内容</summary>
    [HttpGet("{id}/attachments/{attachmentId}/file")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<IActionResult> GetAttachmentFile(int id, int attachmentId)
    {
        var content = await _service.GetAttachmentContentAsync(id, attachmentId);
        if (content == null) return NotFound();
        return File(content.Content, content.ContentType, enableRangeProcessing: true);
    }

    /// <summary>删除照片（同时删除磁盘文件）</summary>
    [HttpDelete("{id}/attachments/{attachmentId}")]
    [Authorize(Roles = Roles.Policies.QualityDelete)]
    public async Task<ActionResult<ApiResponse>> DeleteAttachment(int id, int attachmentId)
    {
        await _service.DeleteAttachmentAsync(id, attachmentId);
        return Ok(ApiResponse.Ok("照片已删除"));
    }
}
