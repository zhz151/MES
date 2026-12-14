using System.Net.Http.Headers;
using MES.Core.DTOs.Batch;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 轧拉坯称重前端服务（表检后、下个变形生产模式前的人工点支数 + 整包称重）
/// </summary>
public class BatchWeighingService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.BatchWeighing;

    public BatchWeighingService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<BatchWeighingDto>>> GetPagedAsync(
        int pageIndex = 1, int pageSize = 20, string? keyword = null,
        string? sortBy = null, bool isDescending = true,
        DateTime? weighDateFrom = null, DateTime? weighDateTo = null,
        string? filters = null)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={pageIndex}&pageSize={pageSize}&isDescending={isDescending.ToString().ToLower()}";
            if (!string.IsNullOrEmpty(keyword)) url += $"&keyword={Uri.EscapeDataString(keyword)}";
            if (!string.IsNullOrEmpty(sortBy)) url += $"&sortBy={Uri.EscapeDataString(sortBy)}";
            if (weighDateFrom.HasValue) url += $"&weighDateFrom={weighDateFrom.Value:yyyy-MM-dd}";
            if (weighDateTo.HasValue) url += $"&weighDateTo={weighDateTo.Value:yyyy-MM-dd}";
            if (!string.IsNullOrEmpty(filters)) url += $"&filters={Uri.EscapeDataString(filters)}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<BatchWeighingDto>>>(url)
                   ?? ApiResponse<PagedResult<BatchWeighingDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<BatchWeighingDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>按生产批号取新建页联动信息（批次填充字段 + 该批次全部可选生产模式）</summary>
    public async Task<ApiResponse<BatchWeighingBatchInfoDto>> GetBatchInfoAsync(string productionBatchNo)
    {
        try
        {
            var url = $"{BaseUrl}/batch-info?productionBatchNo={Uri.EscapeDataString(productionBatchNo)}";
            return await _http.GetFromJsonAsync<ApiResponse<BatchWeighingBatchInfoDto>>(url)
                   ?? ApiResponse<BatchWeighingBatchInfoDto>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<BatchWeighingBatchInfoDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>按生产批号取该批次全部称重记录（委外新建页自动填充用）</summary>
    public async Task<ApiResponse<List<BatchWeighingDto>>> GetByBatchNoAsync(string productionBatchNo)
    {
        try
        {
            var url = $"{BaseUrl}/by-batch/{Uri.EscapeDataString(productionBatchNo)}";
            return await _http.GetFromJsonAsync<ApiResponse<List<BatchWeighingDto>>>(url)
                   ?? ApiResponse<List<BatchWeighingDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<List<BatchWeighingDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>创建单条轧拉坯称重（保留兼容）</summary>
    public async Task<ApiResponse<BatchWeighingDto>> CreateAsync(CreateBatchWeighingRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateBatchWeighingRequest, ApiResponse<BatchWeighingDto>>(BaseUrl, request)
                   ?? ApiResponse<BatchWeighingDto>.Fail("创建失败");
        }
        catch (Exception ex) { return ApiResponse<BatchWeighingDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>批量创建轧拉坯称重（列表式录入页一次提交多行）</summary>
    public async Task<ApiResponse<List<BatchWeighingDto>>> CreateManyAsync(CreateBatchWeighingsRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateBatchWeighingsRequest, ApiResponse<List<BatchWeighingDto>>>($"{BaseUrl}/batch", request)
                   ?? ApiResponse<List<BatchWeighingDto>>.Fail("创建失败");
        }
        catch (Exception ex) { return ApiResponse<List<BatchWeighingDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<BatchWeighingDto>> UpdateAsync(int id, UpdateBatchWeighingRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateBatchWeighingRequest, ApiResponse<BatchWeighingDto>>($"{BaseUrl}/{id}", request)
                   ?? ApiResponse<BatchWeighingDto>.Fail("更新失败");
        }
        catch (Exception ex) { return ApiResponse<BatchWeighingDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

    // ========== 照片附件 ==========

    public async Task<ApiResponse<List<BatchWeighingAttachmentDto>>> GetAttachmentsAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<BatchWeighingAttachmentDto>>>($"{BaseUrl}/{id}/attachments")
                   ?? ApiResponse<List<BatchWeighingAttachmentDto>>.Fail("获取照片失败");
        }
        catch (Exception ex) { return ApiResponse<List<BatchWeighingAttachmentDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>上传照片（前端已压缩，转为字节提交）</summary>
    public async Task<ApiResponse<BatchWeighingAttachmentDto>> UploadAttachmentAsync(
        int id, byte[] content, string fileName, string contentType)
    {
        try
        {
            using var multipart = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            multipart.Add(fileContent, "file", fileName);

            return await _http.PostMultipartAsync<ApiResponse<BatchWeighingAttachmentDto>>(
                       $"{BaseUrl}/{id}/attachments", multipart)
                   ?? ApiResponse<BatchWeighingAttachmentDto>.Fail("上传失败");
        }
        catch (Exception ex) { return ApiResponse<BatchWeighingAttachmentDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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
