using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Order;

namespace MES.Blazor.Services;

public class SubcontractOrderService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.Subcontract;

    public SubcontractOrderService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<SubcontractOrderDto>>> GetPagedAsync(QueryParams query, string? status = null, DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";
            if (!string.IsNullOrEmpty(query.Keyword)) url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (!string.IsNullOrEmpty(status)) url += $"&status={Uri.EscapeDataString(status)}";
            if (dateFrom.HasValue) url += $"&dateFrom={dateFrom.Value:yyyy-MM-dd}";
            if (dateTo.HasValue) url += $"&dateTo={dateTo.Value:yyyy-MM-dd}";
            if (query.Filters is { Count: > 0 }) url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<SubcontractOrderDto>>>(url)
                   ?? ApiResponse<PagedResult<SubcontractOrderDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<SubcontractOrderDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<SubcontractOrderDto>> GetByIdAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<SubcontractOrderDto>>($"{BaseUrl}/{id}")
                   ?? ApiResponse<SubcontractOrderDto>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<SubcontractOrderDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<SubcontractOrderDto>> CreateAsync(CreateSubcontractOrderRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateSubcontractOrderRequest, ApiResponse<SubcontractOrderDto>>(BaseUrl, request)
                   ?? ApiResponse<SubcontractOrderDto>.Fail("创建失败");
        }
        catch (Exception ex) { return ApiResponse<SubcontractOrderDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<SubcontractOrderDto>> UpdateAsync(int id, UpdateSubcontractOrderRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateSubcontractOrderRequest, ApiResponse<SubcontractOrderDto>>($"{BaseUrl}/{id}", request)
                   ?? ApiResponse<SubcontractOrderDto>.Fail("更新失败");
        }
        catch (Exception ex) { return ApiResponse<SubcontractOrderDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<object>> UpdateStatusAsync(int id, UpdateOrderStatusRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateOrderStatusRequest, ApiResponse<object>>($"{BaseUrl}/{id}/status", request)
                   ?? ApiResponse<object>.Fail("状态更新失败");
        }
        catch (Exception ex) { return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

    public async Task<ApiResponse<List<ProcurementStatusDto>>> GetProcurementStatusAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<ProcurementStatusDto>>>($"{BaseUrl}/procurement-status")
                   ?? ApiResponse<List<ProcurementStatusDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<ProcurementStatusDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<List<OrderMismatchInfo>>> GetMismatchedOrdersAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<OrderMismatchInfo>>>($"{BaseUrl}/mismatched-orders")
                   ?? ApiResponse<List<OrderMismatchInfo>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<OrderMismatchInfo>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 获取筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetFilterContextsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/filter-contexts")
                   ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex) { return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 子项执行查询 ==========

    public async Task<ApiResponse<PagedResult<SubcontractReturnItemListDto>>> GetReturnItemListAsync(QueryParams query, string? status = null, SubcontractPiercingLinkFilterDto? linkFilter = null)
    {
        try
        {
            var url = $"{BaseUrl}/return-items/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";
            if (!string.IsNullOrEmpty(query.Keyword)) url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (!string.IsNullOrEmpty(status)) url += $"&status={Uri.EscapeDataString(status)}";
            if (query.Filters is { Count: > 0 }) url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            if (linkFilter != null) url += $"&linkFilter={Uri.EscapeDataString(JsonSerializer.Serialize(linkFilter))}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<SubcontractReturnItemListDto>>>(url)
                   ?? ApiResponse<PagedResult<SubcontractReturnItemListDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<SubcontractReturnItemListDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetReturnItemFilterContextsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/return-items/filter-contexts")
                   ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex) { return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 圆钢穿孔汇总（按子项聚合） ==========

    public async Task<ApiResponse<List<SubcontractPiercingPendingDto>>> GetPiercingPendingAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<SubcontractPiercingPendingDto>>>($"{BaseUrl}/piercing-pending")
                   ?? ApiResponse<List<SubcontractPiercingPendingDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<SubcontractPiercingPendingDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<SubcontractPiercingInProgressResultDto>> GetPiercingInProgressAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<SubcontractPiercingInProgressResultDto>>($"{BaseUrl}/piercing-in-progress")
                   ?? ApiResponse<SubcontractPiercingInProgressResultDto>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<SubcontractPiercingInProgressResultDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<SubcontractPiercingMonthlyResultDto>> GetPiercingMonthlyAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<SubcontractPiercingMonthlyResultDto>>($"{BaseUrl}/piercing-monthly")
                   ?? ApiResponse<SubcontractPiercingMonthlyResultDto>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<SubcontractPiercingMonthlyResultDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>在穿孔二维表单元格下钻（委外单位/加工规格传 null 或空串 = 不限该维度；urgencyKey null=不限、""=未分级）。</summary>
    public async Task<ApiResponse<List<InProgressOrderDto>>> GetPiercingInProgressOrdersAsync(string? supplierName, string? processSpec, string? urgencyKey = null)
    {
        try
        {
            var url = $"{BaseUrl}/piercing-in-progress-orders"
                    + $"?supplierName={Uri.EscapeDataString(supplierName ?? "")}"
                    + $"&processSpec={Uri.EscapeDataString(processSpec ?? "")}";
            if (urgencyKey == "")
                url += "&unclassified=true";
            else if (!string.IsNullOrEmpty(urgencyKey))
                url += $"&urgencyKey={Uri.EscapeDataString(urgencyKey)}";
            return await _http.GetFromJsonAsync<ApiResponse<List<InProgressOrderDto>>>(url)
                   ?? ApiResponse<List<InProgressOrderDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<InProgressOrderDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

}
