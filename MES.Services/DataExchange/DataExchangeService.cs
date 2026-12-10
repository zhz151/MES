using MES.Core.Interfaces.DataExchange;
using MES.Core.Models;
using MES.Data;

namespace MES.Services.DataExchange;

/// <summary>
/// 数据导入导出服务 Facade
/// </summary>
public class DataExchangeService : IDataExchangeService
{
    private readonly IDataImportService _importService;
    private readonly IDataExportService _exportService;
    private readonly IDataFixService _fixService;

    public DataExchangeService(
        IDataImportService importService,
        IDataExportService exportService,
        IDataFixService fixService)
    {
        _importService = importService;
        _exportService = exportService;
        _fixService = fixService;
    }

    public Task<List<EntityInfo>> GetEntitiesAsync()
    {
        return Task.FromResult(DataExchangeRegistry.GetEntities());
    }

    public string GetEntityDisplayName(string entityKey)
    {
        return DataExchangeRegistry.GetEntityDisplayName(entityKey);
    }

    public Task<byte[]> ExportAsync(string entityKey)
        => _exportService.ExportAsync(entityKey);

    public Task<byte[]> GenerateTemplateAsync(string entityKey)
        => _exportService.GenerateTemplateAsync(entityKey);

    public Task<ImportPreviewResult> PreviewAsync(string entityKey, byte[] fileData, string? userName)
        => _importService.PreviewAsync(entityKey, fileData, userName);

    public Task<ImportResult> ImportAsync(string entityKey, byte[] fileData, string? userName)
        => _importService.ImportAsync(entityKey, fileData, userName);

    /// <summary>
    /// 一键修复所有系统计算字段
    /// </summary>
    public async Task<DataFixReport> FixAllSystemFieldsAsync()
    {
        return await _fixService.FixAllAsync();
    }
}
