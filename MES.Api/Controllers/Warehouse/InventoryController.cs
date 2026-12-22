using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Shared.Constants;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.Warehouse;
using MES.Core.Enums;
using MES.Core.Interfaces.Warehouse;

namespace MES.Api.Controllers.Warehouse;

[ApiController]
[Route("api/inventory")]
[Authorize]
public class InventoryController : ControllerBase
{
    private readonly IInventoryService _service;
    private readonly IPackagingFillQueryService _packagingFillQueryService;
    private readonly IWarehousePendingInboundService _pendingInboundService;

    public InventoryController(
        IInventoryService service,
        IPackagingFillQueryService packagingFillQueryService,
        IWarehousePendingInboundService pendingInboundService)
    {
        _service = service;
        _packagingFillQueryService = packagingFillQueryService;
        _pendingInboundService = pendingInboundService;
    }

    /// <summary>
    /// 分页查询库存列表
    /// </summary>
    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.InventoryLookupView)]
    public async Task<ActionResult<ApiResponse<PagedResult<InventoryBatchDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] int? warehouseId = null,
        [FromQuery] string? materialForm = null,
        [FromQuery] string? qualityStatus = null,
        [FromQuery] string? plantGrade = null,
        [FromQuery] bool onlyWithStock = true,
        [FromQuery] string? workOrderNo = null,
        [FromQuery] string? batchNo = null,
        [FromQuery] string? inboundSource = null,
        [FromQuery] string? sourceName = null,
        [FromQuery] DateTime? inboundDateFrom = null,
        [FromQuery] DateTime? inboundDateTo = null,
        [FromQuery] string? heatNo = null,
        [FromQuery] string? specification = null,
        [FromQuery] string? lengthStatus = null,
        [FromQuery] string? manufacturingStatus = null,
        [FromQuery] string? productionBatchNo = null,
        [FromQuery] string? actualSpecification = null,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        InventoryQueryParams query = new()
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = string.IsNullOrEmpty(sortBy) ? "CreatedTime" : sortBy,
            IsDescending = isDescending,
            WarehouseId = warehouseId,
            MaterialForm = materialForm,
            QualityStatus = qualityStatus,
            PlantGrade = plantGrade,
            OnlyWithStock = onlyWithStock,
            WorkOrderNo = workOrderNo,
            InventoryBatchNo = batchNo,
            InboundSource = string.IsNullOrEmpty(inboundSource) ? null : inboundSource,
            SourceName = sourceName,
            InboundDateFrom = inboundDateFrom,
            InboundDateTo = inboundDateTo,
            HeatNo = heatNo,
            Specification = specification,
            LengthStatus = lengthStatus,
            ManufacturingStatus = manufacturingStatus,
            ProductionBatchNo = productionBatchNo,
            ActualSpecification = actualSpecification
        };
        if (!string.IsNullOrEmpty(filters))
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        var result = await _service.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<InventoryBatchDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 获取批次详情
    /// </summary>
    [HttpGet("{id}")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<InventoryBatchDto>>> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        return Ok(ApiResponse<InventoryBatchDto>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 批量入库
    /// </summary>
    [HttpPost("batch-inbound")]
    [Authorize(Roles = Roles.Policies.WarehouseEdit)]
    public async Task<ActionResult<ApiResponse<BatchInboundResult>>> BatchInbound([FromBody] BatchInboundRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<BatchInboundResult>.Fail("请求参数无效"));

        var result = await _service.BatchInboundAsync(request);
        return Ok(ApiResponse<BatchInboundResult>.Ok(result, $"批量入库成功，共{result.SuccessCount}条"));
    }

    /// <summary>
    /// 入库
    /// </summary>
    [HttpPost("inbound")]
    [Authorize(Roles = Roles.Policies.WarehouseEdit)]
    public async Task<ActionResult<ApiResponse<InventoryBatchDto>>> Inbound([FromBody] CreateInboundRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<InventoryBatchDto>.Fail("请求参数无效"));

        var result = await _service.InboundAsync(request);
        return Ok(ApiResponse<InventoryBatchDto>.Ok(result, "入库成功"));
    }

    /// <summary>
    /// 出库
    /// </summary>
    [HttpPost("outbound")]
    [Authorize(Roles = Roles.Policies.WarehouseEdit)]
    public async Task<ActionResult<ApiResponse<OutboundRecordDto>>> Outbound([FromBody] CreateOutboundRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<OutboundRecordDto>.Fail("请求参数无效"));

        var result = await _service.OutboundAsync(request);
        return Ok(ApiResponse<OutboundRecordDto>.Ok(result, "出库成功"));
    }

    /// <summary>
    /// 批量出库
    /// </summary>
    [HttpPost("batch-outbound")]
    [Authorize(Roles = Roles.Policies.WarehouseEdit)]
    public async Task<ActionResult<ApiResponse<BatchOutboundResult>>> BatchOutbound([FromBody] BatchOutboundRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<BatchOutboundResult>.Fail("请求参数无效"));

        var result = await _service.BatchOutboundAsync(request);
        return Ok(ApiResponse<BatchOutboundResult>.Ok(result, $"批量出库成功，共{result.SuccessCount}条"));
    }

    /// <summary>
    /// 查询出库记录
    /// </summary>
    [HttpGet("outbound-records")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<PagedResult<OutboundRecordDto>>>> GetOutboundRecords(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = true,
        [FromQuery] int? inventoryBatchId = null,
        [FromQuery] int? warehouseId = null,
        [FromQuery] string? outboundType = null,
        [FromQuery] int? targetWarehouseId = null,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        [FromQuery] string? filters = null)
    {
        if (pageSize > 5000) pageSize = 5000;
        OutboundQueryParams query = new()
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = string.IsNullOrEmpty(sortBy) ? "CreatedTime" : sortBy,
            IsDescending = isDescending,
            InventoryBatchId = inventoryBatchId,
            WarehouseId = warehouseId,
            OutboundType = outboundType,
            TargetWarehouseId = targetWarehouseId,
            StartDate = startDate,
            EndDate = endDate
        };
        if (!string.IsNullOrEmpty(filters))
            try { query.Filters = JsonSerializer.Deserialize<List<FilterDescriptor>>(filters, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
            catch { }
        var result = await _service.GetOutboundRecordsAsync(query);
        return Ok(ApiResponse<PagedResult<OutboundRecordDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 待确认的免检转出清单（指定目标仓库，附源库存批字段快照，2026-12-05）
    /// </summary>
    [HttpGet("exempt-transfers/pending")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<List<PendingExemptTransferDto>>>> GetPendingExemptTransfers(
        [FromQuery] int warehouseId)
    {
        if (warehouseId <= 0)
            return BadRequest(ApiResponse<List<PendingExemptTransferDto>>.Fail("目标仓库不能为空"));

        var result = await _service.GetPendingExemptTransfersAsync(warehouseId);
        return Ok(ApiResponse<List<PendingExemptTransferDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 更新入库批次
    /// </summary>
    [HttpPut("{id}")]
    [Authorize(Roles = Roles.Policies.WarehouseEdit)]
    public async Task<ActionResult<ApiResponse<InventoryBatchDto>>> UpdateInventoryBatch(int id, [FromBody] UpdateInventoryBatchRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<InventoryBatchDto>.Fail("请求参数无效"));

        var result = await _service.UpdateInventoryBatchAsync(id, request);
        return Ok(ApiResponse<InventoryBatchDto>.Ok(result, "更新成功"));
    }

    /// <summary>
    /// 物理删除入库批次（仅管理员/主任）
    /// </summary>
    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.WarehouseDelete)]
    public async Task<ActionResult<ApiResponse<bool>>> HardDeleteInventoryBatch(int id)
    {
        await _service.HardDeleteInventoryBatchAsync(id);
        return Ok(ApiResponse<bool>.Ok(true, "删除成功"));
    }

    /// <summary>
    /// 更新出库记录
    /// </summary>
    [HttpPut("outbound-records/{id:long}")]
    [Authorize(Roles = Roles.Policies.WarehouseEdit)]
    public async Task<ActionResult<ApiResponse<OutboundRecordDto>>> UpdateOutboundRecord(long id, [FromBody] UpdateOutboundRecordRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<OutboundRecordDto>.Fail("请求参数无效"));

        var result = await _service.UpdateOutboundRecordAsync(id, request);
        return Ok(ApiResponse<OutboundRecordDto>.Ok(result, "更新成功"));
    }

    /// <summary>
    /// 物理删除出库记录（仅管理员/主任）
    /// </summary>
    [HttpDelete("outbound-records/{id:long}")]
    [Authorize(Roles = Roles.Policies.WarehouseDelete)]
    public async Task<ActionResult<ApiResponse<bool>>> HardDeleteOutboundRecord(long id)
    {
        await _service.HardDeleteOutboundRecordAsync(id);
        return Ok(ApiResponse<bool>.Ok(true, "删除成功"));
    }

    /// <summary>
    /// 验证来源单号
    /// </summary>
    [HttpPost("validate-source-order")]
    [Authorize(Roles = Roles.Policies.WarehouseEdit)]
    public async Task<ActionResult<ApiResponse<SourceOrderValidationResult>>> ValidateSourceOrder(
        [FromBody] SourceOrderValidationRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<SourceOrderValidationResult>.Fail("请求参数无效"));

        var result = await _service.ValidateSourceOrderAsync(request.SourceOrderNo, request.InboundSource, request.SourceOrderSequence);
        return Ok(ApiResponse<SourceOrderValidationResult>.Ok(result, "验证完成"));
    }

    /// <summary>
    /// 验证生产批号（检验入库自动填充）
    /// </summary>
    [HttpPost("validate-production-batch")]
    [Authorize(Roles = Roles.Policies.WarehouseEdit)]
    public async Task<ActionResult<ApiResponse<SourceOrderValidationResult>>> ValidateProductionBatch(
        [FromBody] ProductionBatchValidationRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<SourceOrderValidationResult>.Fail("请求参数无效"));

        var result = await _service.ValidateProductionBatchAsync(request.ProductionBatchNo);
        return Ok(ApiResponse<SourceOrderValidationResult>.Ok(result, "验证完成"));
    }

    /// <summary>
    /// 获取入库批次中工单号不存在的批次列表（实时扫描）
    /// </summary>
    [HttpGet("mismatched-batches")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<List<InventoryBatchWorkOrderMismatchDto>>>> GetMismatchedBatches(
        [FromQuery] int? warehouseId = null)
    {
        var result = await _service.GetMismatchedWorkOrderBatchesAsync(warehouseId);
        return Ok(ApiResponse<List<InventoryBatchWorkOrderMismatchDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 获取来源单号关联工单号已变更的入库批次列表（实时扫描：来源单内容变更后批次冗余工单号需同步）
    /// </summary>
    [HttpGet("source-order-changed-batches")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<List<SourceOrderChangedBatchDto>>>> GetSourceOrderChangedBatches(
        [FromQuery] int? warehouseId = null)
    {
        var result = await _service.GetSourceOrderChangedBatchesAsync(warehouseId);
        return Ok(ApiResponse<List<SourceOrderChangedBatchDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 按入库批次来源（采购单号/委外单号+序号/生产批号）解析应关联的工单号+订单号
    /// （入库更正页点击「关联工单=是」时即时回填）
    /// </summary>
    [HttpGet("resolve-linked-work-order")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<SourceOrderValidationResult>>> ResolveLinkedWorkOrder(
        [FromQuery] int batchId)
    {
        var result = await _service.ResolveLinkedWorkOrderAsync(batchId);
        return Ok(ApiResponse<SourceOrderValidationResult>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 退货出库「原采购/委外单」候选（按生产批次投料链自动溯源）
    /// </summary>
    [HttpGet("return-source-candidates")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<List<ReturnSourceCandidateDto>>>> GetReturnSourceCandidates(
        [FromQuery] int batchId)
    {
        var result = await _service.GetReturnSourceCandidatesAsync(batchId);
        return Ok(ApiResponse<List<ReturnSourceCandidateDto>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 按出库工单号查客户简称（销售出库「目标单位」自动填充）
    /// </summary>
    [HttpGet("workorder-customer-name")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<string?>>> GetWorkOrderCustomerName([FromQuery] string workOrderNo)
    {
        var result = await _service.GetWorkOrderCustomerNameAsync(workOrderNo);
        return Ok(ApiResponse<string?>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 按委外单号查供应商名称（委外出库「目标单位」自动填充，WW/WZ 自动识别）
    /// </summary>
    [HttpGet("source-order-supplier")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<string?>>> GetSourceOrderSupplier([FromQuery] string sourceOrderNo)
    {
        var result = await _service.GetSourceOrderSupplierNameAsync(sourceOrderNo);
        return Ok(ApiResponse<string?>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 获取仓库入库批次中引用的所有工单号（用于过滤工单变更通知）
    /// </summary>
    [HttpGet("workorder-nos/{warehouseId}")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<List<string>>>> GetWorkOrderNos(int warehouseId)
    {
        var result = await _service.GetDistinctWorkOrderNosByWarehouseAsync(warehouseId);
        return Ok(ApiResponse<List<string>>.Ok(result, "查询成功"));
    }

    /// <summary>
    /// 月度库存变化汇总（行=材料，列=期初+12月入/出/结+合计；结存为真实全口径，入/出按来源/类型 5 分）
    /// </summary>
    [HttpGet("monthly-stock-summary")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<MonthlyStockSummaryResultDto>>> GetMonthlyStockSummary()
    {
        var result = await _service.GetMonthlyStockSummaryAsync();
        return Ok(ApiResponse<MonthlyStockSummaryResultDto>.Ok(result, "查询成功"));
    }

    // ========== 打印 ==========

    [HttpPost("print-stock-selected-file")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<IActionResult> PrintStockSelectedFile([FromBody] InventoryPrintSelectedRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintStockSelectedAsync(request);
        return File(pdfBytes, "application/pdf", "物料仓库-在库.pdf");
    }

    [HttpPost("print-inbound-selected-file")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<IActionResult> PrintInboundSelectedFile([FromBody] InventoryPrintSelectedRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintInboundSelectedAsync(request);
        return File(pdfBytes, "application/pdf", "物料仓库-入库.pdf");
    }

    [HttpPost("print-outbound-selected-file")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<IActionResult> PrintOutboundSelectedFile([FromBody] OutboundPrintSelectedRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));

        var pdfBytes = await _service.PrintOutboundSelectedAsync(request);
        return File(pdfBytes, "application/pdf", "物料仓库-出库.pdf");
    }

    // ========== 筛选上下文 ==========

    /// <summary>
    /// 获取出库记录筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    [HttpGet("outbound-filter-contexts")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetOutboundFilterContexts()
    {
        var result = await _service.GetOutboundFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result));
    }

    /// <summary>
    /// 获取库存批次筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    [HttpGet("inventory-filter-contexts")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<Dictionary<string, List<string>>>>> GetInventoryFilterContexts()
    {
        var result = await _service.GetInventoryFilterContextsAsync();
        return Ok(ApiResponse<Dictionary<string, List<string>>>.Ok(result));
    }

    /// <summary>
    /// 获取成品包装记录候选（成品库入库页「包装编号」下拉 + 自动填充）。
    /// 成品包装接口要求质量角色，仓库用户无法调用，故在此以仓库权限提供只读查询。
    /// </summary>
    /// <param name="keyword">关键字模糊搜索（可选）</param>
    /// <param name="warehouseCode">目标仓库编码：只返回入库向匹配的包装记录（FG / FG_STOCK）；空则不按去向过滤</param>
    /// <param name="destination">直接指定入库向（对外库 = EntrustedFinished，无对应仓库编码时使用）；优先于 warehouseCode</param>
    [HttpGet("packaging-options")]
    [Authorize(Roles = Roles.Policies.PackagingOptionsView)]
    public async Task<ActionResult<ApiResponse<List<PackagingInboundOptionDto>>>> GetPackagingOptions(
        [FromQuery] string? keyword = null,
        [FromQuery] string? warehouseCode = null,
        [FromQuery] PackagingDestination? destination = null)
    {
        var result = await _packagingFillQueryService.GetOptionsAsync(keyword, warehouseCode, destination);
        return Ok(ApiResponse<List<PackagingInboundOptionDto>>.Ok(result));
    }

    /// <summary>
    /// 未完成待入库采购单（仓库入库页「物料采购」卡片）。
    /// </summary>
    [HttpGet("pending-purchases")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<List<PendingPurchaseInboundDto>>>> GetPendingPurchases(
        [FromQuery] string? warehouseCode = null,
        [FromQuery] string? keyword = null)
    {
        var result = await _pendingInboundService.GetPendingPurchasesAsync(warehouseCode, keyword);
        return Ok(ApiResponse<List<PendingPurchaseInboundDto>>.Ok(result));
    }

    /// <summary>
    /// 未完成待入库委外穿孔子项（仓库入库页「委外穿孔」卡片）。
    /// </summary>
    [HttpGet("pending-piercings")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<List<PendingPiercingInboundDto>>>> GetPendingPiercings(
        [FromQuery] string? warehouseCode = null,
        [FromQuery] string? keyword = null)
    {
        var result = await _pendingInboundService.GetPendingPiercingsAsync(warehouseCode, keyword);
        return Ok(ApiResponse<List<PendingPiercingInboundDto>>.Ok(result));
    }

    /// <summary>
    /// 未完成待入库委外制成品（仓库入库页「委外制成品」卡片）。
    /// </summary>
    [HttpGet("pending-subcontract-finished")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<List<PendingSubcontractFinishedInboundDto>>>> GetPendingSubcontractFinished(
        [FromQuery] string? warehouseCode = null,
        [FromQuery] string? keyword = null)
    {
        var result = await _pendingInboundService.GetPendingSubcontractFinishedAsync(warehouseCode, keyword);
        return Ok(ApiResponse<List<PendingSubcontractFinishedInboundDto>>.Ok(result));
    }
}
