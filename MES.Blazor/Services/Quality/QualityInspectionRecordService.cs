using System.Net.Http.Headers;
using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Quality;

namespace MES.Blazor.Services;

public class QualityInspectionRecordService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.QualityInspectionRecord;

    /// <summary>照片张数上限（单一出口 QualityPhotoLimits.PerRecord，与后端同源）</summary>
    public const int MaxAttachmentCount = QualityPhotoLimits.PerRecord;

    public QualityInspectionRecordService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<QualityInspectionRecordDto>>> GetAllAsync(int pageIndex = 1, int pageSize = 20, string? keyword = null, string? sortBy = null, bool isDescending = true, DateTime? inspectionDateFrom = null, DateTime? inspectionDateTo = null, string? filters = null)
    {
        try
        {
            var url = $"{BaseUrl}/all?pageIndex={pageIndex}&pageSize={pageSize}&isDescending={isDescending.ToString().ToLower()}";
            if (!string.IsNullOrEmpty(keyword)) url += $"&keyword={Uri.EscapeDataString(keyword)}";
            if (!string.IsNullOrEmpty(sortBy)) url += $"&sortBy={Uri.EscapeDataString(sortBy)}";
            if (inspectionDateFrom.HasValue) url += $"&inspectionDateFrom={inspectionDateFrom.Value:yyyy-MM-dd}";
            if (inspectionDateTo.HasValue) url += $"&inspectionDateTo={inspectionDateTo.Value:yyyy-MM-dd}";
            if (!string.IsNullOrEmpty(filters)) url += $"&filters={Uri.EscapeDataString(filters)}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<QualityInspectionRecordDto>>>(url)
                   ?? ApiResponse<PagedResult<QualityInspectionRecordDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<QualityInspectionRecordDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<QualityInspectionRecordHealthSummaryDto>> GetHealthSummaryAsync(
        string? keyword = null, DateTime? inspectionDateFrom = null, DateTime? inspectionDateTo = null, string? filters = null)
    {
        try
        {
            var url = $"{BaseUrl}/health-summary";
            if (!string.IsNullOrEmpty(keyword)) url += $"?keyword={Uri.EscapeDataString(keyword)}";
            if (inspectionDateFrom.HasValue) url += $"&inspectionDateFrom={inspectionDateFrom.Value:yyyy-MM-dd}";
            if (inspectionDateTo.HasValue) url += $"&inspectionDateTo={inspectionDateTo.Value:yyyy-MM-dd}";
            if (!string.IsNullOrEmpty(filters)) url += $"&filters={Uri.EscapeDataString(filters)}";
            return await _http.GetFromJsonAsync<ApiResponse<QualityInspectionRecordHealthSummaryDto>>(url)
                   ?? ApiResponse<QualityInspectionRecordHealthSummaryDto>.Fail("获取健康汇总失败");
        }
        catch (Exception ex) { return ApiResponse<QualityInspectionRecordHealthSummaryDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<List<QualityInspectionRecentSummaryRowDto>>> GetRecentSummaryAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<QualityInspectionRecentSummaryRowDto>>>($"{BaseUrl}/summary")
                   ?? ApiResponse<List<QualityInspectionRecentSummaryRowDto>>.Fail("获取近日检验数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<QualityInspectionRecentSummaryRowDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<List<QualityInspectionMonthlySummaryRowDto>>> GetMonthlySummaryAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<QualityInspectionMonthlySummaryRowDto>>>($"{BaseUrl}/monthly-summary")
                   ?? ApiResponse<List<QualityInspectionMonthlySummaryRowDto>>.Fail("获取月度检验数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<QualityInspectionMonthlySummaryRowDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<QualityInspectionRecordDto>> CreateAsync(CreateQualityInspectionRecordRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateQualityInspectionRecordRequest, ApiResponse<QualityInspectionRecordDto>>(BaseUrl, request)
                   ?? ApiResponse<QualityInspectionRecordDto>.Fail("创建失败");
        }
        catch (Exception ex) { return ApiResponse<QualityInspectionRecordDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<QualityInspectionRecordDto>> UpdateAsync(int id, UpdateQualityInspectionRecordRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateQualityInspectionRecordRequest, ApiResponse<QualityInspectionRecordDto>>($"{BaseUrl}/{id}", request)
                   ?? ApiResponse<QualityInspectionRecordDto>.Fail("更新失败");
        }
        catch (Exception ex) { return ApiResponse<QualityInspectionRecordDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

    public async Task<ApiResponse<List<QualityInspectionRecordDto>>> BatchCreateAsync(List<CreateQualityInspectionRecordRequest> requests)
    {
        try
        {
            return await _http.PostAsJsonAsync<List<CreateQualityInspectionRecordRequest>, ApiResponse<List<QualityInspectionRecordDto>>>($"{BaseUrl}/batch", requests)
                   ?? ApiResponse<List<QualityInspectionRecordDto>>.Fail("批量创建失败");
        }
        catch (Exception ex) { return ApiResponse<List<QualityInspectionRecordDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

    public async Task<ApiResponse<BatchLookupResultDto?>> LookupBatchAsync(string batchNo)
    {
        try
        {
            var url = $"{BaseUrl}/lookup-batch?batchNo={Uri.EscapeDataString(batchNo)}";
            return await _http.GetFromJsonAsync<ApiResponse<BatchLookupResultDto?>>(url)
                   ?? ApiResponse<BatchLookupResultDto?>.Ok(null, "查询成功");
        }
        catch (Exception ex) { return ApiResponse<BatchLookupResultDto?>.Ok(null, ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 照片附件 ==========

    public async Task<ApiResponse<List<QualityInspectionRecordAttachmentDto>>> GetAttachmentsAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<QualityInspectionRecordAttachmentDto>>>($"{BaseUrl}/{id}/attachments")
                   ?? ApiResponse<List<QualityInspectionRecordAttachmentDto>>.Fail("获取照片失败");
        }
        catch (Exception ex) { return ApiResponse<List<QualityInspectionRecordAttachmentDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>上传照片（base64 转字节，前端已压缩）</summary>
    public async Task<ApiResponse<QualityInspectionRecordAttachmentDto>> UploadAttachmentAsync(
        int id, byte[] content, string fileName, string contentType)
    {
        try
        {
            using var multipart = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            multipart.Add(fileContent, "file", fileName);

            return await _http.PostMultipartAsync<ApiResponse<QualityInspectionRecordAttachmentDto>>(
                       $"{BaseUrl}/{id}/attachments", multipart)
                   ?? ApiResponse<QualityInspectionRecordAttachmentDto>.Fail("上传失败");
        }
        catch (Exception ex) { return ApiResponse<QualityInspectionRecordAttachmentDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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
