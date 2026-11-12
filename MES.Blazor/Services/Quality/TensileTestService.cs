using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Quality;

namespace MES.Blazor.Services;

public class TensileTestService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.TensileTest;

    public TensileTestService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<TensileTestDto>>> GetAllAsync(int pageIndex = 1, int pageSize = 20, string? keyword = null, string? sortBy = null, bool isDescending = true, DateTime? inspectionDateFrom = null, DateTime? inspectionDateTo = null, string? filters = null)
    {
        try
        {
            var url = $"{BaseUrl}/all?pageIndex={pageIndex}&pageSize={pageSize}&isDescending={isDescending.ToString().ToLower()}";
            if (!string.IsNullOrEmpty(keyword)) url += $"&keyword={Uri.EscapeDataString(keyword)}";
            if (!string.IsNullOrEmpty(sortBy)) url += $"&sortBy={Uri.EscapeDataString(sortBy)}";
            if (inspectionDateFrom.HasValue) url += $"&inspectionDateFrom={inspectionDateFrom.Value:yyyy-MM-dd}";
            if (inspectionDateTo.HasValue) url += $"&inspectionDateTo={inspectionDateTo.Value:yyyy-MM-dd}";
            if (!string.IsNullOrEmpty(filters)) url += $"&filters={Uri.EscapeDataString(filters)}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<TensileTestDto>>>(url)
                   ?? ApiResponse<PagedResult<TensileTestDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<TensileTestDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<TensileTestDto>> UpdateAsync(int id, UpdateTensileTestRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateTensileTestRequest, ApiResponse<TensileTestDto>>($"{BaseUrl}/{id}", request)
                   ?? ApiResponse<TensileTestDto>.Fail("更新失败");
        }
        catch (Exception ex) { return ApiResponse<TensileTestDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

    public async Task<ApiResponse<List<TensileTestDto>>> BatchCreateAsync(List<CreateTensileTestRequest> requests)
    {
        try
        {
            return await _http.PostAsJsonAsync<List<CreateTensileTestRequest>, ApiResponse<List<TensileTestDto>>>($"{BaseUrl}/batch", requests)
                   ?? ApiResponse<List<TensileTestDto>>.Fail("批量创建失败");
        }
        catch (Exception ex) { return ApiResponse<List<TensileTestDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetFilterContextsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/filter-contexts")
                   ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex) { return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
