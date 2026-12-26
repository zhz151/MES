using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Shared.Constants;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.WorkOrder;
using MES.Core.DTOs.Infrastructure;
using MES.Core.Interfaces.WorkOrder;
using MES.Core.Interfaces.Infrastructure;

namespace MES.Api.Controllers.WorkOrder;

/// <summary>
/// 工单控制器
/// </summary>
[ApiController]
[Route("api/workorder")]
[Authorize]
public class WorkOrderController : ControllerBase
{
    private readonly IWorkOrderService _workOrderService;
    private readonly IOperationLogService _operationLogService;

    public WorkOrderController(IWorkOrderService workOrderService, IOperationLogService operationLogService)
    {
        _workOrderService = workOrderService;
        _operationLogService = operationLogService;
    }

    #region 工单首页（订单状态监控）

    [HttpGet("pending-orders")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<List<WorkOrderListItemDto>>>> GetPendingOrders()
    {
        var result = await _workOrderService.GetPendingOrdersAsync();
        return Ok(ApiResponse<List<WorkOrderListItemDto>>.Ok(result, "查询成功"));
    }

    #endregion

    #region 工单生成

    [HttpGet("items-for-generation")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<List<OrderItemForWorkOrderDto>>>> GetOrderItemsForWorkOrder(
        [FromQuery] string salesOrderNo)
    {
        if (string.IsNullOrWhiteSpace(salesOrderNo))
            return BadRequest(ApiResponse<List<OrderItemForWorkOrderDto>>.Fail("订单号不能为空"));

        var result = await _workOrderService.GetOrderItemsForWorkOrderAsync(salesOrderNo);
        return Ok(ApiResponse<List<OrderItemForWorkOrderDto>>.Ok(result, "查询成功"));
    }

    [HttpPost("generate")]
    [Authorize(Roles = Roles.Policies.WorkOrderEdit)]
    public async Task<ActionResult<ApiResponse<List<GeneratedWorkOrderDto>>>> GenerateWorkOrders(
        [FromBody] CreateWorkOrderRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<List<GeneratedWorkOrderDto>>.Fail("请求参数无效"));

        var result = await _workOrderService.GenerateWorkOrdersAsync(request);
        return Ok(ApiResponse<List<GeneratedWorkOrderDto>>.Ok(result, "生成成功"));
    }

    /// <summary>
    /// 一键生成全部待生成工单（按默认逻辑：按合并字段分组、默认合项次、首次生成）
    /// </summary>
    [HttpPost("generate-all-pending")]
    [Authorize(Roles = Roles.Policies.WorkOrderEdit)]
    public async Task<ActionResult<ApiResponse<BatchGeneratePendingResultDto>>> GenerateAllPendingWorkOrders()
    {
        var result = await _workOrderService.GenerateAllPendingWorkOrdersAsync();
        var message = result.TotalCount == 0
            ? "当前没有待生成工单"
            : result.FailCount == 0
                ? $"全部生成成功（{result.SuccessCount} 个订单）"
                : $"生成完成：成功 {result.SuccessCount} 个，失败 {result.FailCount} 个";
        return Ok(ApiResponse<BatchGeneratePendingResultDto>.Ok(result, message));
    }

    #endregion

    #region 工单管理

    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<PagedResult<WorkOrderListItemDto>>>> GetList(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] string? salesOrderNo = null,
        [FromQuery] int? status = null,
        [FromQuery] string? specification = null,
        [FromQuery] string? salesman = null,
        [FromQuery] string? customerShortName = null,
        [FromQuery] string? plantGrade = null,
        [FromQuery] DateTime? deliveryDateStart = null,
        [FromQuery] DateTime? deliveryDateEnd = null,
        [FromQuery] DateTime? signDateFrom = null,
        [FromQuery] DateTime? signDateTo = null,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        WorkOrderQueryParams query = new()
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = string.IsNullOrEmpty(sortBy) ? "CreatedTime" : sortBy,
            IsDescending = isDescending,
            SalesOrderNo = salesOrderNo,
            Status = status,
            Specification = specification,
            DeliveryDateStart = deliveryDateStart,
            DeliveryDateEnd = deliveryDateEnd,
            Salesman = salesman,
            CustomerShortName = customerShortName,
            PlantGrade = plantGrade,
            SignDateFrom = signDateFrom,
            SignDateTo = signDateTo
        };
        if (!string.IsNullOrEmpty(filters))
        {
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        }
        var result = await _workOrderService.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<WorkOrderListItemDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("list-with-plans")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<PagedResult<WorkOrderListDto>>>> GetListWithPlans(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] string? salesOrderNo = null,
        [FromQuery] int? status = null,
        [FromQuery] string? specification = null,
        [FromQuery] string? salesman = null,
        [FromQuery] string? customerShortName = null,
        [FromQuery] string? plantGrade = null,
        [FromQuery] DateTime? deliveryDateStart = null,
        [FromQuery] DateTime? deliveryDateEnd = null,
        [FromQuery] string? planTypeFilter = null,
        [FromQuery] DateTime? signDateFrom = null,
        [FromQuery] DateTime? signDateTo = null,
        [FromQuery] string? filters = null,
        [FromQuery] string? linkFilter = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        WorkOrderQueryParams query = new()
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = string.IsNullOrEmpty(sortBy) ? "CreatedTime" : sortBy,
            IsDescending = isDescending,
            SalesOrderNo = salesOrderNo,
            Status = status,
            Specification = specification,
            DeliveryDateStart = deliveryDateStart,
            DeliveryDateEnd = deliveryDateEnd,
            Salesman = salesman,
            CustomerShortName = customerShortName,
            PlantGrade = plantGrade,
            PlanTypeFilter = planTypeFilter,
            SignDateFrom = signDateFrom,
            SignDateTo = signDateTo
        };
        if (!string.IsNullOrEmpty(filters))
        {
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        }
        MaterialPlanLinkFilterDto? linkFilterDto = null;
        if (!string.IsNullOrEmpty(linkFilter))
        {
            try { linkFilterDto = JsonSerializer.Deserialize<MaterialPlanLinkFilterDto>(linkFilter, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        }
        var result = await _workOrderService.GetPagedWithPlansAsync(query, linkFilterDto);
        return Ok(ApiResponse<PagedResult<WorkOrderListDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 工单用料列表「在途量」下钻：该工单仍有未到货/未回收余量的采购单 + 圆棒穿孔委外单明细
    /// </summary>
    [HttpGet("in-transit-details")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<List<InTransitDetailDto>>>> GetInTransitDetails(
        [FromQuery] string workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo))
            return BadRequest(ApiResponse<List<InTransitDetailDto>>.Fail("工单号不能为空"));

        var result = await _workOrderService.GetInTransitDetailsAsync(workOrderNo);
        return Ok(ApiResponse<List<InTransitDetailDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("{id}")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<WorkOrderDetailDto>>> GetById(int id)
    {
        var result = await _workOrderService.GetByIdAsync(id);
        return Ok(ApiResponse<WorkOrderDetailDto>.Ok(result, "查询成功"));
    }

    [HttpGet("by-workorder-no/{workOrderNo}")]
    [Authorize(Roles = Roles.Policies.WorkOrderLookupView)]
    public async Task<ActionResult<ApiResponse<WorkOrderDetailDto>>> GetByWorkOrderNo(string workOrderNo)
    {
        if (string.IsNullOrWhiteSpace(workOrderNo))
            return BadRequest(ApiResponse<WorkOrderDetailDto>.Fail("工单号不能为空"));
        var result = await _workOrderService.GetByWorkOrderNoAsync(workOrderNo);
        return Ok(ApiResponse<WorkOrderDetailDto>.Ok(result, "查询成功"));
    }

    [HttpGet("by-order/{salesOrderNo}")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<List<WorkOrderListItemDto>>>> GetBySalesOrderNo(string salesOrderNo)
    {
        if (string.IsNullOrWhiteSpace(salesOrderNo))
            return BadRequest(ApiResponse<List<WorkOrderListItemDto>>.Fail("订单号不能为空"));

        var result = await _workOrderService.GetBySalesOrderNoAsync(salesOrderNo);
        return Ok(ApiResponse<List<WorkOrderListItemDto>>.Ok(result, "查询成功"));
    }

    [HttpPut("{id}/status")]
    [Authorize(Roles = Roles.Policies.WorkOrderEdit)]
    public async Task<ActionResult<ApiResponse<UpdateWorkOrderStatusResponseDto>>> UpdateStatus(
        int id, [FromBody] UpdateWorkOrderStatusRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<UpdateWorkOrderStatusResponseDto>.Fail("请求参数无效"));

        var result = await _workOrderService.UpdateStatusAsync(id, request);
        return Ok(ApiResponse<UpdateWorkOrderStatusResponseDto>.Ok(result, "更新成功"));
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.WorkOrderDelete)]
    public async Task<ActionResult<ApiResponse>> Delete(int id)
    {
        await _workOrderService.DeleteAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    [HttpPost("{id}/soft-delete")]
    [Authorize(Roles = Roles.Policies.WorkOrderEdit)]
    public async Task<ActionResult<ApiResponse>> SoftDelete(int id)
    {
        await _workOrderService.SoftDeleteAsync(id);
        return Ok(ApiResponse.Ok("工单已删除"));
    }

    [HttpPost("{id}/print-file")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<IActionResult> PrintWorkOrderFile(int id)
    {
        var bytes = await _workOrderService.PrintWorkOrderAsync(id);
        return File(bytes, "application/pdf", $"工单_{id}.pdf");
    }

    [HttpPost("order-print-batch-file")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<IActionResult> PrintWorkOrdersByOrderBatchFile([FromBody] string[] salesOrderNos)
    {
        if (salesOrderNos == null || salesOrderNos.Length == 0)
            return BadRequest(ApiResponse<string>.Fail("请选择要打印的订单"));

        var bytes = await _workOrderService.PrintWorkOrdersByOrderBatchAsync(salesOrderNos);
        return File(bytes, "application/pdf", "工单批量打印.pdf");
    }

    [HttpPost("order-print-list-file")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<IActionResult> PrintWorkOrderListFile([FromBody] WorkOrderPrintListRequest request)
    {
        var bytes = await _workOrderService.PrintWorkOrderListAsync(request.Title, request.Items, request.Columns);
        return File(bytes, "application/pdf", "工单.pdf");
    }

    #endregion

    #region 定时任务接口

    // ========== 筛选上下文 ==========

    [HttpGet("filter-contexts")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetWorkOrderFilterContexts()
    {
        var result = await _workOrderService.GetFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result));
    }

    [HttpGet("list-all")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<List<WorkOrderListDto>>>> GetAllList()
    {
        var result = await _workOrderService.GetAllListAsync();
        return Ok(ApiResponse<List<WorkOrderListDto>>.Ok(result, "查询成功"));
    }

    #endregion

    #region 操作日志

    /// <summary>
    /// 获取工单操作日志
    /// </summary>
    [HttpGet("{id}/operation-logs")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<List<OperationLogDto>>>> GetOperationLogs(int id)
    {
        var result = await _operationLogService.GetLogsAsync("WorkOrder", id);
        return Ok(ApiResponse<List<OperationLogDto>>.Ok(result, "查询成功"));
    }

    #endregion

    #region 工单-订单关系

    [HttpGet("order-relation/{salesOrderNo}")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<OrderWorkOrderRelationDto>>> GetOrderWorkOrderRelation(
        string salesOrderNo)
    {
        if (string.IsNullOrWhiteSpace(salesOrderNo))
            return BadRequest(ApiResponse<OrderWorkOrderRelationDto>.Fail("订单号不能为空"));

        var result = await _workOrderService.GetOrderWorkOrderRelationAsync(salesOrderNo);
        return Ok(ApiResponse<OrderWorkOrderRelationDto>.Ok(result, "查询成功"));
    }

    #endregion
}
