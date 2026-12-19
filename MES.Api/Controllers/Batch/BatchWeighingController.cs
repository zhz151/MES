using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Order;
using MES.Core.Interfaces.Batch;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Batch;

/// <summary>
/// 轧拉坯称重控制器（变形工段前的人工称重记录）
/// </summary>
[ApiController]
[Route("api/batch-weighing")]
[Authorize]
public class BatchWeighingController : ControllerBase
{
    private readonly IBatchWeighingService _service;

    public BatchWeighingController(IBatchWeighingService service)
    {
        _service = service;
    }

    /// <summary>
    /// 跨批次分页查询轧拉坯称重记录
    /// </summary>
    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<PagedResult<BatchWeighingDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] DateTime? weighDateFrom = null,
        [FromQuery] DateTime? weighDateTo = null,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        var query = new QueryParams
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = sortBy ?? "createdtime",
            IsDescending = isDescending,
            WeighDateFrom = weighDateFrom,
            WeighDateTo = weighDateTo
        };
        if (!string.IsNullOrEmpty(filters))
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        var result = await _service.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<BatchWeighingDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 按生产批号取新建页联动信息（批次填充字段 + 该批次全部可选生产模式）
    /// </summary>
    /// <remarks>扫码报工（轧拉坯称重）与新建页共用；与其余 8 类扫码提交一致，仅需登录。</remarks>
    [HttpGet("batch-info")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<BatchWeighingBatchInfoDto>>> GetBatchInfo(
        [FromQuery] string productionBatchNo)
    {
        if (string.IsNullOrWhiteSpace(productionBatchNo))
            return BadRequest(ApiResponse<BatchWeighingBatchInfoDto>.Fail("生产批号不能为空"));
        var result = await _service.GetBatchInfoAsync(productionBatchNo);
        return Ok(ApiResponse<BatchWeighingBatchInfoDto>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 按生产批号取该批次全部称重记录（委外新建页自动填充用）
    /// </summary>
    /// <remarks>扫码页委外发出（称重预填）与新建页共用；与扫码链其余读端点一致，仅需登录。</remarks>
    [HttpGet("by-batch/{productionBatchNo}")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<BatchWeighingDto>>>> GetByBatchNo(string productionBatchNo)
    {
        if (string.IsNullOrWhiteSpace(productionBatchNo))
            return BadRequest(ApiResponse<List<BatchWeighingDto>>.Fail("生产批号不能为空"));
        var result = await _service.GetByBatchNoAsync(productionBatchNo);
        return Ok(ApiResponse<List<BatchWeighingDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 创建轧拉坯称重（单条，保留兼容）
    /// </summary>
    /// <remarks>扫码报工（轧拉坯称重）与新建页共用；与其余 8 类扫码提交一致，仅需登录。</remarks>
    [HttpPost]
    [Authorize]
    public async Task<ActionResult<ApiResponse<BatchWeighingDto>>> Create([FromBody] CreateBatchWeighingRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<BatchWeighingDto>.Fail("请求参数无效"));
        var result = await _service.CreateAsync(request);
        return Ok(ApiResponse<BatchWeighingDto>.Ok(result, "创建成功"));
    }

    /// <summary>
    /// 批量创建轧拉坯称重（列表式录入页一次提交多行）
    /// </summary>
    [HttpPost("batch")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    public async Task<ActionResult<ApiResponse<List<BatchWeighingDto>>>> CreateMany([FromBody] CreateBatchWeighingsRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<List<BatchWeighingDto>>.Fail("请求参数无效"));
        var result = await _service.CreateManyAsync(request);
        return Ok(ApiResponse<List<BatchWeighingDto>>.Ok(result, $"已创建 {result.Count} 条称重记录"));
    }

    /// <summary>
    /// 更新轧拉坯称重（内联编辑）
    /// </summary>
    [HttpPut("{id}")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    public async Task<ActionResult<ApiResponse<BatchWeighingDto>>> Update(int id, [FromBody] UpdateBatchWeighingRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<BatchWeighingDto>.Fail("请求参数无效"));
        var result = await _service.UpdateAsync(id, request);
        return Ok(ApiResponse<BatchWeighingDto>.Ok(result, "更新成功"));
    }

    /// <summary>
    /// 删除轧拉坯称重
    /// </summary>
    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.BatchDelete)]
    public async Task<ActionResult<ApiResponse>> Delete(int id)
    {
        await _service.DeleteAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    /// <summary>取照片列表</summary>
    [HttpGet("{id}/attachments")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<BatchWeighingAttachmentDto>>>> GetAttachments(int id)
    {
        var result = await _service.GetAttachmentsAsync(id);
        return Ok(ApiResponse<List<BatchWeighingAttachmentDto>>.Ok(result));
    }

    /// <summary>上传照片（单条上限 4 张，超限返回业务错误）</summary>
    [HttpPost("{id}/attachments")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<BatchWeighingAttachmentDto>>> UploadAttachment(
        int id, [FromForm] IFormFile? file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(ApiResponse<BatchWeighingAttachmentDto>.Fail("请选择要上传的图片"));

        await using var stream = file.OpenReadStream();
        var result = await _service.AddAttachmentAsync(id, stream, file.FileName, file.ContentType);
        return Ok(ApiResponse<BatchWeighingAttachmentDto>.Ok(result, "上传成功"));
    }

    /// <summary>读取照片内容</summary>
    [HttpGet("{id}/attachments/{attachmentId}/file")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<IActionResult> GetAttachmentFile(int id, int attachmentId)
    {
        var content = await _service.GetAttachmentContentAsync(id, attachmentId);
        if (content == null) return NotFound();
        return File(content.Content, content.ContentType, enableRangeProcessing: true);
    }

    /// <summary>删除照片（同时删除磁盘文件）</summary>
    [HttpDelete("{id}/attachments/{attachmentId}")]
    [Authorize(Roles = Roles.Policies.BatchDelete)]
    public async Task<ActionResult<ApiResponse>> DeleteAttachment(int id, int attachmentId)
    {
        await _service.DeleteAttachmentAsync(id, attachmentId);
        return Ok(ApiResponse.Ok("照片已删除"));
    }

    // ========== 打印 ==========

    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<IActionResult> PrintBatchFile([FromBody] OrderPrintBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "轧拉坯称重列表.pdf");
    }
}
