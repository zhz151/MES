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

    /// <summary>
    /// 委外制成品未完成二维表单元格下钻（与 in-progress 格值同源同口径）。
    /// supplierName = null 不限；urgencyKey = null 不限，空串 = 仅未分级（走后端 unclassified=true）。
    /// </summary>
    public async Task<ApiResponse<List<SubcontractFinishedInProgressOrderDto>>> GetInProgressOrdersAsync(
        string? supplierName, string? urgencyKey = null)
    {
        try
        {
            var url = $"{BaseUrl}/in-progress-orders?";
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(supplierName))
                parts.Add($"supplierName={Uri.EscapeDataString(supplierName)}");
            if (urgencyKey != null)
            {
                if (urgencyKey.Length == 0)
                    parts.Add("unclassified=true");
                else
                    parts.Add($"urgencyKey={Uri.EscapeDataString(urgencyKey)}");
            }
            url += string.Join("&", parts);
            return await _http.GetFromJsonAsync<ApiResponse<List<SubcontractFinishedInProgressOrderDto>>>(url)
                   ?? ApiResponse<List<SubcontractFinishedInProgressOrderDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<SubcontractFinishedInProgressOrderDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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
