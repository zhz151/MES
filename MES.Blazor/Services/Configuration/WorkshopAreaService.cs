using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Configuration;

namespace MES.Blazor.Services;

/// <summary>
/// 区域车间（本厂车间/区域）前端服务。后端存储为实体表 WorkshopArea（2026-12-25 自字典迁出）。
/// </summary>
public class WorkshopAreaService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.WorkshopArea;

    public WorkshopAreaService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<WorkshopAreaDto>>> GetPagedAsync(QueryParams query)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";
            if (!string.IsNullOrEmpty(query.Keyword))
                url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (query.Filters is { Count: > 0 })
                url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            var response = await _http.GetFromJsonAsync<ApiResponse<PagedResult<WorkshopAreaDto>>>(url);
            return response ?? ApiResponse<PagedResult<WorkshopAreaDto>>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PagedResult<WorkshopAreaDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>启用车间名称候选（巡检在产单位、设备所在区域、委外本厂车间下拉共用）</summary>
    public async Task<ApiResponse<List<string>>> GetOptionsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<string>>>($"{BaseUrl}/options")
                   ?? ApiResponse<List<string>>.Fail("获取车间候选失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<string>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<bool>> SaveAsync(WorkshopAreaDto dto)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<WorkshopAreaDto, ApiResponse<bool>>($"{BaseUrl}/save", dto);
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

    /// <summary>列头筛选上下文（ExcelFilter 下拉选项）</summary>
    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetFilterContextsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/filter-contexts")
                   ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
