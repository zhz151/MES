using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Scheduling;

namespace MES.Blazor.Services;

/// <summary>
/// 产检负荷总览前端服务
/// </summary>
public class ProductionOverviewService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.ProductionOverview;

    public ProductionOverviewService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<ProductionInspectionLoadDto>> GetInspectionLoadAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<ProductionInspectionLoadDto>>($"{BaseUrl}/inspection-load");
            return response ?? ApiResponse<ProductionInspectionLoadDto>.Fail("获取产检负荷总览失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<ProductionInspectionLoadDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
