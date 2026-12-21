using MES.Core.Models;
using MES.Shared.Constants;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Scheduling;

namespace MES.Blazor.Services;

/// <summary>
/// 在产明细计划前端服务
/// </summary>
public class BatchPlanService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.BatchPlan;

    public BatchPlanService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<List<BatchPlanSummaryRowDto>> GetSummaryAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<BatchPlanSummaryRowDto>>>($"{BaseUrl}/summary");
            return response?.Data ?? new List<BatchPlanSummaryRowDto>();
        }
        catch
        {
            return new List<BatchPlanSummaryRowDto>();
        }
    }

    public async Task<List<BatchPlanDto>> GetAllByTabsAsync(IReadOnlyCollection<string>? sectionTabs)
    {
        try
        {
            var url = $"{BaseUrl}/all";
            var query = sectionTabs?
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => $"sectionTab={Uri.EscapeDataString(t)}")
                .ToList();
            if (query is { Count: > 0 })
                url += "?" + string.Join("&", query);
            var response = await _http.GetFromJsonAsync<ApiResponse<List<BatchPlanDto>>>(url);
            return response?.Data ?? new List<BatchPlanDto>();
        }
        catch
        {
            return new List<BatchPlanDto>();
        }
    }

    public async Task<Dictionary<string, int>> GetSectionTabCountsAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, int>>>($"{BaseUrl}/section-tab-counts");
            return response?.Data ?? new Dictionary<string, int>();
        }
        catch
        {
            return new Dictionary<string, int>();
        }
    }

    public async Task<List<BatchPlanSectionTabDto>> GetSectionTabOptionsAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<BatchPlanSectionTabDto>>>($"{BaseUrl}/section-tab-options");
            return response?.Data ?? new List<BatchPlanSectionTabDto>();
        }
        catch
        {
            return new List<BatchPlanSectionTabDto>();
        }
    }

    public async Task<List<UrgentBatchBoardDto>> GetGrabOrderBoardAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<UrgentBatchBoardDto>>>($"{BaseUrl}/grab-order-board");
            return response?.Data ?? new List<UrgentBatchBoardDto>();
        }
        catch
        {
            return new List<UrgentBatchBoardDto>();
        }
    }

}
