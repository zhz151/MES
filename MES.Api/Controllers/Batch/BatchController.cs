using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Core.Exceptions;
using MES.Shared.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Infrastructure;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Infrastructure;

namespace MES.Api.Controllers.Batch;

[ApiController]
[Route("api/batch")]
[Authorize]
public class BatchController : ControllerBase
{
    private readonly IBatchService _service;
    private readonly IProductionRecordService _productionRecordService;
    private readonly IOperationLogService _operationLogService;

    public BatchController(IBatchService service, IProductionRecordService productionRecordService, IOperationLogService operationLogService)
    {
        _service = service;
        _productionRecordService = productionRecordService;
        _operationLogService = operationLogService;
    }

    // ========== 批次 CRUD ==========

    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<PagedResult<ProductionBatchListDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] string? workOrderNo = null,
        [FromQuery] string? status = null,
        [FromQuery] string? tagNo = null,
        [FromQuery] string? batchNo = null,
        [FromQuery] DateTime? startDateFrom = null,
        [FromQuery] DateTime? startDateTo = null,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        var query = new BatchQueryParams
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = string.IsNullOrEmpty(sortBy) ? "CreatedTime" : sortBy,
            IsDescending = isDescending,
            WorkOrderNo = workOrderNo,
            Status = status,
            TagNo = tagNo,
            ProductionBatchNo = batchNo,
            StartDateFrom = startDateFrom,
            StartDateTo = startDateTo
        };
        if (!string.IsNullOrEmpty(filters))
        {
            try
            {
                var f = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (f != null && f.Count > 0) query.Filters = f;
            }
            catch { }
        }
        var result = await _service.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<ProductionBatchListDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("{id}")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<ProductionBatchDetailDto>>> GetById(int id)
    {
        try
        {
            var result = await _service.GetByIdAsync(id);
            return Ok(ApiResponse<ProductionBatchDetailDto>.Ok(result, "查询成功"));
        }
        catch (BusinessException ex)
        {
            return NotFound(ApiResponse<ProductionBatchDetailDto>.Fail(ex.Message));
        }
    }

    /// <summary>
    /// 按生产批号取批次（⚠️ 仅需登录、不带批次角色档，2026-09-14）：首页「生产批次进度查询」卡
    /// 需先由生产批号换出批次 Id，再调 {id}/tracking；首页只有 [Authorize]，挂 BatchView 会让无批次权限的用户 403。
    /// 注：按 Id 取详情 <see cref="GetById"/> 仍保持 BatchView 档，本端点仅因首页查号入口而放开。
    /// </summary>
    [HttpGet("by-batch-no/{batchNo}")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<ProductionBatchDetailDto>>> GetByBatchNo(string batchNo)
    {
        try
        {
            var result = await _service.GetByBatchNoAsync(batchNo);
            return Ok(ApiResponse<ProductionBatchDetailDto>.Ok(result, "查询成功"));
        }
        catch (BusinessException ex)
        {
            return NotFound(ApiResponse<ProductionBatchDetailDto>.Fail(ex.Message));
        }
    }

    /// <summary>
    /// 首页「生产批次进度查询」卡候选搜索：按生产批号归一化（去空格、去连字符、忽略大小写）后模糊匹配，
    /// 返回轻量候选列表（生产批号/工单号/创建时间）。
    /// ⚠️ 仅需登录、不带批次角色档（同 <see cref="GetByBatchNo"/>，首页人人可查）。
    /// 注：路由字面量段 search 优先于模板参数 {batchNo}。
    /// </summary>
    [HttpGet("by-batch-no/search")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<BatchProgressSearchItemDto>>>> SearchByBatchNo([FromQuery] string? keyword)
    {
        var result = await _service.SearchByBatchNoAsync(keyword ?? string.Empty);
        return Ok(ApiResponse<List<BatchProgressSearchItemDto>>.Ok(result));
    }

    [HttpPost]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    public async Task<ActionResult<ApiResponse<ProductionBatchListDto>>> Create([FromBody] CreateProductionBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<ProductionBatchListDto>.Fail("请求参数无效"));
        var result = await _service.CreateAsync(request);
        return Ok(ApiResponse<ProductionBatchListDto>.Ok(result, "创建成功"));
    }

    [HttpPut("{id}")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    public async Task<ActionResult<ApiResponse<ProductionBatchDetailDto>>> Update(int id, [FromBody] UpdateProductionBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<ProductionBatchDetailDto>.Fail("请求参数无效"));
        var result = await _service.UpdateAsync(id, request);
        return Ok(ApiResponse<ProductionBatchDetailDto>.Ok(result, "更新成功"));
    }

    [HttpPut("{id}/status")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    public async Task<ActionResult<ApiResponse>> UpdateStatus(int id, [FromBody] UpdateBatchStatusRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse.Fail("请求参数无效"));
        await _service.UpdateStatusAsync(id, request);
        return Ok(ApiResponse.Ok("状态更新成功"));
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.BatchDelete)]
    public async Task<ActionResult<ApiResponse>> Delete(int id)
    {
        await _service.DeleteAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    [HttpPost("{id}/save-all")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    public async Task<ActionResult<ApiResponse<SaveBatchResponse>>> SaveAll(int id, [FromBody] SaveBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<SaveBatchResponse>.Fail("请求参数无效"));
        var result = await _service.SaveAllAsync(id, request);
        var message = result.RequiresCleanupConfirm
            ? "待删除生产模式存在关联记录，请确认是否一并清理后保存"
            : "批量保存成功";
        return Ok(ApiResponse<SaveBatchResponse>.Ok(result, message));
    }

    // ========== 批次拆分（先拆再改） ==========

    /// <summary>
    /// 批次拆分：以原批次为基础创建新的子批次（不扣减原批次任何字段/量）
    /// </summary>
    [HttpPost("{id}/split")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    public async Task<ActionResult<ApiResponse<ProductionBatchListDto>>> Split(int id, [FromBody] SplitBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<ProductionBatchListDto>.Fail("请求参数无效"));
        var result = await _service.SplitBatchAsync(id, request);
        return Ok(ApiResponse<ProductionBatchListDto>.Ok(result, "拆分成功"));
    }

    /// <summary>
    /// 获取原批次下一个可用的拆分生产批号（原批号 + 单个大写字母）
    /// </summary>
    [HttpGet("{id}/split-next-no")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<string>>> GetNextSplitBatchNo(int id)
    {
        try
        {
            var result = await _service.GetNextSplitBatchNoAsync(id);
            return Ok(ApiResponse<string>.Ok(result, "查询成功"));
        }
        catch (BusinessException ex)
        {
            return BadRequest(ApiResponse<string>.Fail(ex.Message));
        }
    }

    /// <summary>
    /// 获取批次拆分通知（实时派生，不落库、不可手动消除）
    /// </summary>
    [HttpGet("split-alerts")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<SplitAlertDto>>>> GetSplitAlerts()
    {
        var result = await _service.GetSplitAlertsAsync();
        return Ok(ApiResponse<List<SplitAlertDto>>.Ok(result, "查询成功"));
    }

    // ========== 生产模式 ==========

    [HttpGet("{batchId}/records")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<ProcessGroupDto>>>> GetProcessGroups(int batchId)
    {
        var result = await _service.GetProcessGroupsAsync(batchId);
        return Ok(ApiResponse<List<ProcessGroupDto>>.Ok(result, "查询成功"));
    }

    [HttpPost("{batchId}/records")]
    [Authorize(Roles = Roles.Policies.BatchEdit)]
    public async Task<ActionResult<ApiResponse<ProcessGroupDto>>> AddProcessGroup(int batchId, [FromBody] CreateProcessGroupRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<ProcessGroupDto>.Fail("请求参数无效"));
        var result = await _service.AddProcessGroupAsync(batchId, request);
        return Ok(ApiResponse<ProcessGroupDto>.Ok(result, "添加生产模式成功"));
    }

    // ========== 查询 ==========

    [HttpGet("available-batches")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<AvailableBatchDto>>>> GetAvailableBatches()
    {
        var result = await _service.GetAvailableBatchesAsync();
        return Ok(ApiResponse<List<AvailableBatchDto>>.Ok(result, "查询成功"));
    }

    // ========== 复制上个生产模式 ==========

    [HttpGet("last-process-groups")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<CreateProcessGroupRequest>>>> GetLastBatchProcessGroups()
    {
        var result = await _service.GetLastBatchProcessGroupsAsync();
        return Ok(ApiResponse<List<CreateProcessGroupRequest>>.Ok(result, "查询成功"));
    }

    // ========== 编号生成 ==========

    [HttpGet("next-batch-no")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<string>>> GetNextBatchNo()
    {
        var result = await _service.GetNextBatchNoAsync();
        return Ok(ApiResponse<string>.Ok(result, "查询成功"));
    }

    // ========== 缺陷率预警 ==========

    [HttpGet("defect-rate-alerts")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<DefectRateBatchDto>>>> GetDefectRateAlerts()
    {
        var result = await _service.GetDefectRateAlertsAsync();
        return Ok(ApiResponse<List<DefectRateBatchDto>>.Ok(result, "查询成功"));
    }

    // ========== 工单号验证 ==========

    [HttpGet("verify-workorders")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<ProductionBatchWorkOrderMismatchDto>>>> VerifyWorkOrderNos()
    {
        var result = await _service.VerifyWorkOrderNosAsync();
        return Ok(ApiResponse<List<ProductionBatchWorkOrderMismatchDto>>.Ok(result, "验证完成"));
    }

    // ========== 批次跟踪可视化 ==========

    /// <summary>
    /// 批次执行进度（⚠️ 仅需登录、不带批次角色档，2026-09-14）：首页「生产批次进度查询」卡对所有登录用户开放。
    /// 页面侧入口仍受菜单门控（「生产执行」分组，2026-09-15 前名「批次管理」）约束。
    /// </summary>
    [HttpGet("{id}/tracking")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<BatchTrackingVisualDto>>> GetTrackingVisual(int id)
    {
        try
        {
            var result = await _productionRecordService.GetTrackingVisualAsync(id);
            return Ok(ApiResponse<BatchTrackingVisualDto>.Ok(result, "查询成功"));
        }
        catch (BusinessException ex)
        {
            return NotFound(ApiResponse<BatchTrackingVisualDto>.Fail(ex.Message));
        }
    }

    // ========== 相邻批次导航 ==========

    [HttpGet("{id}/adjacent")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<AdjacentBatchDto>>> GetAdjacentBatch(int id)
    {
        var result = await _service.GetAdjacentBatchAsync(id);
        return Ok(ApiResponse<AdjacentBatchDto>.Ok(result, "查询成功"));
    }

    // ========== 按生产批号调取生产模式（用于前端快速复制） ==========

    [HttpGet("{batchNo}/process-groups")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<CreateProcessGroupRequest>>>> GetProcessGroupsByBatchNo(string batchNo)
    {
        try
        {
            var result = await _service.GetProcessGroupsByBatchNoAsync(batchNo);
            if (result.Count == 0)
                return NotFound(ApiResponse<List<CreateProcessGroupRequest>>.Fail($"生产批号 {batchNo} 不存在或没有生产模式"));
            return Ok(ApiResponse<List<CreateProcessGroupRequest>>.Ok(result, "查询成功"));
        }
        catch (BusinessException ex)
        {
            return NotFound(ApiResponse<List<CreateProcessGroupRequest>>.Fail(ex.Message));
        }
    }

    // ========== 操作日志 ==========

    [HttpGet("{id}/operation-logs")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<List<OperationLogDto>>>> GetOperationLogs(int id)
    {
        var result = await _operationLogService.GetLogsAsync("Batch", id);
        return Ok(ApiResponse<List<OperationLogDto>>.Ok(result, "查询成功"));
    }

    // ========== 筛选上下文 ==========

    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetFilterContexts()
    {
        var result = await _service.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result, "查询成功"));
    }

    // ========== 打印 ==========

    [HttpPost("print-batch-file")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<IActionResult> PrintBatchFile([FromBody] PrintBatchFileRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));
        var pdfBytes = await _service.PrintBatchAsync(request.Id);
        return File(pdfBytes, "application/pdf", $"生产批次_{request.Id}.pdf");
    }

    [HttpPost("print-selected-file")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<IActionResult> PrintBatchSelectedFile([FromBody] BatchPrintSelectedRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));
        var pdfBytes = await _service.PrintBatchSelectedAsync(request.Ids, request.Columns);
        return File(pdfBytes, "application/pdf", "生产批次.pdf");
    }

    [HttpPost("print-process-card-file")]
    [Authorize(Roles = Roles.Policies.BatchView)]
    public async Task<IActionResult> PrintProcessCardFile([FromBody] ProcessCardPrintRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));
        var pdfBytes = await _service.PrintProcessCardAsync(request);
        return File(pdfBytes, "application/pdf", "工艺流转卡.pdf");
    }

    // ========== 流转判定虚拟补账（一次性维护入口） ==========

    /// <summary>
    /// 流转判定虚拟补账：针对规则2「跳生产模式」与规则3「变形类无主工段」自动补插内部生产记录
    /// （Remark="虚拟补账"，不补工段委外；规则1 日期错位由人工调整）。
    /// <paramref name="dryRun"/>=true 仅返回候选明细不写库（建议先预演再执行）。
    /// </summary>
    [HttpPost("virtual-backfill-flow-judgment")]
    [Authorize(Roles = Roles.Policies.DataToolDelete)]
    public async Task<ActionResult<ApiResponse<FlowJudgmentBackfillResult>>> VirtualBackfillFlowJudgment([FromQuery] bool dryRun = false)
    {
        var result = await _service.VirtualBackfillFlowJudgmentAsync(dryRun);
        return Ok(ApiResponse<FlowJudgmentBackfillResult>.Ok(result,
            dryRun ? $"预演完成：候选 {result.Items.Count} 条，告警 {result.Warnings.Count} 条" : $"虚拟补账完成，新增 {result.InsertedCount} 条生产记录"));
    }

}
