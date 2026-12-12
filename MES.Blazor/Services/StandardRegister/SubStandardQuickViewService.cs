using System.Text.Json;
using MES.Core.Models;
using MES.Shared.Constants;
using MES.Core.DTOs.StandardRegister;

namespace MES.Blazor.Services;

public class SubStandardQuickViewService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.SubStandardQuickView;

    public SubStandardQuickViewService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<SubStandardQuickViewDto>>> GetPagedAsync(QueryParams query)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";
            if (!string.IsNullOrEmpty(query.Keyword)) url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (query.Filters is { Count: > 0 }) url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<SubStandardQuickViewDto>>>(url)
                   ?? ApiResponse<PagedResult<SubStandardQuickViewDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<SubStandardQuickViewDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<SubStandardQuickViewDto>> CreateAsync(CreateSubStandardQuickViewRequest request)
    {
        try { return await _http.PostAsJsonAsync<CreateSubStandardQuickViewRequest, ApiResponse<SubStandardQuickViewDto>>(BaseUrl, request) ?? ApiResponse<SubStandardQuickViewDto>.Fail("创建失败"); }
        catch (Exception ex) { return ApiResponse<SubStandardQuickViewDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<SubStandardQuickViewDto>> UpdateAsync(int id, UpdateSubStandardQuickViewRequest request)
    {
        try { return await _http.PutAsJsonAsync<UpdateSubStandardQuickViewRequest, ApiResponse<SubStandardQuickViewDto>>($"{BaseUrl}/{id}", request) ?? ApiResponse<SubStandardQuickViewDto>.Fail("更新失败"); }
        catch (Exception ex) { return ApiResponse<SubStandardQuickViewDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<object>> DeleteAsync(int id)
    {
        try { return await _http.DeleteFromJsonAsync<ApiResponse<object>>($"{BaseUrl}/{id}") ?? ApiResponse<object>.Fail("删除失败"); }
        catch (Exception ex) { return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<List<string>>> GetChemicalCompositionOptionsAsync()
    {
        try { return await _http.GetFromJsonAsync<ApiResponse<List<string>>>($"{BaseUrl}/chemical-composition-options") ?? ApiResponse<List<string>>.Fail("获取检验标准候选失败"); }
        catch (Exception ex) { return ApiResponse<List<string>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>按标准号取子标准速览（检验标准自动匹配用；未命中 Data 为 null）</summary>
    public async Task<ApiResponse<SubStandardQuickViewDto?>> GetByStandardNoAsync(string standardNo)
    {
        try { return await _http.GetFromJsonAsync<ApiResponse<SubStandardQuickViewDto?>>($"{BaseUrl}/by-standard-no/{Uri.EscapeDataString(standardNo)}") ?? ApiResponse<SubStandardQuickViewDto?>.Fail("获取子标准失败"); }
        catch (Exception ex) { return ApiResponse<SubStandardQuickViewDto?>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>各理化检测项目列去重候选值（「检验标准」下拉用）</summary>
    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetTestStandardOptionsAsync()
    {
        try { return await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/test-standard-options") ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取检验标准候选失败"); }
        catch (Exception ex) { return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetFilterContextsAsync()
    {
        try { return await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/filter-contexts") ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败"); }
        catch (Exception ex) { return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
