using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Shared.Constants;
using MES.Core.DTOs.WorkOrder;
using MES.Core.Interfaces.WorkOrder;

namespace MES.Api.Controllers.WorkOrder;

/// <summary>
/// 用料计划生产模式控制器
/// planType: 1=PurchaseSemiPlan, 4=RoundBarPiercingPlan
/// </summary>
[ApiController]
[Route("api/material-plan/{planType}/process-groups")]
[Authorize]
public class MaterialPlanProcessGroupController : ControllerBase
{
    private readonly IMaterialPlanProcessGroupService _service;

    public MaterialPlanProcessGroupController(IMaterialPlanProcessGroupService service)
    {
        _service = service;
    }

    /// <summary>
    /// 获取指定用料计划的生产模式列表
    /// </summary>
    [HttpGet("{planId}")]
    [Authorize(Roles = Roles.Policies.WorkOrderView)]
    public async Task<ActionResult<ApiResponse<List<MaterialPlanProcessGroupDto>>>> GetByPlan(
        int planType, int planId)
    {
        var result = await _service.GetByPlanAsync(planType, planId);
        return Ok(ApiResponse<List<MaterialPlanProcessGroupDto>>.Ok(result, "查询成功"));
    }
}
