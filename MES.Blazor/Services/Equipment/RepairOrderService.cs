using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Shared;

namespace MES.Blazor.Services;

public class RepairOrderService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.RepairOrder;

    public RepairOrderService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<RepairOrderListDto>>> GetPagedAsync(RepairOrderQueryParams query)
    {
        try
        {
            var isDescending = query.IsDescending ? "true" : "false";
            var encodedSortBy = Uri.EscapeDataString(query.SortBy ?? "ReportTime");
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={encodedSortBy}&isDescending={isDescending}";
            if (!string.IsNullOrEmpty(query.Keyword)) url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (query.Filters is { Count: > 0 }) url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<RepairOrderListDto>>>(url)
                   ?? ApiResponse<PagedResult<RepairOrderListDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<RepairOrderListDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

    public async Task<ApiResponse<RepairOrderListDto>> CreateAsync(CreateRepairOrderRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateRepairOrderRequest, ApiResponse<RepairOrderListDto>>(BaseUrl, request)
                   ?? ApiResponse<RepairOrderListDto>.Fail("创建失败");
        }
        catch (Exception ex) { return ApiResponse<RepairOrderListDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<RepairOrderListDto>> UpdateAsync(int id, UpdateRepairOrderRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateRepairOrderRequest, ApiResponse<RepairOrderListDto>>($"{BaseUrl}/{id}", request)
                   ?? ApiResponse<RepairOrderListDto>.Fail("更新失败");
        }
        catch (Exception ex) { return ApiResponse<RepairOrderListDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

    public async Task<ApiResponse<List<RepairOrderListDto>>> GetPendingByEquipmentAsync(int equipmentId)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<RepairOrderListDto>>>($"{BaseUrl}/by-equipment/{equipmentId}")
                   ?? ApiResponse<List<RepairOrderListDto>>.Fail("获取待维修记录失败");
        }
        catch (Exception ex) { return ApiResponse<List<RepairOrderListDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<RepairOrderListDto>> StartRepairAsync(int id, StartRepairRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<StartRepairRequest, ApiResponse<RepairOrderListDto>>($"{BaseUrl}/{id}/start", request)
                   ?? ApiResponse<RepairOrderListDto>.Fail("开始维修失败");
        }
        catch (Exception ex) { return ApiResponse<RepairOrderListDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<RepairOrderListDto>> CompleteRepairAsync(int id, CompleteRepairRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<CompleteRepairRequest, ApiResponse<RepairOrderListDto>>($"{BaseUrl}/{id}/complete", request)
                   ?? ApiResponse<RepairOrderListDto>.Fail("完成维修失败");
        }
        catch (Exception ex) { return ApiResponse<RepairOrderListDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

}
