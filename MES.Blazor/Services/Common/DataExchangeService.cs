using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 数据导入导出前端服务
/// </summary>
public class DataExchangeService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.DataExchange;

    public DataExchangeService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<List<EntityInfo>>> GetEntitiesAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<EntityInfo>>>($"{BaseUrl}/entities");
            return response ?? ApiResponse<List<EntityInfo>>.Fail("获取实体列表失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<EntityInfo>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<byte[]> ExportAsync(string entityKey)
    {
        var url = $"{BaseUrl}/export/{entityKey}";
        return await _http.GetByteArrayAsync(url);
    }

    public async Task<byte[]> GetTemplateAsync(string entityKey)
    {
        var url = $"{BaseUrl}/template/{entityKey}";
        return await _http.GetByteArrayAsync(url);
    }

    public async Task<ApiResponse<ImportPreviewResult>> PreviewAsync(string entityKey, byte[] fileData, string fileName)
    {
        try
        {
            using var content = new MultipartFormDataContent();
            content.Add(new ByteArrayContent(fileData), "file", fileName);
            var url = $"{BaseUrl}/preview/{entityKey}";
            var response = await _http.PostMultipartAsync<ApiResponse<ImportPreviewResult>>(url, content);
            return response ?? ApiResponse<ImportPreviewResult>.Fail("预览失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<ImportPreviewResult>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<ImportResult>> ImportAsync(string entityKey, byte[] fileData, string fileName)
    {
        try
        {
            using var content = new MultipartFormDataContent();
            content.Add(new ByteArrayContent(fileData), "file", fileName);
            var url = $"{BaseUrl}/import/{entityKey}";
            var response = await _http.PostMultipartAsync<ApiResponse<ImportResult>>(url, content);
            return response ?? ApiResponse<ImportResult>.Fail("导入失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<ImportResult>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 一键修复所有系统计算字段
    /// </summary>
    public async Task<ApiResponse<DataFixReport>> FixAllSystemFieldsAsync()
    {
        try
        {
            var response = await _http.PostAsJsonWithLongTimeoutAsync<object?, ApiResponse<DataFixReport>>($"{BaseUrl}/fix-all-system-fields", null);
            return response ?? ApiResponse<DataFixReport>.Fail("请求失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<DataFixReport>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 清空数据预览（按档位/单表统计行数、阻塞与级联，不执行删除）
    /// </summary>
    public async Task<ApiResponse<DataClearPreview>> ClearPreviewAsync(DataClearRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<DataClearRequest, ApiResponse<DataClearPreview>>($"{BaseUrl}/clear-preview", request);
            return response ?? ApiResponse<DataClearPreview>.Fail("请求失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<DataClearPreview>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 执行清空数据（档位/单表/一键清空，事务内删除）
    /// </summary>
    public async Task<ApiResponse<DataClearResult>> ClearAsync(DataClearRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonWithLongTimeoutAsync<DataClearRequest, ApiResponse<DataClearResult>>($"{BaseUrl}/clear", request);
            return response ?? ApiResponse<DataClearResult>.Fail("请求失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<DataClearResult>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}

public class EntityInfo
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>上下文归类（由 DisplayName 前缀解析，如「订单」「扫码」）</summary>
    public string Context { get; set; } = "";

    /// <summary>清空档位键（Staff/Equipment/Partner/Business/None，None=不可清空）</summary>
    public string ClearGroup { get; set; } = "";
}

public class ImportPreviewResult
{
    public int TotalRows { get; set; }
    public int ValidCount { get; set; }
    public int ErrorCount { get; set; }
    public int DuplicateCount { get; set; }
    public int AddCount { get; set; }
    public int OverwriteCount { get; set; }
    public int InvalidIdCount { get; set; }
    public List<ImportRowResult> RowResults { get; set; } = new();
}

public class ImportRowResult
{
    public int RowNumber { get; set; }
    public string? Key { get; set; }
    public List<string> Errors { get; set; } = new();
    public bool IsDuplicate { get; set; }
    public bool IsValid { get; set; }
    public string RowAction { get; set; } = "新增";
    /// <summary>该行是否携带了 ID 列的值（有 ID 且命中则按 ID 覆盖）</summary>
    public bool HasId { get; set; }
    /// <summary>该行的处理说明（覆盖通道 / 新增原因），供预览界面展示</summary>
    public string? ActionNote { get; set; }
}

public class ImportResult
{
    public int TotalRows { get; set; }
    public int SuccessCount { get; set; }
    public int FailedCount { get; set; }
    public bool HasRolledBack { get; set; }
    public string? RollbackReason { get; set; }
    public List<ImportRowError> Errors { get; set; } = new();
    /// <summary>行级警告：导入成功但需人工跟进（不计入 FailedCount，不回滚）</summary>
    public List<ImportRowError> Warnings { get; set; } = new();
}

public class ImportRowError
{
    public int RowNumber { get; set; }
    public string Message { get; set; } = "";
}

/// <summary>清空数据请求（EntityKey 优先=单表清空；Group=档位键 或 All=一键删除全部四档）</summary>
public class DataClearRequest
{
    public string? Group { get; set; }
    public string? EntityKey { get; set; }
}

/// <summary>清空预览（不写入数据库）</summary>
public class DataClearPreview
{
    public string Mode { get; set; } = string.Empty;
    public string? Group { get; set; }
    public string? EntityKey { get; set; }
    public string Title { get; set; } = string.Empty;
    public long TotalRows { get; set; }
    public List<DataClearTablePreview> Tables { get; set; } = new();
    public List<DataClearBlock> Blocks { get; set; } = new();
    public List<DataClearCascadeInfo> Cascades { get; set; } = new();
    public int RelatedAccountCount { get; set; }
    public bool CanExecute => Blocks.Count == 0;
    public string? Message { get; set; }
}

public class DataClearTablePreview
{
    public string EntityKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public long RowCount { get; set; }
    public string ClearGroup { get; set; } = string.Empty;
}

public class DataClearBlock
{
    public string EntityKey { get; set; } = string.Empty;
    public string EntityDisplayName { get; set; } = string.Empty;
    public string ReferencedByEntityKey { get; set; } = string.Empty;
    public string ReferencedByDisplayName { get; set; } = string.Empty;
    public long RowCount { get; set; }
    public string Message { get; set; } = string.Empty;
}

public class DataClearCascadeInfo
{
    public string TableName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public long RowCount { get; set; }
}

public class DataClearResult
{
    public string Mode { get; set; } = string.Empty;
    public string? Group { get; set; }
    public string? EntityKey { get; set; }
    public string Title { get; set; } = string.Empty;
    public long TotalDeleted { get; set; }
    public List<DataClearTableResult> Tables { get; set; } = new();
    public List<DataClearCascadeInfo> Cascades { get; set; } = new();
    public int AccountsDeleted { get; set; }
    public List<string> SkippedAccounts { get; set; } = new();
    public bool ReadModelsCleared { get; set; }
    public long ReadModelsDeleted { get; set; }
    public bool CacheCleared { get; set; }
    public List<string> Warnings { get; set; } = new();
}

public class DataClearTableResult
{
    public string EntityKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public long DeletedCount { get; set; }
}
