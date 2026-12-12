using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Quality;
using MES.Core.Interfaces.Quality;
using MES.Core.Models;

namespace MES.Api.Controllers.Quality;

/// <summary>
/// 扫码链成品包装端点 — 现场「成品包装」报工入口。
///
/// <b>仅需登录（[Authorize]），不带质量角色档</b>：成品包装由生产现场任意登录员工发起；
/// 主数据的查看/编辑仍走 api/finished-packaging 的质量角色档。
/// 复用 IFinishedPackagingService（带出填充组 / 定尺候选 / 炉号校验 / 创建 / 附件上传）。
/// </summary>
[Route("api/scan-finished-packaging")]
[ApiController]
[Authorize]
public class ScanFinishedPackagingController : ControllerBase
{
    private readonly IFinishedPackagingService _service;

    public ScanFinishedPackagingController(IFinishedPackagingService service)
    {
        _service = service;
    }

    /// <summary>按生产批号带出填充组字段 + 定尺长度候选</summary>
    [HttpGet("batch-fill")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<FinishedPackagingBatchFillDto>>> GetBatchFill(
        [FromQuery] string productionBatchNo)
    {
        var result = await _service.GetBatchFillAsync(productionBatchNo ?? "");
        if (result == null)
            return NotFound(ApiResponse<FinishedPackagingBatchFillDto>.Fail("生产批号不存在"));
        return Ok(ApiResponse<FinishedPackagingBatchFillDto>.Ok(result));
    }

    /// <summary>附加批次候选：同工单号下其它生产批次（排除主批号）</summary>
    [HttpGet("batch-options")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<FinishedPackagingBatchOptionDto>>>> GetBatchOptions(
        [FromQuery] string? workOrderNo = null, [FromQuery] string? excludeBatchNo = null)
    {
        var result = await _service.GetBatchOptionsAsync(workOrderNo ?? "", excludeBatchNo);
        return Ok(ApiResponse<List<FinishedPackagingBatchOptionDto>>.Ok(result));
    }

    /// <summary>炉号校验（单包）：返回问题列表；前端据结果弹确认框，确认后以 ForceSubmit=true 重提</summary>
    [HttpPost("heat-no-check")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<FinishedPackagingHeatNoIssueDto>>>> CheckHeatNos(
        [FromBody] FinishedPackagingHeatNoCheckRequest request)
    {
        var issues = await _service.ValidateHeatNosAsync(request ?? new FinishedPackagingHeatNoCheckRequest());
        return Ok(ApiResponse<List<FinishedPackagingHeatNoIssueDto>>.Ok(issues));
    }

    /// <summary>扫码新建一条成品包装记录（一包）</summary>
    [HttpPost]
    [Authorize]
    public async Task<ActionResult<ApiResponse<FinishedPackagingDto>>> Create(
        [FromBody] CreateFinishedPackagingRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ApiResponse<FinishedPackagingDto>.Fail("请求参数无效"));
        var result = await _service.CreateAsync(request);
        return Ok(ApiResponse<FinishedPackagingDto>.Ok(result, "成品包装已提交"));
    }

    /// <summary>上传成品包装照片（单条上限 4 张，超限返回业务错误）</summary>
    [HttpPost("{id:int}/attachments")]
    [Authorize]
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
}
