using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Quality;

namespace MES.Blazor.Services;

/// <summary>
/// 无损检验报告（涡流/超声波）前端服务（2026-11-01）。
/// </summary>
public class NdtInspectionReportService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.NdtInspectionReport;

    public NdtInspectionReportService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<NdtInspectionReportDto>>> GetAllAsync(int pageIndex = 1, int pageSize = 20, string? keyword = null, string? sortBy = null, bool isDescending = true, DateTime? inspectionDateFrom = null, DateTime? inspectionDateTo = null, string? filters = null)
    {
        try
        {
            var url = $"{BaseUrl}/all?pageIndex={pageIndex}&pageSize={pageSize}&isDescending={isDescending.ToString().ToLower()}";
            if (!string.IsNullOrEmpty(keyword)) url += $"&keyword={Uri.EscapeDataString(keyword)}";
            if (!string.IsNullOrEmpty(sortBy)) url += $"&sortBy={Uri.EscapeDataString(sortBy)}";
            if (inspectionDateFrom.HasValue) url += $"&inspectionDateFrom={inspectionDateFrom.Value:yyyy-MM-dd}";
            if (inspectionDateTo.HasValue) url += $"&inspectionDateTo={inspectionDateTo.Value:yyyy-MM-dd}";
            if (!string.IsNullOrEmpty(filters)) url += $"&filters={Uri.EscapeDataString(filters)}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<NdtInspectionReportDto>>>(url)
                   ?? ApiResponse<PagedResult<NdtInspectionReportDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<NdtInspectionReportDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<NdtInspectionReportDto>> GetByIdAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<NdtInspectionReportDto>>($"{BaseUrl}/{id}")
                   ?? ApiResponse<NdtInspectionReportDto>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<NdtInspectionReportDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<NdtInspectionReportDto>> UpdateAsync(int id, UpdateNdtInspectionReportRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateNdtInspectionReportRequest, ApiResponse<NdtInspectionReportDto>>($"{BaseUrl}/{id}", request)
                   ?? ApiResponse<NdtInspectionReportDto>.Fail("更新失败");
        }
        catch (Exception ex) { return ApiResponse<NdtInspectionReportDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

    public async Task<ApiResponse<List<NdtInspectionReportDto>>> BatchCreateAsync(List<CreateNdtInspectionReportRequest> requests)
    {
        try
        {
            return await _http.PostAsJsonAsync<List<CreateNdtInspectionReportRequest>, ApiResponse<List<NdtInspectionReportDto>>>($"{BaseUrl}/batch", requests)
                   ?? ApiResponse<List<NdtInspectionReportDto>>.Fail("批量创建失败");
        }
        catch (Exception ex) { return ApiResponse<List<NdtInspectionReportDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

    public async Task<ApiResponse<List<PendingNdtInspectionRecordDto>>> GetPendingRecordsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<PendingNdtInspectionRecordDto>>>($"{BaseUrl}/pending-records")
                   ?? ApiResponse<List<PendingNdtInspectionRecordDto>>.Fail("获取待建无损检验记录失败");
        }
        catch (Exception ex) { return ApiResponse<List<PendingNdtInspectionRecordDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
