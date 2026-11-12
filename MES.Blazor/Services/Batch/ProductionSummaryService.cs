using MES.Core.DTOs.Batch;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 生产量汇总前端服务（批次执行上下文）。
/// 数据源仅核心表，批次生产记录页与报表总览消费；计划排程页仍走 BatchPlanService。
/// </summary>
public class ProductionSummaryService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.ProductionSummary;

    public ProductionSummaryService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<List<BatchPlanSummaryRowDto>> GetRecentSummaryAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<BatchPlanSummaryRowDto>>>($"{BaseUrl}/recent");
            return response?.Data ?? new List<BatchPlanSummaryRowDto>();
        }
        catch
        {
            return new List<BatchPlanSummaryRowDto>();
        }
    }

    public async Task<List<BatchPlanMonthlySummaryRowDto>> GetMonthlySummaryAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<BatchPlanMonthlySummaryRowDto>>>($"{BaseUrl}/monthly");
            return response?.Data ?? new List<BatchPlanMonthlySummaryRowDto>();
        }
        catch
        {
            return new List<BatchPlanMonthlySummaryRowDto>();
        }
    }
}
