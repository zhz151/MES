using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.Enums;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.Infrastructure;

namespace MES.Blazor.Services;

public class OrderService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.Order;

    public OrderService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<PagedResult<SalesOrderListDto>>> GetPagedAsync(
        QueryParams query,
        bool? hasTechnicalRequirement = null,
        List<SalesOrderStatus>? statuses = null,
        DateTime? dateFrom = null,
        DateTime? dateTo = null,
        DateTime? deliveryDateFrom = null,
        DateTime? deliveryDateTo = null)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";

            if (!string.IsNullOrEmpty(query.Keyword))
                url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";

            if (hasTechnicalRequirement.HasValue)
                url += $"&technicalStatus={(hasTechnicalRequirement.Value ? "Edited" : "NotEdited")}";

            if (statuses != null && statuses.Any())
            {
                var statusParam = string.Join(",", statuses.Select(s => s.ToString()));
                url += $"&orderStatus={Uri.EscapeDataString(statusParam)}";
            }

            if (dateFrom.HasValue) url += $"&signDateFrom={dateFrom.Value:yyyy-MM-dd}";
            if (dateTo.HasValue) url += $"&signDateTo={dateTo.Value:yyyy-MM-dd}";

            if (deliveryDateFrom.HasValue) url += $"&deliveryDateFrom={deliveryDateFrom.Value:yyyy-MM-dd}";
            if (deliveryDateTo.HasValue) url += $"&deliveryDateTo={deliveryDateTo.Value:yyyy-MM-dd}";

            if (query.Filters is { Count: > 0 }) url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";

            var response = await _http.GetFromJsonAsync<ApiResponse<PagedResult<SalesOrderListDto>>>(url);
            return response ?? ApiResponse<PagedResult<SalesOrderListDto>>.Fail("获取订单列表失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PagedResult<SalesOrderListDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<SalesOrderDetailDto>> GetByIdAsync(int id)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<SalesOrderDetailDto>>($"{BaseUrl}/{id}");
            return response ?? ApiResponse<SalesOrderDetailDto>.Fail("获取订单详情失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<SalesOrderDetailDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 根据订单号获取订单ID
    /// </summary>
    public async Task<ApiResponse<int?>> GetIdByOrderNumberAsync(string orderNo)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<int?>>($"{BaseUrl}/by-number/{Uri.EscapeDataString(orderNo)}");
            return response ?? ApiResponse<int?>.Fail("获取订单ID失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<int?>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 获取下一个订单号（按编号规则预览，不占号）
    /// </summary>
    public async Task<ApiResponse<string>> GetNextOrderNumberAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<string>>($"{BaseUrl}/next-order-no");
            return response ?? ApiResponse<string>.Fail("获取下一个订单号失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<string>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<SalesOrderListDto>> CreateAsync(CreateSalesOrderRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<CreateSalesOrderRequest, ApiResponse<SalesOrderListDto>>(BaseUrl, request);
            return response ?? ApiResponse<SalesOrderListDto>.Fail("创建订单失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<SalesOrderListDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<SalesOrderListDto>> UpdateAsync(int id, UpdateSalesOrderRequest request)
    {
        try
        {
            var response = await _http.PutAsJsonAsync<UpdateSalesOrderRequest, ApiResponse<SalesOrderListDto>>($"{BaseUrl}/{id}", request);
            return response ?? ApiResponse<SalesOrderListDto>.Fail("更新订单失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<SalesOrderListDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<object>> DeleteAsync(int id)
    {
        try
        {
            var response = await _http.DeleteFromJsonAsync<ApiResponse<object>>($"{BaseUrl}/{id}");
            return response ?? ApiResponse<object>.Fail("删除订单失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<SaveAllOrderResponse>> SaveAllAsync(int id, SaveAllOrderRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<SaveAllOrderRequest, ApiResponse<SaveAllOrderResponse>>(
                $"{BaseUrl}/{id}/save-all", request);
            return response ?? ApiResponse<SaveAllOrderResponse>.Fail("批量保存失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<SaveAllOrderResponse>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 获取筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetFilterContextsAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/filter-contexts");
            return response ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 获取订单接单·出库及现负荷汇总（本年按月：接单量/出库量/库存完工/库存未完工）
    /// </summary>
    public async Task<ApiResponse<OrderInOutSummaryDto>> GetInOutSummaryAsync(int year)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<OrderInOutSummaryDto>>($"{BaseUrl}/in-out-summary?year={year}");
            return response ?? ApiResponse<OrderInOutSummaryDto>.Fail("获取订单接单·出库及现负荷汇总失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<OrderInOutSummaryDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 业务总况单元格下钻（订单级口径）：按单元格口径反查该格对应的订单清单（与汇总统计同源同口径）。
    /// 仅接单量 / 订单负荷量(实时) / 交期预估桶；出库量与成品库存两档为工单级口径，见 <see cref="GetInOutCellWorkOrdersAsync"/>。
    /// </summary>
    /// <param name="metric">口径标识（sign/load/estimate）</param>
    /// <param name="year">年份（sign 用）</param>
    /// <param name="month">月份 1-12；0 = 年度合计（sign 用）</param>
    /// <param name="table">交期预估表标识 complete/delay（estimate 用）</param>
    /// <param name="dateFrom">桶日期起始（含；estimate 用）</param>
    /// <param name="dateTo">桶日期结束（含；estimate 用）</param>
    public async Task<ApiResponse<List<OrderCellOrderDto>>> GetInOutCellOrdersAsync(
        string metric, int year = 0, int month = 0, string? table = null, DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        try
        {
            var query = $"in-out-summary/orders?metric={Uri.EscapeDataString(metric)}&year={year}&month={month}";
            if (!string.IsNullOrEmpty(table)) query += $"&table={Uri.EscapeDataString(table)}";
            if (dateFrom.HasValue) query += $"&dateFrom={dateFrom.Value:yyyy-MM-dd}";
            if (dateTo.HasValue) query += $"&dateTo={dateTo.Value:yyyy-MM-dd}";
            var response = await _http.GetFromJsonAsync<ApiResponse<List<OrderCellOrderDto>>>($"{BaseUrl}/{query}");
            return response ?? ApiResponse<List<OrderCellOrderDto>>.Fail("获取单元格订单清单失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<OrderCellOrderDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 业务总况单元格下钻（工单级口径）：出库量 / 成品库存(工单完工) / 成品库存(工单未完工) 对应的工单清单
    /// </summary>
    /// <param name="metric">口径标识（outbound/stock-completed/stock-uncompleted）</param>
    /// <param name="year">年份（outbound 用）</param>
    /// <param name="month">月份 1-12；0 = 年度合计（outbound 用）</param>
    public async Task<ApiResponse<List<OrderCellWorkOrderDto>>> GetInOutCellWorkOrdersAsync(string metric, int year = 0, int month = 0)
    {
        try
        {
            var query = $"in-out-summary/work-orders?metric={Uri.EscapeDataString(metric)}&year={year}&month={month}";
            var response = await _http.GetFromJsonAsync<ApiResponse<List<OrderCellWorkOrderDto>>>($"{BaseUrl}/{query}");
            return response ?? ApiResponse<List<OrderCellWorkOrderDto>>.Fail("获取单元格工单清单失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<OrderCellWorkOrderDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>获取订单交期预估（业务总况两小表：订单完成预估 / 延期交货订单预估）</summary>
    public async Task<ApiResponse<OrderDeliveryEstimateDto>> GetDeliveryEstimateAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<OrderDeliveryEstimateDto>>($"{BaseUrl}/delivery-estimate");
            return response ?? ApiResponse<OrderDeliveryEstimateDto>.Fail("获取订单交期预估失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<OrderDeliveryEstimateDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>获取生产投料产出（按订单完成月聚合，口径对齐订单进度树简化版）。日期区间两端皆空 = 默认最近 12 个月</summary>
    public async Task<ApiResponse<OrderThroughputSummaryDto>> GetThroughputSummaryAsync(
        DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        try
        {
            var parts = new List<string>();
            if (dateFrom.HasValue)
                parts.Add($"dateFrom={dateFrom.Value:yyyy-MM-dd}");
            if (dateTo.HasValue)
                parts.Add($"dateTo={dateTo.Value:yyyy-MM-dd}");
            var url = $"{ApiEndpoints.OrderThroughputSummary}?{string.Join("&", parts)}";
            var response = await _http.GetFromJsonAsync<ApiResponse<OrderThroughputSummaryDto>>(url);
            return response ?? ApiResponse<OrderThroughputSummaryDto>.Fail("获取生产投料产出失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<OrderThroughputSummaryDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 「工单数」单元格下钻明细（与月度行同口径）。默认模式传 month（yyyy-MM）；日期区间模式传 dateFrom/dateTo
    /// （任一端有值即生效、此时忽略 month）。
    /// </summary>
    public async Task<ApiResponse<List<OrderThroughputOrderDto>>> GetThroughputOrderDetailsAsync(
        string? month = null, DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        try
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(month))
                parts.Add($"month={Uri.EscapeDataString(month)}");
            if (dateFrom.HasValue)
                parts.Add($"dateFrom={dateFrom.Value:yyyy-MM-dd}");
            if (dateTo.HasValue)
                parts.Add($"dateTo={dateTo.Value:yyyy-MM-dd}");
            var url = $"{ApiEndpoints.OrderThroughputSummary}/orders?{string.Join("&", parts)}";
            var response = await _http.GetFromJsonAsync<ApiResponse<List<OrderThroughputOrderDto>>>(url);
            return response ?? ApiResponse<List<OrderThroughputOrderDto>>.Fail("获取生产投料产出明细失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<OrderThroughputOrderDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<List<OperationLogDto>>> GetOperationLogsAsync(int id)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<OperationLogDto>>>($"{BaseUrl}/{id}/operation-logs");
            return response ?? ApiResponse<List<OperationLogDto>>.Fail("获取操作日志失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<OperationLogDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}