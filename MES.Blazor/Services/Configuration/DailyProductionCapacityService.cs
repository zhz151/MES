using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Configuration;

namespace MES.Blazor.Services;

public class DailyProductionCapacityService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.DailyProductionCapacity;

    public DailyProductionCapacityService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<DailyProductionCapacityDto>>> GetPagedAsync(QueryParams query)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";
            if (!string.IsNullOrEmpty(query.Keyword))
                url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (query.Filters is { Count: > 0 })
                url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            var response = await _http.GetFromJsonAsync<ApiResponse<PagedResult<DailyProductionCapacityDto>>>(url);
            return response ?? ApiResponse<PagedResult<DailyProductionCapacityDto>>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PagedResult<DailyProductionCapacityDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<List<DailyProductionCapacityDto>>> GetAllAsync()
    {
        try
        {
            var url = $"{BaseUrl}/all";
            var response = await _http.GetFromJsonAsync<ApiResponse<List<DailyProductionCapacityDto>>>(url);
            return response ?? ApiResponse<List<DailyProductionCapacityDto>>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<DailyProductionCapacityDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<bool>> SaveAsync(DailyProductionCapacityDto dto)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<DailyProductionCapacityDto, ApiResponse<bool>>($"{BaseUrl}/save", dto);
            return response ?? ApiResponse<bool>.Fail("保存失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<bool>> DeleteAsync(int id)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<object?, ApiResponse<bool>>($"{BaseUrl}/delete/{id}", null);
            return response ?? ApiResponse<bool>.Fail("删除失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
