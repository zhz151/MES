using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Shared.Constants;
using MES.Core.DTOs.Warehouse;
using MES.Core.Interfaces.Warehouse;

namespace MES.Api.Controllers.Warehouse;

[ApiController]
[Route("api/warehouse")]
[Authorize]
public class WarehouseController : ControllerBase
{
    private readonly IWarehouseService _service;

    public WarehouseController(IWarehouseService service)
    {
        _service = service;
    }

    [HttpGet("all")]
    [Authorize(Roles = Roles.Policies.InventoryLookupView)]
    public async Task<ActionResult<ApiResponse<List<WarehouseDto>>>> GetAll([FromQuery] bool onlyActive = true)
    {
        var result = await _service.GetAllAsync(onlyActive);
        return Ok(ApiResponse<List<WarehouseDto>>.Ok(result, "查询成功"));
    }

    [HttpGet("{id}")]
    [Authorize(Roles = Roles.Policies.WarehouseView)]
    public async Task<ActionResult<ApiResponse<WarehouseDto>>> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id);
        return Ok(ApiResponse<WarehouseDto>.Ok(result, "查询成功"));
    }

    [HttpPost]
    [Authorize(Roles = Roles.Policies.WarehouseEdit)]
    public async Task<ActionResult<ApiResponse<WarehouseDto>>> Create([FromBody] CreateWarehouseRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<WarehouseDto>.Fail("请求参数无效"));

        var result = await _service.CreateAsync(request);
        return Ok(ApiResponse<WarehouseDto>.Ok(result, "创建成功"));
    }

    [HttpPut("{id}")]
    [Authorize(Roles = Roles.Policies.WarehouseEdit)]
    public async Task<ActionResult<ApiResponse<WarehouseDto>>> Update(int id, [FromBody] UpdateWarehouseRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ApiResponse<WarehouseDto>.Fail("请求参数无效"));

        var result = await _service.UpdateAsync(id, request);
        return Ok(ApiResponse<WarehouseDto>.Ok(result, "更新成功"));
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = Roles.Policies.WarehouseDelete)]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(int id)
    {
        await _service.DeleteAsync(id);
        return Ok(ApiResponse<bool>.Ok(true, "删除成功"));
    }
}
