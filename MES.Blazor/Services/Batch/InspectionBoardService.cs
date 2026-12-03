using MES.Core.DTOs.Batch;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 成检看板只读查询前端服务（批次执行上下文）。
/// 数据源仅核心表；报表总览等非计划上下文消费（成检计划页已于 2026-12-03 删除）。
/// </summary>
public class InspectionBoardService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.InspectionBoard;

    public InspectionBoardService(AuthHttpClient http)
    {
        _http = http;
    }

    /// <summary>待检批支重汇总（行=成品检验项，列=待检验/检验中/汇总）</summary>
    public async Task<List<FinalInspectionPlanSummaryRowDto>> GetSummaryAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<FinalInspectionPlanSummaryRowDto>>>($"{BaseUrl}/summary");
            return response?.Data ?? new List<FinalInspectionPlanSummaryRowDto>();
        }
        catch
        {
            return new List<FinalInspectionPlanSummaryRowDto>();
        }
    }
}
