using MES.Core.DTOs.Auth;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 登录日志查询 API 封装（只读）
/// </summary>
public class LoginLogService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.LoginLog;

    public LoginLogService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<LoginLogDto>>> GetPagedAsync(
        int pageIndex,
        int pageSize,
        string? keyword = null,
        bool? success = null,
        DateTime? dateFrom = null,
        DateTime? dateTo = null,
        bool isDescending = true)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={pageIndex}&pageSize={pageSize}&isDescending={(isDescending ? "true" : "false")}";
            if (!string.IsNullOrWhiteSpace(keyword))
                url += $"&keyword={Uri.EscapeDataString(keyword)}";
            if (success.HasValue)
                url += $"&success={(success.Value ? "true" : "false")}";
            if (dateFrom.HasValue)
                url += $"&dateFrom={dateFrom.Value:yyyy-MM-dd}";
            if (dateTo.HasValue)
                url += $"&dateTo={dateTo.Value:yyyy-MM-dd}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<LoginLogDto>>>(url)
                   ?? ApiResponse<PagedResult<LoginLogDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<LoginLogDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
