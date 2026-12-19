using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Shared.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.Interfaces.Batch;

namespace MES.Api.Controllers.Batch;

/// <summary>
/// 生产记录控制器（内部生产记录/工段委外/委外回收）
/// </summary>
[ApiController]
[Route("api/production-record")]
[Authorize]
public class ProductionRecordController : ControllerBase
{
    private readonly IProductionRecordService _service;

    public ProductionRecordController(IProductionRecordService service)
    {
        _service = service;
    }

    // ========== 内部生产记录 ==========

    /// <summary>
    /// 获取批次的生产记录列表（分页；固定 序号→执行日期 升序，不支持搜索/排序/筛选）
    /// </summary>
    [HttpGet("{batchId}/records")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<PagedResult<ProductionRecordDto>>>> GetProductionRecords(
        int batchId,
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20)
    {
        if (pageSize > 5000) pageSize = 5000;
        var result = await _service.GetProductionRecordsAsync(batchId, pageIndex, pageSize);
        return Ok(ApiResponse<PagedResult<ProductionRecordDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 创建内部生产记录
    /// </summary>
    [HttpPost("record")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<ProductionRecordDto>>> CreateProductionRecord(
        [FromBody] CreateProductionRecordRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<ProductionRecordDto>.Fail("请求参数无效"));
        var result = await _service.CreateProductionRecordAsync(request);
        return Ok(ApiResponse<ProductionRecordDto>.Ok(result, "创建成功"));
    }

    /// <summary>
    /// 批量创建内部生产记录
    /// </summary>
    [HttpPost("records/batch")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<ProductionRecordDto>>>> BatchCreateProductionRecords(
        [FromBody] List<CreateProductionRecordRequest> requests)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<List<ProductionRecordDto>>.Fail("请求参数无效"));
        if (requests.Count == 0)
            return BadRequest(ApiResponse<List<ProductionRecordDto>>.Fail("请求列表不能为空"));
        var result = await _service.BatchCreateProductionRecordsAsync(requests);
        return Ok(ApiResponse<List<ProductionRecordDto>>.Ok(result, "批量创建成功"));
    }

    /// <summary>
    /// 删除内部生产记录
    /// </summary>
    [HttpDelete("record/{id}")]
    [Authorize(Roles = Roles.Policies.BatchDelete)]
    public async Task<ActionResult<ApiResponse>> DeleteProductionRecord(int id)
    {
        await _service.DeleteProductionRecordAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    /// <summary>
    /// 更新内部生产记录
    /// </summary>
    [HttpPut("record/{id}")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    public async Task<ActionResult<ApiResponse<ProductionRecordDto>>> UpdateProductionRecord(
        int id, [FromBody] UpdateProductionRecordRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<ProductionRecordDto>.Fail("请求参数无效"));
        var result = await _service.UpdateProductionRecordAsync(id, request);
        return Ok(ApiResponse<ProductionRecordDto>.Ok(result, "更新成功"));
    }

    /// <summary>
    /// 「加工重量」自动填充取数：上一生产模式表检单位重量/合格重量、本批次最小合格重量、批次现有效原料重量
    /// </summary>
    [HttpGet("inspection-defaults")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<ProductionRecordInspectionDefaultsDto>>> GetInspectionDefaults(
        [FromQuery] int productionBatchId,
        [FromQuery] int processGroupId,
        [FromQuery] string? sectionName = null)
    {
        if (productionBatchId <= 0 || processGroupId <= 0)
            return BadRequest(ApiResponse<ProductionRecordInspectionDefaultsDto>.Fail("参数无效"));
        var result = await _service.GetInspectionDefaultsAsync(productionBatchId, processGroupId, sectionName);
        return Ok(ApiResponse<ProductionRecordInspectionDefaultsDto>.Ok(result));
    }

    /// <summary>
    /// 仅替换定尺切割明细（列表页子表弹窗专用；不触碰父记录其它字段）
    /// </summary>
    [HttpPut("record/{id}/cut-lines")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    public async Task<ActionResult<ApiResponse<ProductionRecordDto>>> UpdateCutLines(
        int id, [FromBody] List<SaveProductionRecordCutLineRequest> lines)
    {
        var result = await _service.UpdateCutLinesAsync(id, lines);
        return Ok(ApiResponse<ProductionRecordDto>.Ok(result, "更新成功"));
    }

    /// <summary>
    /// 取工单定尺长度集合（前端提交前做定尺长度归属工单判定用）
    /// </summary>
    [HttpGet("work-order-fixed-lengths")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<decimal>>>> GetWorkOrderFixedLengths([FromQuery] string workOrderNo)
    {
        var result = await _service.GetWorkOrderFixedLengthsAsync(workOrderNo ?? "");
        return Ok(ApiResponse<List<decimal>>.Ok(result));
    }

    // ========== 工段委外 ==========

    // ========== 跨批次查询（用于独立页面） ==========

    /// <summary>
    /// 跨批次查询所有内部生产记录（分页）
    /// </summary>
    [HttpGet("all/records")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<PagedResult<ProductionRecordDto>>>> GetAllProductionRecords(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] DateTime? execDateFrom = null,
        [FromQuery] DateTime? execDateTo = null,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        var query = new QueryParams { PageIndex = pageIndex, PageSize = pageSize, Keyword = keyword, SortBy = sortBy ?? "createdtime", IsDescending = isDescending, ExecDateFrom = execDateFrom, ExecDateTo = execDateTo };
        if (!string.IsNullOrEmpty(filters))
        {
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        }
        var result = await _service.GetAllProductionRecordsAsync(query);
        return Ok(ApiResponse<PagedResult<ProductionRecordDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 获取生产记录筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    [HttpGet("all/filter-contexts")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _service.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result));
    }

    /// <summary>
    /// 跨生产批号查询所有定尺切割明细（平铺，供「定尺数据」独立只读页面使用）
    /// </summary>
    [HttpGet("all/cut-lines")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<PagedResult<ProductionRecordCutLineListDto>>>> GetAllCutLines(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] DateTime? execDateFrom = null,
        [FromQuery] DateTime? execDateTo = null,
        [FromQuery] decimal? cutLengthFrom = null,
        [FromQuery] decimal? cutLengthTo = null,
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
            ExecDateFrom = execDateFrom,
            ExecDateTo = execDateTo,
            CutLengthFrom = cutLengthFrom,
            CutLengthTo = cutLengthTo
        };
        if (!string.IsNullOrEmpty(filters))
        {
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        }
        var result = await _service.GetAllCutLinesAsync(query);
        return Ok(ApiResponse<PagedResult<ProductionRecordCutLineListDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 获取定尺明细筛选上下文（各列去重值），用于「定尺数据」页 ExcelFilter 下拉选项
    /// </summary>
    [HttpGet("all/cut-lines/filter-contexts")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetCutLineFilterContexts()
    {
        var result = await _service.GetCutLineFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result));
    }

    /// <summary>
    /// 批量打印生产记录（直接返回 PDF 文件）
    /// </summary>
    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<IActionResult> PrintProductionRecordBatchFile([FromBody] ProductionRecordPrintBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));
        var pdfBytes = await _service.PrintProductionRecordBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "生产记录打印.pdf");
    }

    /// <summary>
    /// 批量打印定尺数据（勾选行，直接返回 PDF 文件）
    /// </summary>
    [HttpPost("print-cut-line-batch-file")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<IActionResult> PrintCutLineBatchFile([FromBody] ProductionRecordPrintBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));
        var pdfBytes = await _service.PrintCutLineBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "定尺数据.pdf");
    }

    // ========== 照片附件 ==========

    /// <summary>查询某条生产记录的照片列表</summary>
    [HttpGet("{id}/attachments")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<ProductionRecordAttachmentDto>>>> GetAttachments(int id)
    {
        var result = await _service.GetAttachmentsAsync(id);
        return Ok(ApiResponse<List<ProductionRecordAttachmentDto>>.Ok(result));
    }

    /// <summary>上传照片（单条上限 4 张，超限返回业务错误）</summary>
    [HttpPost("{id}/attachments")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<ProductionRecordAttachmentDto>>> UploadAttachment(
        int id, [FromForm] IFormFile? file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(ApiResponse<ProductionRecordAttachmentDto>.Fail("请选择要上传的图片"));

        await using var stream = file.OpenReadStream();
        var result = await _service.AddAttachmentAsync(id, stream, file.FileName, file.ContentType);
        return Ok(ApiResponse<ProductionRecordAttachmentDto>.Ok(result, "上传成功"));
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

}
