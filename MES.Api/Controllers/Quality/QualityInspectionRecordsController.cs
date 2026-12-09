using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Shared.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.Interfaces.Quality;

namespace MES.Api.Controllers.Quality;

/// <summary>
/// 检验记录控制器（2026-10-18 由过程检验 + 成品检验合并，按 SectionName 区分记录类型）
/// </summary>
[ApiController]
[Route("api/quality-inspection-record")]
[Authorize]
public class QualityInspectionRecordsController : ControllerBase
{
    private readonly IQualityInspectionRecordService _service;

    public QualityInspectionRecordsController(IQualityInspectionRecordService service)
    {
        _service = service;
    }

    /// <summary>
    /// 获取检验记录详情
    /// </summary>
    [HttpGet("{id}")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<QualityInspectionRecordDto>>> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        if (result == null)
            return NotFound(ApiResponse<QualityInspectionRecordDto>.Fail("记录不存在"));
        return Ok(ApiResponse<QualityInspectionRecordDto>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 分页查询检验记录（过程检验 + 成品检验统一列表）
    /// </summary>
    [HttpGet("all")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<PagedResult<QualityInspectionRecordDto>>>> GetAll(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = false,
        [FromQuery] DateTime? inspectionDateFrom = null,
        [FromQuery] DateTime? inspectionDateTo = null,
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
        return Ok(ApiResponse<PagedResult<QualityInspectionRecordDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 实时健康汇总（按当前筛选条件统计成检类型与批次生产模式不符的生产批号）
    /// </summary>
    [HttpGet("health-summary")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<QualityInspectionRecordHealthSummaryDto>>> GetHealthSummary(
        [FromQuery] string? keyword = null,
        [FromQuery] DateTime? inspectionDateFrom = null,
        [FromQuery] DateTime? inspectionDateTo = null,
        [FromQuery] string? filters = null)
    {
        var query = new QueryParams
        {
            Keyword = keyword,
            InspectionDateFrom = inspectionDateFrom,
            InspectionDateTo = inspectionDateTo
        };
        if (!string.IsNullOrEmpty(filters))
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        var result = await _service.GetHealthSummaryAsync(query);
        return Ok(ApiResponse<QualityInspectionRecordHealthSummaryDto>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 近日检验量汇总（按检验项目统计前6日/前3日/今日检验重量）
    /// </summary>
    [HttpGet("summary")]
    [Authorize(Roles = Roles.Policies.InspectionSummaryView)]
    public async Task<ActionResult<ApiResponse<List<QualityInspectionRecentSummaryRowDto>>>> GetSummary()
    {
        var result = await _service.GetRecentSummaryAsync();
        return Ok(ApiResponse<List<QualityInspectionRecentSummaryRowDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 月度检验量汇总（按检验项目统计本年 1月~12月各月检验重量）
    /// </summary>
    [HttpGet("monthly-summary")]
    [Authorize(Roles = Roles.Policies.InspectionSummaryView)]
    public async Task<ActionResult<ApiResponse<List<QualityInspectionMonthlySummaryRowDto>>>> GetMonthlySummary()
    {
        var result = await _service.GetMonthlySummaryAsync();
        return Ok(ApiResponse<List<QualityInspectionMonthlySummaryRowDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 创建检验记录（按 SectionName 分派过程检验/成品检验校验链）
    /// </summary>
    [HttpPost]
    [Authorize]
    public async Task<ActionResult<ApiResponse<QualityInspectionRecordDto>>> Create(
        [FromBody] CreateQualityInspectionRecordRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<QualityInspectionRecordDto>.Fail("请求参数无效"));
        var result = await _service.CreateAsync(request);
        return Ok(ApiResponse<QualityInspectionRecordDto>.Ok(result, "创建成功"));
    }

    /// <summary>
    /// 更新检验记录
    /// </summary>
    [HttpPut("{id}")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse<QualityInspectionRecordDto>>> Update(
        int id, [FromBody] UpdateQualityInspectionRecordRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<QualityInspectionRecordDto>.Fail("请求参数无效"));
        var result = await _service.UpdateAsync(id, request);
        return Ok(ApiResponse<QualityInspectionRecordDto>.Ok(result, "更新成功"));
    }

    /// <summary>
    /// 删除检验记录
    /// </summary>
    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.QualityDelete)]
    public async Task<ActionResult<ApiResponse>> Delete(int id)
    {
        await _service.DeleteAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    /// <summary>
    /// 批量创建检验记录
    /// </summary>
    [HttpPost("batch")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<QualityInspectionRecordDto>>>> BatchCreate(
        [FromBody] List<CreateQualityInspectionRecordRequest> requests)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<List<QualityInspectionRecordDto>>.Fail("请求参数无效"));
        if (requests == null || requests.Count == 0)
            return BadRequest(ApiResponse<List<QualityInspectionRecordDto>>.Fail("请求数据不能为空"));
        var result = await _service.BatchCreateAsync(requests);
        return Ok(ApiResponse<List<QualityInspectionRecordDto>>.Ok(result, "批量创建成功"));
    }

    /// <summary>
    /// 获取筛选上下文（各列的 DISTINCT 值）
    /// </summary>
    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _service.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 根据生产批号调取批次关联信息
    /// </summary>
    [HttpGet("lookup-batch")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<BatchLookupResultDto?>>> LookupBatch(
        [FromQuery] string batchNo)
    {
        if (string.IsNullOrWhiteSpace(batchNo))
            return Ok(ApiResponse<BatchLookupResultDto?>.Ok(null, "查询成功"));
        var result = await _service.LookupBatchAsync(batchNo);
        return Ok(ApiResponse<BatchLookupResultDto?>.Ok(result, "查询成功"));
    }

    /// <summary>批量打印选中记录（PDF 文件）</summary>
    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<IActionResult> PrintBatchFile([FromBody] QualityInspectionRecordPrintBatchRequest request)
    {
        if (request.Ids.Length == 0)
            return BadRequest(ApiResponse<object>.Fail("请至少选择一条记录"));
        var pdfBytes = await _service.PrintBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "检验记录-选中.pdf");
    }

    /// <summary>单据式打印选中记录（A4 竖版每条一页，含检验照片）</summary>
    [HttpPost("print-selected-doc-file")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<IActionResult> PrintSelectedDocFile([FromBody] QualityInspectionRecordPrintBatchRequest request)
    {
        if (request.Ids.Length == 0)
            return BadRequest(ApiResponse<object>.Fail("请至少选择一条记录"));
        var pdfBytes = await _service.PrintSelectedDocAsync(request.Ids);
        return File(pdfBytes, "application/pdf", $"检验记录_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
    }

    // ========== 照片附件 ==========

    /// <summary>查询某条记录的照片列表</summary>
    [HttpGet("{id}/attachments")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<List<QualityInspectionRecordAttachmentDto>>>> GetAttachments(int id)
    {
        var result = await _service.GetAttachmentsAsync(id);
        return Ok(ApiResponse<List<QualityInspectionRecordAttachmentDto>>.Ok(result));
    }

    /// <summary>上传照片（单条上限 4 张，超限返回业务错误）</summary>
    [HttpPost("{id}/attachments")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<QualityInspectionRecordAttachmentDto>>> UploadAttachment(
        int id, [FromForm] IFormFile? file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(ApiResponse<QualityInspectionRecordAttachmentDto>.Fail("请选择要上传的图片"));

        await using var stream = file.OpenReadStream();
        var result = await _service.AddAttachmentAsync(id, stream, file.FileName, file.ContentType);
        return Ok(ApiResponse<QualityInspectionRecordAttachmentDto>.Ok(result, "上传成功"));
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
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse>> DeleteAttachment(int id, int attachmentId)
    {
        await _service.DeleteAttachmentAsync(id, attachmentId);
        return Ok(ApiResponse.Ok("照片已删除"));
    }
}
