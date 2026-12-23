using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Infrastructure;

namespace MES.Blazor.Services;

public class BatchService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.Batch;

    public BatchService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<ProductionBatchListDto>>> GetPagedAsync(BatchQueryParams query)
    {
        try
        {
            var isDescending = query.IsDescending ? "true" : "false";
            var encodedSortBy = Uri.EscapeDataString(query.SortBy ?? ApiEndpoints.DefaultSortBy);
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={encodedSortBy}&isDescending={isDescending}";
            if (!string.IsNullOrEmpty(query.Keyword)) url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";
            if (!string.IsNullOrEmpty(query.WorkOrderNo)) url += $"&workOrderNo={Uri.EscapeDataString(query.WorkOrderNo)}";
            if (!string.IsNullOrEmpty(query.Status)) url += $"&status={Uri.EscapeDataString(query.Status)}";
            if (!string.IsNullOrEmpty(query.TagNo)) url += $"&tagNo={Uri.EscapeDataString(query.TagNo)}";
            if (!string.IsNullOrEmpty(query.ProductionBatchNo)) url += $"&batchNo={Uri.EscapeDataString(query.ProductionBatchNo)}";
            if (query.StartDateFrom.HasValue) url += $"&startDateFrom={query.StartDateFrom:yyyy-MM-dd}";
            if (query.StartDateTo.HasValue) url += $"&startDateTo={query.StartDateTo:yyyy-MM-dd}";
            if (query.Filters is { Count: > 0 }) url += $"&filters={Uri.EscapeDataString(JsonSerializer.Serialize(query.Filters))}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<ProductionBatchListDto>>>(url)
                   ?? ApiResponse<PagedResult<ProductionBatchListDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<ProductionBatchListDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<ProductionBatchDetailDto>> GetByIdAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<ProductionBatchDetailDto>>($"{BaseUrl}/{id}")
                   ?? ApiResponse<ProductionBatchDetailDto>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<ProductionBatchDetailDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<ProductionBatchDetailDto>> GetByBatchNoAsync(string batchNo)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<ProductionBatchDetailDto>>($"{BaseUrl}/by-batch-no/{Uri.EscapeDataString(batchNo)}")
                   ?? ApiResponse<ProductionBatchDetailDto>.Fail("获取批次信息失败");
        }
        catch (Exception ex) { return ApiResponse<ProductionBatchDetailDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>首页生产批次进度查询卡：按生产批号归一化（去空格/连字符/大小写）模糊搜索候选</summary>
    public async Task<ApiResponse<List<BatchProgressSearchItemDto>>> SearchByBatchNoAsync(string keyword)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<BatchProgressSearchItemDto>>>($"{BaseUrl}/by-batch-no/search?keyword={Uri.EscapeDataString(keyword)}")
                   ?? ApiResponse<List<BatchProgressSearchItemDto>>.Fail("搜索批次失败");
        }
        catch (Exception ex) { return ApiResponse<List<BatchProgressSearchItemDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<AdjacentBatchDto>> GetAdjacentBatchAsync(int currentId)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<AdjacentBatchDto>>($"{BaseUrl}/{currentId}/adjacent")
                   ?? ApiResponse<AdjacentBatchDto>.Fail("获取导航信息失败");
        }
        catch (Exception ex) { return ApiResponse<AdjacentBatchDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<ProductionBatchListDto>> CreateAsync(CreateProductionBatchRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateProductionBatchRequest, ApiResponse<ProductionBatchListDto>>(BaseUrl, request)
                   ?? ApiResponse<ProductionBatchListDto>.Fail("创建失败");
        }
        catch (Exception ex) { return ApiResponse<ProductionBatchListDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<object>> UpdateStatusAsync(int id, UpdateBatchStatusRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateBatchStatusRequest, ApiResponse<object>>($"{BaseUrl}/{id}/status", request)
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

    public async Task<ApiResponse<SaveBatchResponse>> SaveAllAsync(int id, SaveBatchRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<SaveBatchRequest, ApiResponse<SaveBatchResponse>>(
                $"{BaseUrl}/{id}/save-all", request);
            return response ?? ApiResponse<SaveBatchResponse>.Fail("批量保存失败");
        }
        catch (Exception ex) { return ApiResponse<SaveBatchResponse>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 批次拆分（先拆再改） ==========

    public async Task<ApiResponse<ProductionBatchListDto>> SplitBatchAsync(int id, SplitBatchRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<SplitBatchRequest, ApiResponse<ProductionBatchListDto>>(
                $"{BaseUrl}/{id}/split", request);
            return response ?? ApiResponse<ProductionBatchListDto>.Fail("拆分失败");
        }
        catch (Exception ex) { return ApiResponse<ProductionBatchListDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<string>> GetNextSplitBatchNoAsync(int id)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<string>>($"{BaseUrl}/{id}/split-next-no");
            return response ?? ApiResponse<string>.Fail("获取拆分批号失败");
        }
        catch (Exception ex) { return ApiResponse<string>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<List<SplitAlertDto>>> GetSplitAlertsAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<SplitAlertDto>>>($"{BaseUrl}/split-alerts");
            return response ?? ApiResponse<List<SplitAlertDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<SplitAlertDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 编号生成 ==========

    public async Task<ApiResponse<string>> GetNextBatchNoAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<string>>($"{BaseUrl}/next-batch-no");
            return response ?? ApiResponse<string>.Fail("获取编号失败");
        }
        catch (Exception ex) { return ApiResponse<string>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 查询 ==========

    public async Task<ApiResponse<List<AvailableBatchDto>>> GetAvailableBatchesAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<AvailableBatchDto>>>($"{BaseUrl}/available-batches");
            return response ?? ApiResponse<List<AvailableBatchDto>>.Fail("获取可用批次失败");
        }
        catch (Exception ex) { return ApiResponse<List<AvailableBatchDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 生产模式 ==========

    public async Task<ApiResponse<List<ProcessGroupDto>>> GetProcessGroupsAsync(int batchId)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<ProcessGroupDto>>>($"{BaseUrl}/{batchId}/records")
                   ?? ApiResponse<List<ProcessGroupDto>>.Fail("获取生产模式失败");
        }
        catch (Exception ex) { return ApiResponse<List<ProcessGroupDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 复制上个生产模式 ==========

    public async Task<ApiResponse<List<CreateProcessGroupRequest>>> GetLastBatchProcessGroupsAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<CreateProcessGroupRequest>>>($"{BaseUrl}/last-process-groups");
            return response ?? ApiResponse<List<CreateProcessGroupRequest>>.Fail("获取失败");
        }
        catch (Exception ex) { return ApiResponse<List<CreateProcessGroupRequest>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 缺陷率预警 ==========

    public async Task<ApiResponse<List<DefectRateBatchDto>>> GetDefectRateAlertsAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<DefectRateBatchDto>>>($"{BaseUrl}/defect-rate-alerts");
            return response ?? ApiResponse<List<DefectRateBatchDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<DefectRateBatchDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 工单号验证 ==========

    public async Task<ApiResponse<List<ProductionBatchWorkOrderMismatchDto>>> VerifyWorkOrderNosAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<ProductionBatchWorkOrderMismatchDto>>>($"{BaseUrl}/verify-workorders");
            return response ?? ApiResponse<List<ProductionBatchWorkOrderMismatchDto>>.Fail("验证失败");
        }
        catch (Exception ex) { return ApiResponse<List<ProductionBatchWorkOrderMismatchDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

// ========== 按生产批号调取生产模式 ==========

    public async Task<ApiResponse<List<CreateProcessGroupRequest>>> GetProcessGroupsByBatchNoAsync(string batchNo)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<CreateProcessGroupRequest>>>($"{BaseUrl}/{batchNo}/process-groups");
            return response ?? ApiResponse<List<CreateProcessGroupRequest>>.Fail("获取失败");
        }
        catch (Exception ex) { return ApiResponse<List<CreateProcessGroupRequest>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 批次操作日志 ==========

    public async Task<ApiResponse<List<OperationLogDto>>> GetOperationLogsAsync(int batchId)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<OperationLogDto>>>($"{BaseUrl}/{batchId}/operation-logs");
            return response ?? ApiResponse<List<OperationLogDto>>.Fail("获取失败");
        }
        catch (Exception ex) { return ApiResponse<List<OperationLogDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 筛选上下文 ==========

    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetFilterContextsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/filter-contexts")
                   ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex) { return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
