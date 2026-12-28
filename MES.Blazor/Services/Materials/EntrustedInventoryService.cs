using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Materials;

namespace MES.Blazor.Services;

/// <summary>
/// 对外加工库台账（一张表，Stage 区分来料区/成品区）。
/// </summary>
public class EntrustedInventoryService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.EntrustedInventory;

    public EntrustedInventoryService(AuthHttpClient http) => _http = http;

    /// <summary>分页查询（按库区/客户/对外加工单/生产批号/入库日期筛选）。</summary>
    public async Task<ApiResponse<PagedResult<EntrustedInventoryDto>>> GetPagedAsync(
        EntrustedInventoryQueryParams query,
        string? stage = null,
        int? customerId = null,
        string? orderNo = null,
        string? processingBatchNo = null,
        bool? hasRemaining = null,
        DateTime? inboundDateFrom = null,
        DateTime? inboundDateTo = null)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";
            if (!string.IsNullOrEmpty(query.Keyword)) url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (!string.IsNullOrEmpty(stage)) url += $"&stage={Uri.EscapeDataString(stage)}";
            if (customerId.HasValue) url += $"&customerId={customerId.Value}";
            if (!string.IsNullOrEmpty(orderNo)) url += $"&orderNo={Uri.EscapeDataString(orderNo)}";
            if (!string.IsNullOrEmpty(processingBatchNo)) url += $"&processingBatchNo={Uri.EscapeDataString(processingBatchNo)}";
            if (hasRemaining.HasValue) url += $"&hasRemaining={hasRemaining.Value.ToString().ToLowerInvariant()}";
            if (inboundDateFrom.HasValue) url += $"&inboundDateFrom={inboundDateFrom.Value:yyyy-MM-dd}";
            if (inboundDateTo.HasValue) url += $"&inboundDateTo={inboundDateTo.Value:yyyy-MM-dd}";
            if (query.Filters is { Count: > 0 }) url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<EntrustedInventoryDto>>>(url)
                   ?? ApiResponse<PagedResult<EntrustedInventoryDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<EntrustedInventoryDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>出库历史分页（来料区出库 / 成品区出库）。</summary>
    public async Task<ApiResponse<PagedResult<EntrustedOutboundRecordDto>>> GetOutboundPagedAsync(
        EntrustedOutboundQueryParams query,
        string? stage = null,
        string? outboundType = null,
        string? orderNo = null,
        DateTime? outboundDateFrom = null,
        DateTime? outboundDateTo = null)
    {
        try
        {
            var url = $"{BaseUrl}/outbound-records?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";
            if (!string.IsNullOrEmpty(query.Keyword)) url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (!string.IsNullOrEmpty(stage)) url += $"&stage={Uri.EscapeDataString(stage)}";
            if (!string.IsNullOrEmpty(outboundType)) url += $"&outboundType={Uri.EscapeDataString(outboundType)}";
            if (!string.IsNullOrEmpty(orderNo)) url += $"&orderNo={Uri.EscapeDataString(orderNo)}";
            if (outboundDateFrom.HasValue) url += $"&outboundDateFrom={outboundDateFrom.Value:yyyy-MM-dd}";
            if (outboundDateTo.HasValue) url += $"&outboundDateTo={outboundDateTo.Value:yyyy-MM-dd}";
            if (query.Filters is { Count: > 0 }) url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<EntrustedOutboundRecordDto>>>(url)
                   ?? ApiResponse<PagedResult<EntrustedOutboundRecordDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<EntrustedOutboundRecordDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>按「加工单号」查找对外加工单行，回带来料/交付缺省值（未命中 Data=null）。</summary>
    public async Task<ApiResponse<EntrustedOrderLineDto?>> LookupOrderLineAsync(string fullOrderNo)
    {
        try
        {
            var url = $"{BaseUrl}/order-line?fullOrderNo={Uri.EscapeDataString(fullOrderNo)}";
            return await _http.GetFromJsonAsync<ApiResponse<EntrustedOrderLineDto?>>(url)
                   ?? ApiResponse<EntrustedOrderLineDto?>.Fail("加工单号查询失败");
        }
        catch (Exception ex) { return ApiResponse<EntrustedOrderLineDto?>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>按「生产批号」查询对外加工库成品区入库所需信息（加工单号 / 普通入库日期 / 是否含普通入库工段；未命中 Data=null）。</summary>
    public async Task<ApiResponse<EntrustedProductionBatchDto?>> LookupProductionBatchAsync(string productionBatchNo)
    {
        try
        {
            var url = $"{BaseUrl}/production-batch?productionBatchNo={Uri.EscapeDataString(productionBatchNo)}";
            return await _http.GetFromJsonAsync<ApiResponse<EntrustedProductionBatchDto?>>(url)
                   ?? ApiResponse<EntrustedProductionBatchDto?>.Fail("生产批号查询失败");
        }
        catch (Exception ex) { return ApiResponse<EntrustedProductionBatchDto?>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>取可领用的「对外料投产」出库记录（两段式：先原料出库、再建批整笔引用）。</summary>
    public async Task<ApiResponse<List<AvailableEntrustedRawIssueDto>>> GetAvailableRawIssuesAsync(string? orderNo = null, int? sequence = null)
    {
        try
        {
            var url = $"{BaseUrl}/available-raw-issues";
            var sep = "?";
            if (!string.IsNullOrEmpty(orderNo)) { url += $"{sep}orderNo={Uri.EscapeDataString(orderNo)}"; sep = "&"; }
            if (sequence.HasValue) { url += $"{sep}sequence={sequence.Value}"; }
            return await _http.GetFromJsonAsync<ApiResponse<List<AvailableEntrustedRawIssueDto>>>(url)
                   ?? ApiResponse<List<AvailableEntrustedRawIssueDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<AvailableEntrustedRawIssueDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>对外加工库-来料区进库（Stage=Raw）。</summary>
    public async Task<ApiResponse<EntrustedInventoryDto>> CreateRawInboundAsync(CreateEntrustedRawInboundRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateEntrustedRawInboundRequest, ApiResponse<EntrustedInventoryDto>>($"{BaseUrl}/raw-inbound", request)
                   ?? ApiResponse<EntrustedInventoryDto>.Fail("来料区进库失败");
        }
        catch (Exception ex) { return ApiResponse<EntrustedInventoryDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>对外加工库-来料区进库-批量（列表输入一次性提交）。</summary>
    public async Task<ApiResponse<List<EntrustedInventoryDto>>> CreateRawInboundBatchAsync(List<CreateEntrustedRawInboundRequest> requests)
    {
        try
        {
            return await _http.PostAsJsonAsync<List<CreateEntrustedRawInboundRequest>, ApiResponse<List<EntrustedInventoryDto>>>($"{BaseUrl}/raw-inbound-batch", requests)
                   ?? ApiResponse<List<EntrustedInventoryDto>>.Fail("来料区批量进库失败");
        }
        catch (Exception ex) { return ApiResponse<List<EntrustedInventoryDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>对外加工库-成品区入库-批量（列表输入一次性提交）。</summary>
    public async Task<ApiResponse<List<EntrustedInventoryDto>>> CreateFinishedInboundBatchAsync(List<CreateEntrustedFinishedInboundRequest> requests)
    {
        try
        {
            return await _http.PostAsJsonAsync<List<CreateEntrustedFinishedInboundRequest>, ApiResponse<List<EntrustedInventoryDto>>>($"{BaseUrl}/finished-inbound-batch", requests)
                   ?? ApiResponse<List<EntrustedInventoryDto>>.Fail("成品区批量入库失败");
        }
        catch (Exception ex) { return ApiResponse<List<EntrustedInventoryDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>对外加工库-成品区入库（Stage=Finished）。</summary>
    public async Task<ApiResponse<EntrustedInventoryDto>> CreateFinishedInboundAsync(CreateEntrustedFinishedInboundRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateEntrustedFinishedInboundRequest, ApiResponse<EntrustedInventoryDto>>($"{BaseUrl}/finished-inbound", request)
                   ?? ApiResponse<EntrustedInventoryDto>.Fail("成品区入库失败");
        }
        catch (Exception ex) { return ApiResponse<EntrustedInventoryDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>成品区交付出库。</summary>
    public async Task<ApiResponse<EntrustedInventoryDto>> CreateFinishedDeliveryAsync(CreateEntrustedDeliveryRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateEntrustedDeliveryRequest, ApiResponse<EntrustedInventoryDto>>($"{BaseUrl}/finished-delivery", request)
                   ?? ApiResponse<EntrustedInventoryDto>.Fail("成品区交付出库失败");
        }
        catch (Exception ex) { return ApiResponse<EntrustedInventoryDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>来料区出库（库存列表批量出库）。</summary>
    public async Task<ApiResponse<EntrustedInventoryDto>> CreateRawIssueAsync(CreateEntrustedRawIssueRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateEntrustedRawIssueRequest, ApiResponse<EntrustedInventoryDto>>($"{BaseUrl}/raw-issue", request)
                   ?? ApiResponse<EntrustedInventoryDto>.Fail("来料区出库失败");
        }
        catch (Exception ex) { return ApiResponse<EntrustedInventoryDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>更正台账批次（入库历史内联更正）。</summary>
    public async Task<ApiResponse<EntrustedInventoryDto>> UpdateBatchAsync(int id, UpdateEntrustedBatchRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateEntrustedBatchRequest, ApiResponse<EntrustedInventoryDto>>($"{BaseUrl}/batch/{id}", request)
                   ?? ApiResponse<EntrustedInventoryDto>.Fail("台账更正失败");
        }
        catch (Exception ex) { return ApiResponse<EntrustedInventoryDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>删除台账批次（仅限无出库记录的批次）。</summary>
    public async Task<ApiResponse<bool>> DeleteBatchAsync(int id)
    {
        try
        {
            return await _http.DeleteFromJsonAsync<ApiResponse<bool>>($"{BaseUrl}/batch/{id}")
                   ?? ApiResponse<bool>.Fail("台账删除失败");
        }
        catch (Exception ex) { return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>更正出库记录（出库历史内联更正，按 delta 回补台账结余）。</summary>
    public async Task<ApiResponse<bool>> UpdateOutboundAsync(int id, UpdateEntrustedOutboundRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateEntrustedOutboundRequest, ApiResponse<bool>>($"{BaseUrl}/outbound/{id}", request)
                   ?? ApiResponse<bool>.Fail("出库记录更正失败");
        }
        catch (Exception ex) { return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>删除出库记录（归还台账结余）。</summary>
    public async Task<ApiResponse<bool>> DeleteOutboundAsync(int id)
    {
        try
        {
            return await _http.DeleteFromJsonAsync<ApiResponse<bool>>($"{BaseUrl}/outbound/{id}")
                   ?? ApiResponse<bool>.Fail("出库记录删除失败");
        }
        catch (Exception ex) { return ApiResponse<bool>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
