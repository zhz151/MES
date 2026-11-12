using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Enums;
using MES.Core.Exceptions;
using MES.Core.Models;
using MES.Shared.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Interfaces.WorkOrder;

namespace MES.Api.Controllers.WorkOrder;

[ApiController]
[Route("api/material-plan")]
[Authorize]
public class MaterialPlanController : ControllerBase
{
    private readonly IMaterialPlanService _materialPlanService;

    public MaterialPlanController(IMaterialPlanService materialPlanService)
    {
        _materialPlanService = materialPlanService;
    }

    #region 原料采购计划

    [HttpGet("semi/{workOrderId}")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<List<PurchaseSemiPlanDto>>>> GetSemiPlans(int workOrderId)
    {
        var result = await _materialPlanService.GetSemiPlansAsync(workOrderId);
        return Ok(ApiResponse<List<PurchaseSemiPlanDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("semi/detail/{id}")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<PurchaseSemiPlanDto>>> GetSemiPlanById(int id)
    {
        var result = await _materialPlanService.GetSemiPlanByIdAsync(id);
        return Ok(ApiResponse<PurchaseSemiPlanDto>.Ok(result, "查询成功"));
    }

    [HttpPost("semi")]
    [Authorize(Roles = Roles.Policies.WorkOrderEdit)]
    public async Task<ActionResult<ApiResponse<PurchaseSemiPlanDto>>> CreateSemiPlan(
        [FromBody] CreatePurchaseSemiPlanRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<PurchaseSemiPlanDto>.Fail("请求参数无效"));

        var result = await _materialPlanService.CreateSemiPlanAsync(request);
        return Ok(ApiResponse<PurchaseSemiPlanDto>.Ok(result, "创建成功"));
    }

    [HttpPut("semi/{id}")]
    [Authorize(Roles = Roles.Policies.WorkOrderEdit)]
    public async Task<ActionResult<ApiResponse<PurchaseSemiPlanDto>>> UpdateSemiPlan(
        int id, [FromBody] CreatePurchaseSemiPlanRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<PurchaseSemiPlanDto>.Fail("请求参数无效"));

        var result = await _materialPlanService.UpdateSemiPlanAsync(id, request);
        return Ok(ApiResponse<PurchaseSemiPlanDto>.Ok(result, "保存成功"));
    }

    [HttpDelete("semi/{id}")]
    [Authorize(Roles = Roles.Policies.WorkOrderDelete)]
    public async Task<ActionResult<ApiResponse>> DeleteSemiPlan(int id)
    {
        await _materialPlanService.DeleteSemiPlanAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    #endregion

    #region 成品采购计划

    [HttpGet("finished/{workOrderId}")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<List<PurchaseFinishedPlanDto>>>> GetFinishedPlans(int workOrderId)
    {
        var result = await _materialPlanService.GetFinishedPlansAsync(workOrderId);
        return Ok(ApiResponse<List<PurchaseFinishedPlanDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("finished/detail/{id}")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<PurchaseFinishedPlanDto>>> GetFinishedPlanById(int id)
    {
        var result = await _materialPlanService.GetFinishedPlanByIdAsync(id);
        return Ok(ApiResponse<PurchaseFinishedPlanDto>.Ok(result, "查询成功"));
    }

    [HttpPost("finished")]
    [Authorize(Roles = Roles.Policies.WorkOrderEdit)]
    public async Task<ActionResult<ApiResponse<PurchaseFinishedPlanDto>>> CreateFinishedPlan(
        [FromBody] CreatePurchaseFinishedPlanRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<PurchaseFinishedPlanDto>.Fail("请求参数无效"));

        var result = await _materialPlanService.CreateFinishedPlanAsync(request);
        return Ok(ApiResponse<PurchaseFinishedPlanDto>.Ok(result, "创建成功"));
    }

    [HttpPost("finished/batch")]
    [Authorize(Roles = Roles.Policies.WorkOrderEdit)]
    public async Task<ActionResult<ApiResponse<List<PurchaseFinishedPlanDto>>>> CreateFinishedPlanBatch(
        [FromBody] List<CreatePurchaseFinishedPlanRequest> requests)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<List<PurchaseFinishedPlanDto>>.Fail("请求参数无效"));
        if (requests.Count == 0)
            return BadRequest(ApiResponse<List<PurchaseFinishedPlanDto>>.Fail("请求列表不能为空"));

        var result = await _materialPlanService.CreateFinishedPlanBatchAsync(requests);
        return Ok(ApiResponse<List<PurchaseFinishedPlanDto>>.Ok(result, "批量创建成功"));
    }

    [HttpPut("finished/{id}")]
    [Authorize(Roles = Roles.Policies.WorkOrderEdit)]
    public async Task<ActionResult<ApiResponse<PurchaseFinishedPlanDto>>> UpdateFinishedPlan(
        int id, [FromBody] CreatePurchaseFinishedPlanRequest request)
    {
        var result = await _materialPlanService.UpdateFinishedPlanAsync(id, request);
        return Ok(ApiResponse<PurchaseFinishedPlanDto>.Ok(result, "更新成功"));
    }

    [HttpDelete("finished/{id}")]
    [Authorize(Roles = Roles.Policies.WorkOrderDelete)]
    public async Task<ActionResult<ApiResponse>> DeleteFinishedPlan(int id)
    {
        await _materialPlanService.DeleteFinishedPlanAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    #endregion

    #region 库存使用 / 库料改制（仅查询有无料，不再创建计划）

    [HttpGet("inventory/available/{workOrderId}")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<List<AvailableInventoryBatchDto>>>> GetAvailableInventory(
        int workOrderId, [FromQuery] int? excludePlanId = null)
    {
        var result = await _materialPlanService.GetAvailableInventoryAsync(workOrderId, excludePlanId);
        return Ok(ApiResponse<List<AvailableInventoryBatchDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("rework-inventory/{workOrderId}")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<List<AvailableInventoryBatchDto>>>> GetAvailableReworkInventory(
        int workOrderId, [FromQuery] ReworkType reworkType, [FromQuery] int? excludePlanId = null)
    {
        var result = await _materialPlanService.GetAvailableReworkInventoryAsync(workOrderId, reworkType, excludePlanId);
        return Ok(ApiResponse<List<AvailableInventoryBatchDto>>.Ok(result, "查询成功"));
    }

    #endregion

    #region 圆棒穿孔计划

    [HttpGet("piercing/{workOrderId}")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<List<RoundBarPiercingPlanDto>>>> GetPiercingPlans(int workOrderId)
    {
        var result = await _materialPlanService.GetPiercingPlansAsync(workOrderId);
        return Ok(ApiResponse<List<RoundBarPiercingPlanDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("piercing/detail/{id}")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<RoundBarPiercingPlanDto>>> GetPiercingPlanById(int id)
    {
        var result = await _materialPlanService.GetPiercingPlanByIdAsync(id);
        return Ok(ApiResponse<RoundBarPiercingPlanDto>.Ok(result, "查询成功"));
    }

    [HttpPost("piercing")]
    [Authorize(Roles = Roles.Policies.WorkOrderEdit)]
    public async Task<ActionResult<ApiResponse<RoundBarPiercingPlanDto>>> CreatePiercingPlan(
        [FromBody] CreateRoundBarPiercingPlanRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<RoundBarPiercingPlanDto>.Fail("请求参数无效"));

        var result = await _materialPlanService.CreatePiercingPlanAsync(request);
        return Ok(ApiResponse<RoundBarPiercingPlanDto>.Ok(result, "创建成功"));
    }

    [HttpPut("piercing/{id}")]
    [Authorize(Roles = Roles.Policies.WorkOrderEdit)]
    public async Task<ActionResult<ApiResponse<RoundBarPiercingPlanDto>>> UpdatePiercingPlan(
        int id, [FromBody] UpdateRoundBarPiercingPlanRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<RoundBarPiercingPlanDto>.Fail("请求参数无效"));

        var result = await _materialPlanService.UpdatePiercingPlanAsync(id, request);
        return Ok(ApiResponse<RoundBarPiercingPlanDto>.Ok(result, "更新成功"));
    }

    [HttpDelete("piercing/{id}")]
    [Authorize(Roles = Roles.Policies.WorkOrderDelete)]
    public async Task<ActionResult<ApiResponse>> DeletePiercingPlan(int id)
    {
        await _materialPlanService.DeletePiercingPlanAsync(id);
        return Ok(ApiResponse.Ok("删除成功"));
    }

    #endregion

    #region 用料测算

    [HttpPost("calculate")]
    [Authorize(Roles = Roles.Policies.WorkOrderEdit)]
    public async Task<ActionResult<ApiResponse<MaterialCalculateResult>>> Calculate(
        [FromBody] MaterialCalculateRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<MaterialCalculateResult>.Fail("请求参数无效"));

        var result = await _materialPlanService.CalculateAsync(request);
        return Ok(ApiResponse<MaterialCalculateResult>.Ok(result, "测算完成"));
    }

    #endregion

    #region 打印

    [HttpPost("print/batch")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<string>>> PrintBatch([FromBody] MaterialPlanBatchPrintRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<string>.Fail("请求参数无效"));
        if (request.WorkOrderIds.Length == 0)
            return BadRequest(ApiResponse<string>.Fail("请选择工单"));
        if (!request.IncludeSemi && !request.IncludeFinish && !request.IncludeRoundBarPiercing)
            return BadRequest(ApiResponse<string>.Fail("请至少选择一种计划类型"));

        try
        {
            var bytes = await _materialPlanService.PrintSelectedPlansAsync(request);
            var base64 = Convert.ToBase64String(bytes);
            return Ok(ApiResponse<string>.Ok(base64, "打印生成成功"));
        }
        catch (BusinessException ex)
        {
            return BadRequest(ApiResponse<string>.Fail(ex.Message));
        }
    }

    [HttpPost("print/semi/{id}/file")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<IActionResult> PrintSemiPlanFile(int id)
    {
        var bytes = await _materialPlanService.PrintSemiPlanAsync(id);
        return File(bytes, "application/pdf", $"荒管采购_{id}.pdf");
    }

    [HttpPost("print/finished/{id}/file")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<IActionResult> PrintFinishedPlanFile(int id)
    {
        var bytes = await _materialPlanService.PrintFinishedPlanAsync(id);
        return File(bytes, "application/pdf", $"成品采购_{id}.pdf");
    }

    [HttpPost("print/piercing/{id}/file")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<IActionResult> PrintPiercingPlanFile(int id)
    {
        var bytes = await _materialPlanService.PrintPiercingPlanAsync(id);
        return File(bytes, "application/pdf", $"圆棒穿孔_{id}.pdf");
    }

    #endregion

    #region 仓库出库工单号回填

    /// <summary>
    /// 按入库号批量查询用料计划所属工单号（仓库出库页自动填充「出库工单号」用）
    /// 仅返回唯一命中一个有效计划工单的批次
    /// </summary>
    [HttpGet("plan-work-orders")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<List<InventoryPlanWorkOrderDto>>>> GetInventoryPlanWorkOrders([FromQuery] string? batchNos)
    {
        var list = (batchNos ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        var result = await _materialPlanService.GetInventoryPlanWorkOrdersAsync(list);
        return Ok(ApiResponse<List<InventoryPlanWorkOrderDto>>.Ok(result, "查询成功"));
    }

    #endregion
}
