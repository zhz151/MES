using System.Net.Http.Headers;
using MES.Core.DTOs.Quality;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

public class FinishedPackagingService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.FinishedPackaging;

    public FinishedPackagingService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<FinishedPackagingDto>>> GetAllAsync(
        int pageIndex = 1, int pageSize = 20, string? keyword = null, string? sortBy = null,
        bool isDescending = true, DateTime? packagingDateFrom = null, DateTime? packagingDateTo = null,
        string? filters = null)
    {
        try
        {
            var url = $"{BaseUrl}/all?pageIndex={pageIndex}&pageSize={pageSize}&isDescending={isDescending.ToString().ToLower()}";
            if (!string.IsNullOrEmpty(keyword)) url += $"&keyword={Uri.EscapeDataString(keyword)}";
            if (!string.IsNullOrEmpty(sortBy)) url += $"&sortBy={Uri.EscapeDataString(sortBy)}";
            if (packagingDateFrom.HasValue) url += $"&packagingDateFrom={packagingDateFrom.Value:yyyy-MM-dd}";
            if (packagingDateTo.HasValue) url += $"&packagingDateTo={packagingDateTo.Value:yyyy-MM-dd}";
            if (!string.IsNullOrEmpty(filters)) url += $"&filters={Uri.EscapeDataString(filters)}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<FinishedPackagingDto>>>(url)
                   ?? ApiResponse<PagedResult<FinishedPackagingDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<FinishedPackagingDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<FinishedPackagingDto>> GetByIdAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<FinishedPackagingDto>>($"{BaseUrl}/{id}")
                   ?? ApiResponse<FinishedPackagingDto>.Fail("获取记录失败");
        }
        catch (Exception ex) { return ApiResponse<FinishedPackagingDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<FinishedPackagingDto>> UpdateAsync(int id, UpdateFinishedPackagingRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateFinishedPackagingRequest, ApiResponse<FinishedPackagingDto>>($"{BaseUrl}/{id}", request)
                   ?? ApiResponse<FinishedPackagingDto>.Fail("更新失败");
        }
        catch (Exception ex) { return ApiResponse<FinishedPackagingDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

    public async Task<ApiResponse<List<FinishedPackagingDto>>> BatchCreateAsync(List<CreateFinishedPackagingRequest> requests)
    {
        try
        {
            return await _http.PostAsJsonAsync<List<CreateFinishedPackagingRequest>, ApiResponse<List<FinishedPackagingDto>>>($"{BaseUrl}/batch", requests)
                   ?? ApiResponse<List<FinishedPackagingDto>>.Fail("批量创建失败");
        }
        catch (Exception ex) { return ApiResponse<List<FinishedPackagingDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

    public async Task<ApiResponse<FinishedPackagingBatchFillDto>> GetBatchFillAsync(string productionBatchNo)
    {
        try
        {
            var url = $"{BaseUrl}/batch-fill?productionBatchNo={Uri.EscapeDataString(productionBatchNo ?? "")}";
            return await _http.GetFromJsonAsync<ApiResponse<FinishedPackagingBatchFillDto>>(url)
                   ?? ApiResponse<FinishedPackagingBatchFillDto>.Fail("获取批次信息失败");
        }
        catch (Exception ex) { return ApiResponse<FinishedPackagingBatchFillDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>附加批次候选：同工单号的其它生产批次（排除主批号），带状态</summary>
    public async Task<ApiResponse<List<FinishedPackagingBatchOptionDto>>> GetBatchOptionsAsync(
        string? workOrderNo, string? excludeBatchNo)
    {
        try
        {
            var url = $"{BaseUrl}/batch-options?workOrderNo={Uri.EscapeDataString(workOrderNo ?? "")}";
            if (!string.IsNullOrWhiteSpace(excludeBatchNo))
                url += $"&excludeBatchNo={Uri.EscapeDataString(excludeBatchNo)}";
            return await _http.GetFromJsonAsync<ApiResponse<List<FinishedPackagingBatchOptionDto>>>(url)
                   ?? ApiResponse<List<FinishedPackagingBatchOptionDto>>.Fail("获取附加批次候选失败");
        }
        catch (Exception ex) { return ApiResponse<List<FinishedPackagingBatchOptionDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>全库定尺明细汇总（页面级只读入口）</summary>
    public async Task<ApiResponse<List<FinishedPackagingCutLineSummaryDto>>> GetAllCutLinesAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<FinishedPackagingCutLineSummaryDto>>>($"{BaseUrl}/cut-lines")
                   ?? ApiResponse<List<FinishedPackagingCutLineSummaryDto>>.Fail("获取明细汇总失败");
        }
        catch (Exception ex) { return ApiResponse<List<FinishedPackagingCutLineSummaryDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>炉号校验（批量）：返回全部问题行，前端据结果弹确认框</summary>
    public async Task<ApiResponse<List<FinishedPackagingHeatNoIssueDto>>> CheckHeatNosAsync(
        FinishedPackagingHeatNoCheckRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<FinishedPackagingHeatNoCheckRequest, ApiResponse<List<FinishedPackagingHeatNoIssueDto>>>(
                       $"{BaseUrl}/heat-no-check", request)
                   ?? ApiResponse<List<FinishedPackagingHeatNoIssueDto>>.Fail("炉号校验失败");
        }
        catch (Exception ex) { return ApiResponse<List<FinishedPackagingHeatNoIssueDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 照片附件 ==========

    public async Task<ApiResponse<List<FinishedPackagingAttachmentDto>>> GetAttachmentsAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<FinishedPackagingAttachmentDto>>>($"{BaseUrl}/{id}/attachments")
                   ?? ApiResponse<List<FinishedPackagingAttachmentDto>>.Fail("获取照片失败");
        }
        catch (Exception ex) { return ApiResponse<List<FinishedPackagingAttachmentDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>上传照片（base64 转字节，前端已压缩）</summary>
    public async Task<ApiResponse<FinishedPackagingAttachmentDto>> UploadAttachmentAsync(
        int id, byte[] content, string fileName, string contentType)
    {
        try
        {
            using var multipart = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            multipart.Add(fileContent, "file", fileName);

            return await _http.PostMultipartAsync<ApiResponse<FinishedPackagingAttachmentDto>>(
                       $"{BaseUrl}/{id}/attachments", multipart)
                   ?? ApiResponse<FinishedPackagingAttachmentDto>.Fail("上传失败");
        }
        catch (Exception ex) { return ApiResponse<FinishedPackagingAttachmentDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>读取照片字节（用于缩略图/大图预览）</summary>
    public async Task<byte[]?> GetAttachmentBytesAsync(int id, int attachmentId)
    {
        try
        {
            return await _http.GetByteArrayAsync($"{BaseUrl}/{id}/attachments/{attachmentId}/file");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"读取照片失败: {ex.Message}");
            return null;
        }
    }

    public async Task<ApiResponse<object>> DeleteAttachmentAsync(int id, int attachmentId)
    {
        try
        {
            return await _http.DeleteFromJsonAsync<ApiResponse<object>>($"{BaseUrl}/{id}/attachments/{attachmentId}")
                   ?? ApiResponse<object>.Fail("删除照片失败");
        }
        catch (Exception ex) { return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
