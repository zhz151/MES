using MES.Core.DTOs.Infrastructure;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 操作日志查询 API 封装（只读）
/// </summary>
public class OperationLogService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.OperationLog;

    public OperationLogService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<OperationLogDto>>> GetPagedAsync(
        int pageIndex,
        int pageSize,
        string? keyword = null,
        string? module = null,
        string? operationType = null,
        DateTime? dateFrom = null,
        DateTime? dateTo = null,
        bool isDescending = true)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={pageIndex}&pageSize={pageSize}&isDescending={(isDescending ? "true" : "false")}";
            if (!string.IsNullOrWhiteSpace(keyword))
                url += $"&keyword={Uri.EscapeDataString(keyword)}";
            if (!string.IsNullOrWhiteSpace(module))
                url += $"&module={Uri.EscapeDataString(module)}";
            if (!string.IsNullOrWhiteSpace(operationType))
                url += $"&operationType={Uri.EscapeDataString(operationType)}";
            if (dateFrom.HasValue)
                url += $"&dateFrom={dateFrom.Value:yyyy-MM-dd}";
            if (dateTo.HasValue)
                url += $"&dateTo={dateTo.Value:yyyy-MM-dd}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<OperationLogDto>>>(url)
                   ?? ApiResponse<PagedResult<OperationLogDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<OperationLogDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
