using MES.Core.Exceptions;
using MES.Core.Models;

namespace MES.Services.DataExchange;

/// <summary>
/// 数据导入导出服务 Facade
/// </summary>
public class DataExchangeService : IDataExchangeService
{
    private readonly IDataImportService _importService;
    private readonly IDataExportService _exportService;
    private readonly IDataFixService _fixService;
    private readonly IUnitAccessConfigService _unitAccessService;
    private readonly ICurrentUser _currentUser;

    public DataExchangeService(
        IDataImportService importService,
        IDataExportService exportService,
        IDataFixService fixService,
        IUnitAccessConfigService unitAccessService,
        ICurrentUser currentUser)
    {
        _importService = importService;
        _exportService = exportService;
        _fixService = fixService;
        _unitAccessService = unitAccessService;
        _currentUser = currentUser;
    }

    public async Task<List<EntityInfo>> GetEntitiesAsync()
    {
        var all = DataExchangeRegistry.GetEntities();
        var allowed = await GetAllowedEntityKeysAsync();
        if (allowed is null) return all;
        return all.Where(e => allowed.Contains(e.Key)).ToList();
    }

    public string GetEntityDisplayName(string entityKey)
    {
        return DataExchangeRegistry.GetEntityDisplayName(entityKey);
    }

    public async Task<byte[]> ExportAsync(string entityKey)
    {
        await EnsureEntityAllowedAsync(entityKey);
        return await _exportService.ExportAsync(entityKey);
    }

    public async Task<byte[]> GenerateTemplateAsync(string entityKey)
    {
        await EnsureEntityAllowedAsync(entityKey);
        return await _exportService.GenerateTemplateAsync(entityKey);
    }

    public async Task<ImportPreviewResult> PreviewAsync(string entityKey, byte[] fileData, string? userName)
    {
        await EnsureEntityAllowedAsync(entityKey);
        return await _importService.PreviewAsync(entityKey, fileData, userName);
    }

    public async Task<ImportResult> ImportAsync(string entityKey, byte[] fileData, string? userName)
    {
        await EnsureEntityAllowedAsync(entityKey);
        return await _importService.ImportAsync(entityKey, fileData, userName);
    }

    /// <summary>
    /// 一键修复所有系统计算字段
    /// </summary>
    public async Task<DataFixReport> FixAllSystemFieldsAsync()
    {
        return await _fixService.FixAllAsync();
    }

    /// <summary>
    /// 当前用户允许使用的实体 Key 集合。null = 不限制：
    /// 超级管理员 / 无单位授权配置行 / 无 HttpContext 的系统内部调用。
    /// </summary>
    private async Task<HashSet<string>?> GetAllowedEntityKeysAsync()
    {
        if (_currentUser.IsAdmin()) return null;
        var userName = _currentUser.GetUserName();
        // 仅显式 "system"（无 HttpContext 的后台/系统内部调用）不限制；
        // 已登录用户即使用户名解析为空（如 Email 为 NULL 的账号）也必须按单位白名单过滤，不得 fail-open。
        if (string.Equals(userName?.Trim(), "system", StringComparison.OrdinalIgnoreCase))
            return null;
        var snapshot = await _unitAccessService.GetSnapshotAsync();
        if (snapshot is null) return null;
        return new HashSet<string>(snapshot.AllowedDataEntities, StringComparer.OrdinalIgnoreCase);
    }

    private async Task EnsureEntityAllowedAsync(string entityKey)
    {
        var allowed = await GetAllowedEntityKeysAsync();
        if (allowed is null) return;
        if (string.IsNullOrWhiteSpace(entityKey) || !allowed.Contains(entityKey))
            throw new BusinessException("该数据类型未向使用单位开放");
    }
}
