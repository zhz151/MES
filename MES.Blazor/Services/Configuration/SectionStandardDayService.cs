using System.Text.Json;
using MES.Blazor.Helpers;
using MES.Core.DTOs.Configuration;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 周期-工段天数（「生产参数」菜单）。行集只含「系统参数 → 结构-工段」中已启用的工段。
/// </summary>
public class SectionStandardDayService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.SectionStandardDay;

    public SectionStandardDayService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<PagedResult<SectionStandardDayDto>>> GetPagedAsync(QueryParams query)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy ?? "DisplayOrder")}&isDescending={query.IsDescending}";
            if (!string.IsNullOrEmpty(query.Keyword))
                url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (query.Filters is { Count: > 0 })
                url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            var response = await _http.GetFromJsonAsync<ApiResponse<PagedResult<SectionStandardDayDto>>>(url);
            return response ?? ApiResponse<PagedResult<SectionStandardDayDto>>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PagedResult<SectionStandardDayDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<bool>> SaveAsync(SectionStandardDayDto dto)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<SectionStandardDayDto, ApiResponse<bool>>($"{BaseUrl}/save", dto);
            return response ?? ApiResponse<bool>.Fail("保存失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
