using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Quality;
using MES.Core.Enums;
using MES.Core.Interfaces.Quality;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Quality;

/// <summary>
/// 理化检验 / 炉号登记通用照片附件控制器（一张通用表覆盖 10 类记录）。
/// 路由首段为记录类型枚举名（QualityTestType），如 <c>api/quality-test-attachment/ChemicalAnalysis/12/attachments</c>。
/// </summary>
[ApiController]
[Route("api/quality-test-attachment")]
[Authorize]
public class QualityTestAttachmentController : ControllerBase
{
    private readonly IQualityTestAttachmentService _service;

    public QualityTestAttachmentController(IQualityTestAttachmentService service)
    {
        _service = service;
    }

    /// <summary>批量查询照片张数（列表页「照片(N)」用）</summary>
    [HttpGet("{testType}/counts")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<Dictionary<int, int>>>> GetCounts(
        QualityTestType testType, [FromQuery] int[] recordIds)
    {
        var result = await _service.GetAttachmentCountsAsync(testType, recordIds);
        return Ok(ApiResponse<Dictionary<int, int>>.Ok(result));
    }

    /// <summary>查询某条记录的照片列表</summary>
    [HttpGet("{testType}/{recordId}/attachments")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<List<QualityTestAttachmentDto>>>> GetAttachments(
        QualityTestType testType, int recordId)
    {
        var result = await _service.GetAttachmentsAsync(testType, recordId);
        return Ok(ApiResponse<List<QualityTestAttachmentDto>>.Ok(result));
    }

    /// <summary>上传照片（单条上限 4 张，超限返回业务错误）</summary>
    [HttpPost("{testType}/{recordId}/attachments")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<QualityTestAttachmentDto>>> UploadAttachment(
        QualityTestType testType, int recordId, [FromForm] IFormFile? file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(ApiResponse<QualityTestAttachmentDto>.Fail("请选择要上传的图片"));

        await using var stream = file.OpenReadStream();
        var result = await _service.AddAttachmentAsync(testType, recordId, stream, file.FileName, file.ContentType);
        return Ok(ApiResponse<QualityTestAttachmentDto>.Ok(result, "上传成功"));
    }

    /// <summary>读取照片内容</summary>
    [HttpGet("{testType}/{recordId}/attachments/{attachmentId}/file")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<IActionResult> GetAttachmentFile(
        QualityTestType testType, int recordId, int attachmentId)
    {
        var content = await _service.GetAttachmentContentAsync(testType, recordId, attachmentId);
        if (content == null) return NotFound();
        return File(content.Content, content.ContentType, enableRangeProcessing: true);
    }

    /// <summary>删除照片（同时删除磁盘文件）</summary>
    [HttpDelete("{testType}/{recordId}/attachments/{attachmentId}")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse>> DeleteAttachment(
        QualityTestType testType, int recordId, int attachmentId)
    {
        await _service.DeleteAttachmentAsync(testType, recordId, attachmentId);
        return Ok(ApiResponse.Ok("照片已删除"));
    }
}
