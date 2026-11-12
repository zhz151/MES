using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Core.DTOs.Configuration;
using MES.Core.Interfaces.Configuration;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Configuration;

/// <summary>
/// 周期-工段天数（2026-11-04 自「结构-工段」拆出，归属「生产参数」菜单，现场可配）。
/// 行集只含「结构-工段」中已启用的工段。
/// </summary>
[ApiController]
[Route("api/section-standard-day")]
[Authorize]
public class SectionStandardDayController : ControllerBase
{
    private readonly ISectionStandardDayService _service;

    public SectionStandardDayController(ISectionStandardDayService service)
    {
        _service = service;
    }

    [HttpGet("list")]
    [Authorize(Roles = Roles.Policies.ProductionParamView)]
    public async Task<ActionResult<ApiResponse<PagedResult<SectionStandardDayDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool isDescending = false)
    {
        if (pageSize > 5000) pageSize = 5000;
        var query = new QueryParams
        {
            PageIndex = pageIndex,
            PageSize = pageSize,
            Keyword = keyword,
            SortBy = string.IsNullOrEmpty(sortBy) ? "DisplayOrder" : sortBy,
            IsDescending = isDescending
        };
        var result = await _service.GetPagedAsync(query);
        return Ok(ApiResponse<PagedResult<SectionStandardDayDto>>.Ok(result));
    }

    [HttpPost("save")]
    [Authorize(Roles = Roles.Policies.ProductionParamEdit)]
    public async Task<ActionResult<ApiResponse<bool>>> Save([FromBody] SectionStandardDayDto dto)
    {
        var result = await _service.SaveAsync(dto);
        return Ok(ApiResponse<bool>.Ok(result));
    }
}
