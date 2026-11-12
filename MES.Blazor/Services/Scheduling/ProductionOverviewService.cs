using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Scheduling;

namespace MES.Blazor.Services;

/// <summary>
/// 订单总况前端服务
/// </summary>
public class ProductionOverviewService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.ProductionOverview;

    public ProductionOverviewService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<ProductionOverviewDto>> GetOverviewAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<ProductionOverviewDto>>($"{BaseUrl}/overview");
            return response ?? ApiResponse<ProductionOverviewDto>.Fail("获取订单总况失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<ProductionOverviewDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
