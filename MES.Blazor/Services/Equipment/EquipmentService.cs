using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Equipment;
using MES.Core.DTOs.Shared;

namespace MES.Blazor.Services;

public class EquipmentService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.Equipment;

    public EquipmentService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<EquipmentListDto>>> GetPagedAsync(EquipmentQueryParams query)
    {
        try
        {
            var isDescending = query.IsDescending ? "true" : "false";
            var encodedSortBy = Uri.EscapeDataString(query.SortBy ?? ApiEndpoints.DefaultSortBy);
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={encodedSortBy}&isDescending={isDescending}";
            if (!string.IsNullOrEmpty(query.Keyword)) url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (query.LifecycleStatus.HasValue) url += $"&lifecycleStatus={Uri.EscapeDataString(query.LifecycleStatus.Value.ToString())}";
            if (query.UsageType.HasValue) url += $"&usageType={Uri.EscapeDataString(query.UsageType.Value.ToString())}";
            if (query.RunningStatus.HasValue) url += $"&runningStatus={Uri.EscapeDataString(query.RunningStatus.Value.ToString())}";
            if (query.InspectionStatus.HasValue) url += $"&inspectionStatus={Uri.EscapeDataString(query.InspectionStatus.Value.ToString())}";
            if (query.MaintStatus.HasValue) url += $"&maintStatus={Uri.EscapeDataString(query.MaintStatus.Value.ToString())}";
            if (!string.IsNullOrEmpty(query.Location)) url += $"&location={Uri.EscapeDataString(query.Location)}";
            if (!string.IsNullOrEmpty(query.RelatedSection)) url += $"&relatedSection={Uri.EscapeDataString(query.RelatedSection)}";
            if (query.Filters is { Count: > 0 }) url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<EquipmentListDto>>>(url)
                   ?? ApiResponse<PagedResult<EquipmentListDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<EquipmentListDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetFilterContextsAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/filter-contexts");
            return response ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex) { return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<EquipmentAttentionSummaryDto>> GetAttentionSummaryAsync(int take = 5)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<EquipmentAttentionSummaryDto>>($"{BaseUrl}/attention-summary?take={take}")
                   ?? ApiResponse<EquipmentAttentionSummaryDto>.Fail("获取设备提醒失败");
        }
        catch (Exception ex) { return ApiResponse<EquipmentAttentionSummaryDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<List<EquipmentListDto>>> GetAllAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<EquipmentListDto>>>($"{BaseUrl}/all")
                   ?? ApiResponse<List<EquipmentListDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<EquipmentListDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>设备下拉选项（精简字段，仅需登录；供维修工单建单等页面使用，勿改用 AllAsync）</summary>
    public async Task<ApiResponse<List<EquipmentOptionDto>>> GetOptionsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<EquipmentOptionDto>>>($"{BaseUrl}/options")
                   ?? ApiResponse<List<EquipmentOptionDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<EquipmentOptionDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>取下一个可用的设备编码（EQ-### 连续流水），供新建页自动填入</summary>
    public async Task<ApiResponse<List<string>>> GetNextCodesAsync(int count = 1)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<string>>>($"{BaseUrl}/next-codes?count={count}")
                   ?? ApiResponse<List<string>>.Fail("获取设备编码失败");
        }
        catch (Exception ex) { return ApiResponse<List<string>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>区域车间候选（字典启用项 ∪ 设备台账现有值），允许手填档案外值</summary>
    public async Task<ApiResponse<List<string>>> GetLocationOptionsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<string>>>($"{BaseUrl}/location-options")
                   ?? ApiResponse<List<string>>.Fail("获取区域车间选项失败");
        }
        catch (Exception ex) { return ApiResponse<List<string>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<EquipmentDetailDto>> CreateAsync(CreateEquipmentRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateEquipmentRequest, ApiResponse<EquipmentDetailDto>>(BaseUrl, request)
                   ?? ApiResponse<EquipmentDetailDto>.Fail("创建失败");
        }
        catch (Exception ex) { return ApiResponse<EquipmentDetailDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<EquipmentDetailDto>> UpdateAsync(int id, UpdateEquipmentRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateEquipmentRequest, ApiResponse<EquipmentDetailDto>>($"{BaseUrl}/{id}", request)
                   ?? ApiResponse<EquipmentDetailDto>.Fail("更新失败");
        }
        catch (Exception ex) { return ApiResponse<EquipmentDetailDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

}
