using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.DTOs.Infrastructure;
using MES.Core.Interfaces.Infrastructure;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Api.Controllers.Infrastructure;

/// <summary>
/// 操作日志查询（只读；入口在用户管理页「操作日志」弹窗）
/// </summary>
[ApiController]
[Route("api/operation-log")]
[Authorize(Roles = Roles.Policies.UserView)]
public class OperationLogController : ControllerBase
{
    private readonly IOperationLogService _operationLogService;

    public OperationLogController(IOperationLogService operationLogService)
    {
        _operationLogService = operationLogService;
    }

    [HttpGet("list")]
    public async Task<ActionResult<ApiResponse<PagedResult<OperationLogDto>>>> GetPaged(
        [FromQuery] int pageIndex = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? keyword = null,
        [FromQuery] string? module = null,
        [FromQuery] string? operationType = null,
        [FromQuery] DateTime? dateFrom = null,
        [FromQuery] DateTime? dateTo = null,
        [FromQuery] bool isDescending = true)
    {
        var result = await _operationLogService.GetPagedAsync(pageIndex, pageSize, keyword, module, operationType, dateFrom, dateTo, isDescending);
        return Ok(ApiResponse<PagedResult<OperationLogDto>>.Ok(result, "查询成功"));
    }
}
