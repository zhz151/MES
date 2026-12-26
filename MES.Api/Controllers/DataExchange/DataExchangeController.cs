using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MES.Core.Models;
using MES.Shared.Constants;
using MES.Core.Interfaces.DataExchange;

namespace MES.Api.Controllers.DataExchange;

/// <summary>
/// 数据导入导出控制器
/// </summary>
[ApiController]
[Route("api/data-exchange")]
[Authorize]
public class DataExchangeController : ControllerBase
{
    private readonly IDataExchangeService _service;
    private readonly IDataClearService _clearService;
    private readonly ILogger<DataExchangeController> _logger;

    public DataExchangeController(IDataExchangeService service, IDataClearService clearService, ILogger<DataExchangeController> logger)
    {
        _service = service;
        _clearService = clearService;
        _logger = logger;
    }

    /// <summary>
    /// 获取所有支持的实体类型列表
    /// </summary>
    [HttpGet("entities")]
    [Authorize(Roles = Roles.Policies.DataToolView)]
    public async Task<ActionResult<ApiResponse<List<EntityInfo>>>> GetEntities()
    {
        var entities = await _service.GetEntitiesAsync();
        return Ok(ApiResponse<List<EntityInfo>>.Ok(entities, "查询成功"));
    }

    /// <summary>
    /// 导出实体数据为 Excel
    /// </summary>
    [HttpGet("export/{entityKey}")]
    [Authorize(Roles = Roles.Policies.DataToolView)]
    public async Task<IActionResult> Export(string entityKey)
    {
        var data = await _service.ExportAsync(entityKey);
        var displayName = _service.GetEntityDisplayName(entityKey);
        var fileName = $"{displayName}_{DateTime.Today:yyyyMMdd}.xlsx";

        return File(data, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }

    /// <summary>
    /// 下载导入模板
    /// </summary>
    [HttpGet("template/{entityKey}")]
    [Authorize(Roles = Roles.Policies.DataToolView)]
    public async Task<IActionResult> Template(string entityKey)
    {
        var data = await _service.GenerateTemplateAsync(entityKey);
        var displayName = _service.GetEntityDisplayName(entityKey);
        var fileName = $"{displayName}_模板.xlsx";

        return File(data, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }

    /// <summary>
    /// 预览导入结果（不写入数据库）
    /// </summary>
    [HttpPost("preview/{entityKey}")]
    [Authorize(Roles = Roles.Policies.DataToolView)]
    public async Task<ActionResult<ApiResponse<ImportPreviewResult>>> Preview(
        string entityKey, IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(ApiResponse<ImportPreviewResult>.Fail("请选择文件"));

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var data = ms.ToArray();

        var result = await _service.PreviewAsync(entityKey, data, User.Identity?.Name);
        return Ok(ApiResponse<ImportPreviewResult>.Ok(result, "预览完成"));
    }

    /// <summary>
    /// 确认导入
    /// </summary>
    [HttpPost("import/{entityKey}")]
    [Authorize(Roles = Roles.Policies.DataToolEdit)]
    public async Task<ActionResult<ApiResponse<ImportResult>>> Import(
        string entityKey, IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(ApiResponse<ImportResult>.Fail("请选择文件"));

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var data = ms.ToArray();

        var result = await _service.ImportAsync(entityKey, data, User.Identity?.Name);
        var message = result.HasRolledBack
            ? $"导入失败，已回滚。共 {result.TotalRows} 行全部失败。"
            : $"导入完成: 成功 {result.SuccessCount}，失败 {result.FailedCount}";
        return Ok(ApiResponse<ImportResult>.Ok(result, message));
    }

    /// <summary>
    /// 一键修复所有系统计算字段
    /// </summary>
    [HttpPost("fix-all-system-fields")]
    [Authorize(Roles = Roles.Policies.DataToolDelete)]
    public async Task<ActionResult<ApiResponse<DataFixReport>>> FixAllSystemFields()
    {
        var report = await _service.FixAllSystemFieldsAsync();
        _logger.LogInformation("全字段修复完成，总计 {Total} 条", report.Total);
        return Ok(ApiResponse<DataFixReport>.Ok(report,
            $"修复完成：生产模式连续化 {report.ProcessGroupSectionNumbersFixed} 处，组内序号 {report.SequenceNumbersFixed} 条，工段委外状态 {report.OutsourceStatusFixed} 条，批次跟踪 {report.BatchTrackingFixed} 条，设备日期/运行状态 {report.EquipmentFixed} 台，订单快照 {report.SalesOrderSnapshotFixed} 条，订单项次派生 {report.OrderItemDerivedFixed} 条，工单派生 {report.WorkOrderDerivedFixed} 条，委外制成品状态 {report.SubcontractFinishedStatusFixed} 条，库存定尺匹配 {report.InventoryCutLengthMatchFixed} 条，用料计划派生 {report.MaterialPlanDerivedFixed} 条，受托加工库结余 {report.EntrustedInventoryFixed} 条"));
    }

    /// <summary>
    /// 清空数据预览（按档位/单表统计行数、阻塞与级联，不执行删除）
    /// </summary>
    [HttpPost("clear-preview")]
    [Authorize(Roles = Roles.Policies.DataToolDelete)]
    public async Task<ActionResult<ApiResponse<DataClearPreview>>> ClearPreview([FromBody] DataClearRequest request)
    {
        if (request == null || (string.IsNullOrWhiteSpace(request.Group) && string.IsNullOrWhiteSpace(request.EntityKey)))
            return BadRequest(ApiResponse<DataClearPreview>.Fail("请指定要清空的档位或数据表"));

        var preview = await _clearService.PreviewAsync(request);
        var message = preview.CanExecute
            ? $"共 {preview.TotalRows} 行待清空"
            : preview.Message ?? "存在阻塞项";
        return Ok(ApiResponse<DataClearPreview>.Ok(preview, message));
    }

    /// <summary>
    /// 执行清空数据（按档位/单表/一键清空，事务内删除）
    /// </summary>
    [HttpPost("clear")]
    [Authorize(Roles = Roles.Policies.DataToolDelete)]
    public async Task<ActionResult<ApiResponse<DataClearResult>>> Clear([FromBody] DataClearRequest request)
    {
        if (request == null || (string.IsNullOrWhiteSpace(request.Group) && string.IsNullOrWhiteSpace(request.EntityKey)))
            return BadRequest(ApiResponse<DataClearResult>.Fail("请指定要清空的档位或数据表"));

        var result = await _clearService.ClearAsync(request);
        _logger.LogInformation("数据清空完成：{Title}，共删除 {Total} 行，用户账号 {Accounts} 个",
            result.Title, result.TotalDeleted, result.AccountsDeleted);
        return Ok(ApiResponse<DataClearResult>.Ok(result,
            $"清空完成：共删除 {result.TotalDeleted} 行"));
    }
}
