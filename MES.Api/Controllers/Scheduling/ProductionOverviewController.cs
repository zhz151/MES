using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Core.DTOs.Scheduling;
using MES.Core.Interfaces.Scheduling;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Scheduling;

[ApiController]
[Route("api/production-overview")]
[Authorize]
public class ProductionOverviewController : ControllerBase
{
    private readonly IProductionOverviewService _service;

    public ProductionOverviewController(IProductionOverviewService service)
    {
        _service = service;
    }

    [HttpGet("inspection-load")]
    [Authorize(Roles = Roles.Policies.SchedulingView)]
    public async Task<ActionResult<ApiResponse<ProductionInspectionLoadDto>>> GetInspectionLoad()
    {
        var result = await _service.GetInspectionLoadAsync();
        return Ok(ApiResponse<ProductionInspectionLoadDto>.Ok(result));
    }
}
