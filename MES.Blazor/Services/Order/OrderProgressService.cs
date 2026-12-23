using MES.Core.DTOs.Order;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 订单进度树客户端（只读）
/// </summary>
public class OrderProgressService
{
    private readonly AuthHttpClient _http;

    public OrderProgressService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<OrderProgressTreeDto?>> GetAsync(string salesOrderNo)
    {
        try
        {
            var url = $"{ApiEndpoints.OrderProgress}?salesOrderNo={Uri.EscapeDataString(salesOrderNo)}";
            var response = await _http.GetFromJsonAsync<ApiResponse<OrderProgressTreeDto?>>(url);
            return response ?? ApiResponse<OrderProgressTreeDto?>.Fail("获取订单进度树失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<OrderProgressTreeDto?>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>首页订单进度查询卡：关键字（订单号 / 客户简称 / 业务员）模糊搜索候选订单</summary>
    public async Task<ApiResponse<List<OrderProgressSearchItemDto>>> SearchAsync(string keyword)
    {
        try
        {
            var url = $"{ApiEndpoints.OrderProgress}/search?keyword={Uri.EscapeDataString(keyword)}";
            var response = await _http.GetFromJsonAsync<ApiResponse<List<OrderProgressSearchItemDto>>>(url);
            return response ?? ApiResponse<List<OrderProgressSearchItemDto>>.Fail("搜索订单失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<OrderProgressSearchItemDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
