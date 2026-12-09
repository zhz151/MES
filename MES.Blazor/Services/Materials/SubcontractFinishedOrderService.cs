using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Materials;

namespace MES.Blazor.Services;

/// <summary>
/// 委外制成品单（扁平单行，出库/回收均按 WZ 单号关联）。
/// </summary>
public class SubcontractFinishedOrderService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.SubcontractFinished;

    public SubcontractFinishedOrderService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<SubcontractFinishedOrderDto>>> GetPagedAsync(
        QueryParams query, string? status = null, DateTime? dateFrom = null, DateTime? dateTo = null,
        SubcontractFinishedLinkFilterDto? linkFilter = null)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";
            if (!string.IsNullOrEmpty(query.Keyword)) url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (!string.IsNullOrEmpty(status)) url += $"&status={Uri.EscapeDataString(status)}";
            if (dateFrom.HasValue) url += $"&dateFrom={dateFrom.Value:yyyy-MM-dd}";
            if (dateTo.HasValue) url += $"&dateTo={dateTo.Value:yyyy-MM-dd}";
            if (query.Filters is { Count: > 0 }) url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            if (linkFilter != null) url += $"&linkFilter={Uri.EscapeDataString(JsonSerializer.Serialize(linkFilter))}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<SubcontractFinishedOrderDto>>>(url)
                   ?? ApiResponse<PagedResult<SubcontractFinishedOrderDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<SubcontractFinishedOrderDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<SubcontractFinishedInProgressResultDto>> GetInProgressAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<SubcontractFinishedInProgressResultDto>>($"{BaseUrl}/in-progress")
                   ?? ApiResponse<SubcontractFinishedInProgressResultDto>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<SubcontractFinishedInProgressResultDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<SubcontractFinishedMonthlyResultDto>> GetMonthlyAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<SubcontractFinishedMonthlyResultDto>>($"{BaseUrl}/monthly")
                   ?? ApiResponse<SubcontractFinishedMonthlyResultDto>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<SubcontractFinishedMonthlyResultDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<SubcontractFinishedOrderDto>> GetByIdAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<SubcontractFinishedOrderDto>>($"{BaseUrl}/{id}")
                   ?? ApiResponse<SubcontractFinishedOrderDto>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<SubcontractFinishedOrderDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<SubcontractFinishedOrderDto>> CreateAsync(CreateSubcontractFinishedOrderRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateSubcontractFinishedOrderRequest, ApiResponse<SubcontractFinishedOrderDto>>(BaseUrl, request)
                   ?? ApiResponse<SubcontractFinishedOrderDto>.Fail("创建失败");
        }
        catch (Exception ex) { return ApiResponse<SubcontractFinishedOrderDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<SubcontractFinishedOrderDto>> UpdateAsync(int id, UpdateSubcontractFinishedOrderRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateSubcontractFinishedOrderRequest, ApiResponse<SubcontractFinishedOrderDto>>($"{BaseUrl}/{id}", request)
                   ?? ApiResponse<SubcontractFinishedOrderDto>.Fail("更新失败");
        }
        catch (Exception ex) { return ApiResponse<SubcontractFinishedOrderDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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
