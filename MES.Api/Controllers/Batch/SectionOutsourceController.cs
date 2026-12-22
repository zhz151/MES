using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Shared.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.Interfaces.Batch;

namespace MES.Api.Controllers.Batch;

/// <summary>
/// 工段委外控制器（委外发出 + 委外回收）
/// </summary>
[ApiController]
[Route("api/section-outsource")]
[Authorize]
public class SectionOutsourceController : ControllerBase
{
    private readonly ISectionOutsourceService _service;
    private readonly ISectionOutsourcePendingQueryService _pendingQuery;

    public SectionOutsourceController(
        ISectionOutsourceService service,
        ISectionOutsourcePendingQueryService pendingQuery)
    {
        _service = service;
        _pendingQuery = pendingQuery;
    }

    // ========== 工段委外 ==========

    /// <summary>
    /// 根据ID列表获取委外记录（用于批量回收）
    /// </summary>
    [HttpGet("by-ids")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<SectionOutsourceDto>>>> GetByIds(
        [FromQuery] string ids)
    {
        if (string.IsNullOrWhiteSpace(ids))
            return BadRequest(ApiResponse<List<SectionOutsourceDto>>.Fail("ids参数不能为空"));
        var result = await _service.GetByIdsAsync(ids);
        return Ok(ApiResponse<List<SectionOutsourceDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 跨批次分页查询委外发出记录
    /// </summary>
    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<PagedResult<SectionOutsourceDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] DateTime? sendOutDateFrom = null,
        [FromQuery] DateTime? sendOutDateTo = null,
        [FromQuery] DateTime? actualRecoveryDateFrom = null,
        [FromQuery] DateTime? actualRecoveryDateTo = null,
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
            SendOutDateFrom = sendOutDateFrom,
            SendOutDateTo = sendOutDateTo,
            ActualRecoveryDateFrom = actualRecoveryDateFrom,
            ActualRecoveryDateTo = actualRecoveryDateTo
        };
        if (!string.IsNullOrEmpty(filters))
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        var result = await _service.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<SectionOutsourceDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 创建委外发出
    /// </summary>
    [HttpPost]
    [Authorize]
    public async Task<ActionResult<ApiResponse<SectionOutsourceDto>>> Create([FromBody] CreateSectionOutsourceRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<SectionOutsourceDto>.Fail("请求参数无效"));
        var result = await _service.CreateAsync(request);
        return Ok(ApiResponse<SectionOutsourceDto>.Ok(result, "创建成功"));
    }

    /// <summary>
    /// 批量创建委外发出
    /// </summary>
    [HttpPost("batch")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<SectionOutsourceDto>>>> BatchCreate(
        [FromBody] List<CreateSectionOutsourceRequest> requests)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<List<SectionOutsourceDto>>.Fail("请求参数无效"));
        if (requests.Count == 0)
            return BadRequest(ApiResponse<List<SectionOutsourceDto>>.Fail("请求列表不能为空"));
        var result = await _service.BatchCreateAsync(requests);
        return Ok(ApiResponse<List<SectionOutsourceDto>>.Ok(result, "批量创建成功"));
    }

    /// <summary>
    /// 更新委外发出（内联编辑）
    /// </summary>
    [HttpPut("{id}")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    public async Task<ActionResult<ApiResponse<SectionOutsourceDto>>> Update(int id, [FromBody] UpdateSectionOutsourceRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<SectionOutsourceDto>.Fail("请求参数无效"));
        var result = await _service.UpdateAsync(id, request);
        return Ok(ApiResponse<SectionOutsourceDto>.Ok(result, "更新成功"));
    }

    /// <summary>
    /// 删除委外发出
    /// </summary>
    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.BatchDelete)]
    public async Task<ActionResult<ApiResponse>> Delete(int id)
    {
        await _service.DeleteAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    // ========== 委外回收 ==========

    /// <summary>
    /// 跨批次分页查询回收记录
    /// </summary>
    [HttpGet("recoveries/list")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<PagedResult<OutsourceRecoveryDto>>>> GetRecoveriesPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] DateTime? recoveryDateFrom = null,
        [FromQuery] DateTime? recoveryDateTo = null,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        var query = new QueryParams
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = sortBy ?? "recoverydate",
            IsDescending = isDescending,
            RecoveryDateFrom = recoveryDateFrom,
            RecoveryDateTo = recoveryDateTo
        };
        if (!string.IsNullOrEmpty(filters))
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        var result = await _service.GetRecoveriesPagedAsync(query);
        return Ok(ApiResponse<PagedResult<OutsourceRecoveryDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 创建委外回收
    /// </summary>
    [HttpPost("recovery")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<OutsourceRecoveryDto>>> CreateRecovery(
        [FromBody] CreateOutsourceRecoveryRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<OutsourceRecoveryDto>.Fail("请求参数无效"));
        var result = await _service.CreateRecoveryAsync(request);
        return Ok(ApiResponse<OutsourceRecoveryDto>.Ok(result, "创建成功"));
    }

    /// <summary>
    /// 批量创建委外回收
    /// </summary>
    [HttpPost("recoveries/batch")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<OutsourceRecoveryDto>>>> BatchCreateRecoveries(
        [FromBody] List<CreateOutsourceRecoveryRequest> requests)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<List<OutsourceRecoveryDto>>.Fail("请求参数无效"));
        if (requests.Count == 0)
            return BadRequest(ApiResponse<List<OutsourceRecoveryDto>>.Fail("请求列表不能为空"));
        var result = await _service.BatchCreateRecoveriesAsync(requests);
        return Ok(ApiResponse<List<OutsourceRecoveryDto>>.Ok(result, "批量创建成功"));
    }

    /// <summary>
    /// 更新委外回收
    /// </summary>
    [HttpPut("recovery/{id}")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    public async Task<ActionResult<ApiResponse<OutsourceRecoveryDto>>> UpdateRecovery(int id, [FromBody] UpdateOutsourceRecoveryRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<OutsourceRecoveryDto>.Fail("请求参数无效"));
        var result = await _service.UpdateRecoveryAsync(id, request);
        return Ok(ApiResponse<OutsourceRecoveryDto>.Ok(result, "更新成功"));
    }

    /// <summary>
    /// 删除委外回收
    /// </summary>
    [HttpDelete("recovery/{id}")]
    [Authorize(Roles = Roles.Policies.BatchDelete)]
    public async Task<ActionResult<ApiResponse>> DeleteRecovery(int id)
    {
        await _service.DeleteRecoveryAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    // ========== 打印 ==========

    [HttpPost("print-selected-file")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<IActionResult> PrintSelectedFile([FromBody] SectionOutsourcePrintBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "委外发出打印.pdf");
    }

    [HttpPost("recoveries/print-selected-file")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<IActionResult> PrintRecoverySelectedFile([FromBody] RecoveryPrintBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintRecoveryBatchAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "委外回收打印.pdf");
    }

    // ========== 筛选上下文 ==========

    /// <summary>
    /// 获取委外回收筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    [HttpGet("recoveries/filter-contexts")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetRecoveryFilterContexts()
    {
        var result = await _service.GetOutsourceRecoveryFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result));
    }

    /// <summary>
    /// 根据生产批号和工段名查询待回收的委外记录
    /// </summary>
    [HttpGet("pending-by-batch")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<SectionOutsourceDto>>>> GetPendingByBatch(
        [FromQuery] string batchNo, [FromQuery] string? sectionName)
    {
        if (string.IsNullOrWhiteSpace(batchNo))
            return BadRequest(ApiResponse<List<SectionOutsourceDto>>.Fail("生产批号不能为空"));
        var result = await _service.GetPendingByBatchAsync(batchNo, sectionName);
        return Ok(ApiResponse<List<SectionOutsourceDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 查询存在「部分回收」缺口的委外记录的生产批次清单（去重），供前端显示不可消除通知
    /// </summary>
    [HttpGet("partial-recovery-alerts")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<PartialRecoveryAlertDto>>>> GetPartialRecoveryAlerts()
    {
        var result = await _service.GetPartialRecoveryAlertsAsync();
        return Ok(ApiResponse<List<PartialRecoveryAlertDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 查询存在「异常回收」（已回收但正常回收重量不足阈值）委外记录的生产批次清单（去重），供前端显示不可消除通知
    /// </summary>
    [HttpGet("abnormal-recovery-alerts")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<AbnormalRecoveryAlertDto>>>> GetAbnormalRecoveryAlerts()
    {
        var result = await _service.GetAbnormalRecoveryAlertsAsync();
        return Ok(ApiResponse<List<AbnormalRecoveryAlertDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 获取工段委外发出筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _service.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result));
    }

    // ========== 汇总 ==========

    /// <summary>
    /// 实时委外在产汇总：扁平 3 列（委外单位 / 工段 / 现在产(kg，前端 /1000 显示 t)），按工段规范序排序，含厂内车间，末行「合计」。
    /// 现在产口径对齐「月度委外数据」：当前未回收的委外发出记录发出重量。
    /// </summary>
    [HttpGet("pending-summary")]
    [Authorize(Roles = Roles.Policies.BatchPlanSummaryView)]
    public async Task<ActionResult<ApiResponse<SectionOutsourcePendingDto>>> GetPendingSummary()
    {
        var result = await _pendingQuery.GetPendingSummaryAsync();
        return Ok(ApiResponse<SectionOutsourcePendingDto>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 月度委外数据汇总（不含厂内单位）：发/回/退按 (委外单位 × 工段) 按月聚合 + 合计行
    /// </summary>
    [HttpGet("monthly-summary")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<SectionOutsourceMonthlyRowDto>>>> GetMonthlySummary()
    {
        var result = await _service.GetMonthlyOutsourceAsync();
        return Ok(ApiResponse<List<SectionOutsourceMonthlyRowDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 获取厂内单位集合（IsInternal=true 的委外单位，用于实时委外在产/月度委外数据过滤）
    /// </summary>
    [HttpGet("internal-vendors")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<string>>>> GetInternalVendors()
    {
        var result = await _service.GetInternalVendorsAsync();
        return Ok(ApiResponse<List<string>>.Ok(result, "查询成功"));
    }
}
