using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.Quality;
using MES.Core.Interfaces.Quality;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Quality;

/// <summary>
/// 轧拉首检控制器 — 冷轧/冷拔刚开始操作时操作人自检记录（含首检照片）
/// </summary>
[Route("api/cold-roll-draw-first-inspection")]
[ApiController]
[Authorize]
public class ColdRollDrawFirstInspectionController : ControllerBase
{
    private readonly IColdRollDrawFirstInspectionService _service;

    public ColdRollDrawFirstInspectionController(IColdRollDrawFirstInspectionService service)
    {
        _service = service;
    }

    /// <summary>分页查询</summary>
    [HttpGet("all")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<PagedResult<ColdRollDrawFirstInspectionDto>>>> GetAll(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] string? filters = null,
        [FromQuery] DateTime? reportDateFrom = null,
        [FromQuery] DateTime? reportDateTo = null)
    {
        var query = new QueryParams
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = sortBy ?? "inspectiontime",
            IsDescending = isDescending,
            ReportDateFrom = reportDateFrom,
            ReportDateTo = reportDateTo
        };
        if (!string.IsNullOrEmpty(filters))
        {
            try
            {
                query.Filters = System.Text.Json.JsonSerializer.Deserialize<List<FilterDescriptor>>(
                    filters, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch { }
        }
        var result = await _service.GetAllAsync(query);
        return Ok(ApiResponse<PagedResult<ColdRollDrawFirstInspectionDto>>.Ok(result));
    }

    /// <summary>获取详情（含附件列表）</summary>
    [HttpGet("{id}")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<ColdRollDrawFirstInspectionDto>>> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        if (result == null)
            return NotFound(ApiResponse<ColdRollDrawFirstInspectionDto>.Fail("轧拉首检记录不存在"));
        return Ok(ApiResponse<ColdRollDrawFirstInspectionDto>.Ok(result));
    }

    /// <summary>创建</summary>
    [HttpPost]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse<ColdRollDrawFirstInspectionDto>>> Create(
        [FromBody] CreateColdRollDrawFirstInspectionRequest request)
    {
        var result = await _service.CreateAsync(request);
        return Ok(ApiResponse<ColdRollDrawFirstInspectionDto>.Ok(result, "创建成功"));
    }

    /// <summary>更新</summary>
    [HttpPut("{id}")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse<ColdRollDrawFirstInspectionDto>>> Update(
        int id, [FromBody] UpdateColdRollDrawFirstInspectionRequest request)
    {
        var result = await _service.UpdateAsync(id, request);
        return Ok(ApiResponse<ColdRollDrawFirstInspectionDto>.Ok(result, "更新成功"));
    }

    /// <summary>删除</summary>
    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.QualityDelete)]
    public async Task<ActionResult<ApiResponse>> Delete(int id)
    {
        await _service.DeleteAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    /// <summary>各列去重值，用于 ExcelFilter 下拉</summary>
    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _service.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result));
    }

    /// <summary>按生产批号调取批次信息（工单号/工厂牌号/生产模式）</summary>
    [HttpGet("lookup-batch")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<ColdRollDrawFirstInspectionLookupResultDto?>>> LookupBatch(
        [FromQuery] string batchNo)
    {
        var result = await _service.LookupBatchAsync(batchNo);
        return Ok(ApiResponse<ColdRollDrawFirstInspectionLookupResultDto?>.Ok(result));
    }

    /// <summary>设备轧拉看板（设备台账冷轧/冷拔设备 × 窗口内最新扫码首检/扫码报工记录；窗口取配置；仅需登录，全部角色可见）</summary>
    [HttpGet("equipment-board")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<ColdRollDrawEquipmentBoardDto>>>> GetEquipmentBoard()
    {
        var result = await _service.GetEquipmentBoardAsync();
        return Ok(ApiResponse<List<ColdRollDrawEquipmentBoardDto>>.Ok(result));
    }

    // ========== 附件 ==========

    /// <summary>查询附件列表</summary>
    [HttpGet("{id}/attachments")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<ActionResult<ApiResponse<List<ColdRollDrawFirstInspectionAttachmentDto>>>> GetAttachments(int id)
    {
        var result = await _service.GetAttachmentsAsync(id);
        return Ok(ApiResponse<List<ColdRollDrawFirstInspectionAttachmentDto>>.Ok(result));
    }

    /// <summary>上传附件</summary>
    [HttpPost("{id}/attachments")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<ColdRollDrawFirstInspectionAttachmentDto>>> UploadAttachment(
        int id, [FromForm] IFormFile? file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(ApiResponse<ColdRollDrawFirstInspectionAttachmentDto>.Fail("请选择要上传的图片"));

        await using var stream = file.OpenReadStream();
        var result = await _service.AddAttachmentAsync(id, stream, file.FileName, file.ContentType);
        return Ok(ApiResponse<ColdRollDrawFirstInspectionAttachmentDto>.Ok(result, "上传成功"));
    }

    /// <summary>读取附件内容</summary>
    [HttpGet("{id}/attachments/{attachmentId}/file")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<IActionResult> GetAttachmentFile(int id, int attachmentId)
    {
        var content = await _service.GetAttachmentContentAsync(id, attachmentId);
        if (content == null) return NotFound();
        return File(content.Content, content.ContentType, enableRangeProcessing: true);
    }

    /// <summary>删除附件（同时删除磁盘文件）</summary>
    [HttpDelete("{id}/attachments/{attachmentId}")]
    [Authorize(Roles = Roles.Policies.QualityEdit)]
    public async Task<ActionResult<ApiResponse>> DeleteAttachment(int id, int attachmentId)
    {
        await _service.DeleteAttachmentAsync(id, attachmentId);
        return Ok(ApiResponse.Ok("附件已删除"));
    }

    // ========== 打印 ==========

    /// <summary>打印单条轧拉首检（生成 PDF，含首检照片）</summary>
    [HttpPost("{id}/print-file")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<IActionResult> PrintFile(int id)
    {
        var pdf = await _service.GetPrintPdfAsync(id);
        return File(pdf, "application/pdf", $"轧拉首检_SJ{id:D4}_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
    }

    /// <summary>批量打印轧拉首检列表（生成 PDF）</summary>
    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.QualityView)]
    public async Task<IActionResult> PrintBatchFile([FromBody] OrderPrintBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "轧拉首检.pdf");
    }
}
