using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Core.DTOs.Equipment;
using MES.Core.Interfaces.Equipment;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Equipment;

/// <summary>
/// 维修工单控制器。
///
/// <b>授权口径（2026-12-22 对齐「扫码报工」）</b>：
/// 扫码侧（页面 /repair-execute）仅需登录，其实际调用的端点保持 <c>[Authorize]</c> 不带角色档：
/// 新建、开始/完成维修、按设备查待修单、报修照片查看/上传/删除。
/// 设备管理域内端点（列表/详情/筛选/打印/编辑/删除/批量新建/维修提醒汇总）按 Equipment 三档控制，
/// 与「生产执行→生产记录」同口径（页面 /repair-orders = EquipmentView、/repair-orders/create = EquipmentEdit）。
///
/// ⚠️ 设备域其余部分仍受角色档控制：设备台账/保养工单/点检记录（EquipmentController 等）。
/// 建单页所需的设备下拉走 <c>GET api/equipment/options</c>（仅登录、精简字段），
/// <c>GET api/equipment/all</c> 保持 EquipmentView 不得顺手放宽。
/// </summary>
[ApiController]
[Route("api/repair-order")]
[Authorize]
public class RepairOrderController : ControllerBase
{
    private readonly IRepairOrderService _service;

    public RepairOrderController(IRepairOrderService service)
    {
        _service = service;
    }

    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.EquipmentView)]
    public async Task<ActionResult<ApiResponse<PagedResult<RepairOrderListDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        var query = new RepairOrderQueryParams
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = string.IsNullOrEmpty(sortBy) ? "ReportTime" : sortBy,
            IsDescending = isDescending
        };
        if (!string.IsNullOrEmpty(filters))
        {
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        }
        var result = await _service.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<RepairOrderListDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("{id}")]
    [Authorize(Roles = Roles.Policies.EquipmentView)]
    public async Task<ActionResult<ApiResponse<RepairOrderListDto>>> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        return Ok(ApiResponse<RepairOrderListDto>.Ok(result, "查询成功"));
    }

    [HttpPost]
    [Authorize]
    public async Task<ActionResult<ApiResponse<RepairOrderListDto>>> Create([FromBody] CreateRepairOrderRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<RepairOrderListDto>.Fail("请求参数无效"));
        var result = await _service.CreateAsync(request);
        return Ok(ApiResponse<RepairOrderListDto>.Ok(result, "报修成功"));
    }

    [HttpPost("batch")]
    [Authorize(Roles = Roles.Policies.EquipmentEdit)]
    public async Task<ActionResult<ApiResponse<List<RepairOrderListDto>>>> CreateBatch([FromBody] List<CreateRepairOrderRequest> requests)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<List<RepairOrderListDto>>.Fail("请求参数无效"));
        if (requests.Count == 0)
            return BadRequest(ApiResponse<List<RepairOrderListDto>>.Fail("请求列表不能为空"));
        var result = await _service.CreateBatchAsync(requests);
        return Ok(ApiResponse<List<RepairOrderListDto>>.Ok(result, "批量创建成功"));
    }

    [HttpPut("{id}")]
    [Authorize(Roles = Roles.Policies.EquipmentEdit)]
    public async Task<ActionResult<ApiResponse<RepairOrderListDto>>> Update(int id, [FromBody] UpdateRepairOrderRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<RepairOrderListDto>.Fail("请求参数无效"));
        var result = await _service.UpdateAsync(id, request);
        return Ok(ApiResponse<RepairOrderListDto>.Ok(result, "更新成功"));
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.EquipmentDelete)]
    public async Task<ActionResult<ApiResponse>> Delete(int id)
    {
        await _service.DeleteAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.EquipmentView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _service.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 批量打印维修工单（直接返回 PDF 文件）
    /// </summary>
    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.EquipmentView)]
    public async Task<IActionResult> PrintBatchFile([FromBody] RepairOrderPrintBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "维修记录打印.pdf");
    }

    /// <summary>
    /// 获取指定设备的待处理维修工单
    /// </summary>
    [HttpGet("by-equipment/{equipmentId}")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<RepairOrderListDto>>>> GetPendingByEquipment(int equipmentId)
    {
        var result = await _service.GetPendingByEquipmentAsync(equipmentId);
        return Ok(ApiResponse<List<RepairOrderListDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 设备台账维修提醒汇总（待维修 + 维修中，分组各取前 take 条）
    /// </summary>
    [HttpGet("open-summary")]
    [Authorize(Roles = Roles.Policies.EquipmentView)]
    public async Task<ActionResult<ApiResponse<OpenRepairSummaryDto>>> GetOpenRepairSummary([FromQuery] int take = 5)
    {
        if (take < 1) take = 1;
        if (take > 50) take = 50;
        var result = await _service.GetOpenRepairSummaryAsync(take);
        return Ok(ApiResponse<OpenRepairSummaryDto>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 开始维修
    /// </summary>
    [HttpPut("{id}/start")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<RepairOrderListDto>>> StartRepair(int id, [FromBody] StartRepairRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<RepairOrderListDto>.Fail("请求参数无效"));
        var result = await _service.StartRepairAsync(id, request);
        return Ok(ApiResponse<RepairOrderListDto>.Ok(result, "开始维修成功"));
    }

    /// <summary>
    /// 完成维修
    /// </summary>
    [HttpPut("{id}/complete")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<RepairOrderListDto>>> CompleteRepair(int id, [FromBody] CompleteRepairRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<RepairOrderListDto>.Fail("请求参数无效"));
        var result = await _service.CompleteRepairAsync(id, request);
        return Ok(ApiResponse<RepairOrderListDto>.Ok(result, "维修完成"));
    }

    // ========== 报修照片附件（2026-12-12，每条维修单最多 4 张，全部仅需登录） ==========

    /// <summary>查询某条维修记录的照片列表</summary>
    [HttpGet("{id}/attachments")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<RepairOrderAttachmentDto>>>> GetAttachments(int id)
    {
        var result = await _service.GetAttachmentsAsync(id);
        return Ok(ApiResponse<List<RepairOrderAttachmentDto>>.Ok(result));
    }

    /// <summary>上传报修照片（单条上限 4 张，超限返回业务错误）</summary>
    [HttpPost("{id}/attachments")]
    [Authorize]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<RepairOrderAttachmentDto>>> UploadAttachment(
        int id, [FromForm] IFormFile? file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(ApiResponse<RepairOrderAttachmentDto>.Fail("请选择要上传的图片"));

        await using var stream = file.OpenReadStream();
        var result = await _service.AddAttachmentAsync(id, stream, file.FileName, file.ContentType);
        return Ok(ApiResponse<RepairOrderAttachmentDto>.Ok(result, "上传成功"));
    }

    /// <summary>读取照片内容</summary>
    [HttpGet("{id}/attachments/{attachmentId}/file")]
    [Authorize]
    public async Task<IActionResult> GetAttachmentFile(int id, int attachmentId)
    {
        var content = await _service.GetAttachmentContentAsync(id, attachmentId);
        if (content == null) return NotFound();
        return File(content.Content, content.ContentType, enableRangeProcessing: true);
    }

    /// <summary>删除照片（同时删除磁盘文件）</summary>
    [HttpDelete("{id}/attachments/{attachmentId}")]
    [Authorize]
    public async Task<ActionResult<ApiResponse>> DeleteAttachment(int id, int attachmentId)
    {
        await _service.DeleteAttachmentAsync(id, attachmentId);
        return Ok(ApiResponse.Ok("照片已删除"));
    }
}
