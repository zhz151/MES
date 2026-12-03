using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Materials;

namespace MES.Blazor.Services;

/// <summary>
/// 受托加工登记（扁平单表，单号 + 项次；不走工单）。
/// </summary>
public class EntrustedProcessingService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.EntrustedProcessing;

    public EntrustedProcessingService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<EntrustedProcessingDto>>> GetPagedAsync(
        QueryParams query, string? status = null, DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";
            if (!string.IsNullOrEmpty(query.Keyword)) url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (!string.IsNullOrEmpty(status)) url += $"&status={Uri.EscapeDataString(status)}";
            if (dateFrom.HasValue) url += $"&dateFrom={dateFrom.Value:yyyy-MM-dd}";
            if (dateTo.HasValue) url += $"&dateTo={dateTo.Value:yyyy-MM-dd}";
            if (query.Filters is { Count: > 0 }) url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<EntrustedProcessingDto>>>(url)
                   ?? ApiResponse<PagedResult<EntrustedProcessingDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<EntrustedProcessingDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<List<EntrustedProcessingDto>>> CreateBatchAsync(CreateEntrustedProcessingBatchRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateEntrustedProcessingBatchRequest, ApiResponse<List<EntrustedProcessingDto>>>(BaseUrl, request)
                   ?? ApiResponse<List<EntrustedProcessingDto>>.Fail("登记失败");
        }
        catch (Exception ex) { return ApiResponse<List<EntrustedProcessingDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<List<EntrustedProcessingDto>>> GetBatchByOrderNoAsync(string orderNo)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<EntrustedProcessingDto>>>($"{BaseUrl}/{Uri.EscapeDataString(orderNo)}/batch")
                   ?? ApiResponse<List<EntrustedProcessingDto>>.Fail("获取整单失败");
        }
        catch (Exception ex) { return ApiResponse<List<EntrustedProcessingDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<List<EntrustedProcessingDto>>> UpdateBatchAsync(UpdateEntrustedProcessingBatchRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateEntrustedProcessingBatchRequest, ApiResponse<List<EntrustedProcessingDto>>>(BaseUrl, request)
                   ?? ApiResponse<List<EntrustedProcessingDto>>.Fail("保存失败");
        }
        catch (Exception ex) { return ApiResponse<List<EntrustedProcessingDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<object>> DeleteAsync(int id)
    {
        try
        {
            return await _http.DeleteFromJsonAsync<ApiResponse<object>>($"{BaseUrl}/{id}")
                   ?? ApiResponse<object>.Fail("删除失败");
        }
        catch (Exception ex) { return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
