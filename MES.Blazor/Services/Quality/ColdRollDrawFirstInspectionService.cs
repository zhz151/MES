using System.Net.Http.Headers;
using MES.Core.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.Interfaces.Quality;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 轧拉首检前端服务 — 含首检照片附件上传/下载/删除
/// </summary>
public class ColdRollDrawFirstInspectionService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.ColdRollDrawFirstInspection;

    /// <summary>附件张数上限（配置表 QualityThreshold.PhotoMaxPerRecord 注入，缺省 4）</summary>
    public static int MaxAttachmentCount => QualityPhotoLimits.PerRecord;

    public ColdRollDrawFirstInspectionService(AuthHttpClient http) => _http = http;

    public async Task<ApiResponse<PagedResult<ColdRollDrawFirstInspectionDto>>> GetAllAsync(
        int pageIndex = 1, int pageSize = 20, string? keyword = null, string? sortBy = null,
        bool isDescending = true, string? filters = null,
        DateTime? reportDateFrom = null, DateTime? reportDateTo = null)
    {
        try
        {
            var url = $"{BaseUrl}/all?pageIndex={pageIndex}&pageSize={pageSize}&isDescending={isDescending.ToString().ToLower()}";
            if (!string.IsNullOrEmpty(keyword)) url += $"&keyword={Uri.EscapeDataString(keyword)}";
            if (!string.IsNullOrEmpty(sortBy)) url += $"&sortBy={Uri.EscapeDataString(sortBy)}";
            if (reportDateFrom.HasValue) url += $"&reportDateFrom={reportDateFrom.Value:yyyy-MM-dd}";
            if (reportDateTo.HasValue) url += $"&reportDateTo={reportDateTo.Value:yyyy-MM-dd}";
            if (!string.IsNullOrEmpty(filters)) url += $"&filters={Uri.EscapeDataString(filters)}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<ColdRollDrawFirstInspectionDto>>>(url)
                   ?? ApiResponse<PagedResult<ColdRollDrawFirstInspectionDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<ColdRollDrawFirstInspectionDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<ColdRollDrawFirstInspectionDto>> GetByIdAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<ColdRollDrawFirstInspectionDto>>($"{BaseUrl}/{id}")
                   ?? ApiResponse<ColdRollDrawFirstInspectionDto>.Fail("获取详情失败");
        }
        catch (Exception ex) { return ApiResponse<ColdRollDrawFirstInspectionDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<ColdRollDrawFirstInspectionDto>> CreateAsync(CreateColdRollDrawFirstInspectionRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateColdRollDrawFirstInspectionRequest, ApiResponse<ColdRollDrawFirstInspectionDto>>(BaseUrl, request)
                   ?? ApiResponse<ColdRollDrawFirstInspectionDto>.Fail("创建失败");
        }
        catch (Exception ex) { return ApiResponse<ColdRollDrawFirstInspectionDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<ColdRollDrawFirstInspectionDto>> UpdateAsync(int id, UpdateColdRollDrawFirstInspectionRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateColdRollDrawFirstInspectionRequest, ApiResponse<ColdRollDrawFirstInspectionDto>>($"{BaseUrl}/{id}", request)
                   ?? ApiResponse<ColdRollDrawFirstInspectionDto>.Fail("更新失败");
        }
        catch (Exception ex) { return ApiResponse<ColdRollDrawFirstInspectionDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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

    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetFilterContextsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/filter-contexts")
                   ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex) { return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<ColdRollDrawFirstInspectionLookupResultDto?>> LookupBatchAsync(string batchNo)
    {
        try
        {
            var url = $"{BaseUrl}/lookup-batch?batchNo={Uri.EscapeDataString(batchNo)}";
            return await _http.GetFromJsonAsync<ApiResponse<ColdRollDrawFirstInspectionLookupResultDto?>>(url)
                   ?? ApiResponse<ColdRollDrawFirstInspectionLookupResultDto?>.Ok(null, "查询成功");
        }
        catch (Exception ex) { return ApiResponse<ColdRollDrawFirstInspectionLookupResultDto?>.Ok(null, ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>设备轧拉看板数据（仅需登录；失败返回空列表）</summary>
    public async Task<List<ColdRollDrawEquipmentBoardDto>> GetEquipmentBoardAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<ColdRollDrawEquipmentBoardDto>>>($"{BaseUrl}/equipment-board");
            return response?.Data ?? new List<ColdRollDrawEquipmentBoardDto>();
        }
        catch
        {
            return new List<ColdRollDrawEquipmentBoardDto>();
        }
    }

    // ========== 附件 ==========

    public async Task<ApiResponse<List<ColdRollDrawFirstInspectionAttachmentDto>>> GetAttachmentsAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<ColdRollDrawFirstInspectionAttachmentDto>>>($"{BaseUrl}/{id}/attachments")
                   ?? ApiResponse<List<ColdRollDrawFirstInspectionAttachmentDto>>.Fail("获取附件失败");
        }
        catch (Exception ex) { return ApiResponse<List<ColdRollDrawFirstInspectionAttachmentDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>上传附件（base64 图片，前端已压缩）</summary>
    public async Task<ApiResponse<ColdRollDrawFirstInspectionAttachmentDto>> UploadAttachmentAsync(
        int id, byte[] content, string fileName, string contentType)
    {
        try
        {
            using var multipart = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            multipart.Add(fileContent, "file", fileName);

            return await _http.PostMultipartAsync<ApiResponse<ColdRollDrawFirstInspectionAttachmentDto>>(
                       $"{BaseUrl}/{id}/attachments", multipart)
                   ?? ApiResponse<ColdRollDrawFirstInspectionAttachmentDto>.Fail("上传失败");
        }
        catch (Exception ex) { return ApiResponse<ColdRollDrawFirstInspectionAttachmentDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>读取附件字节（用于缩略图/大图预览）</summary>
    public async Task<byte[]?> GetAttachmentBytesAsync(int id, int attachmentId)
    {
        try
        {
            return await _http.GetByteArrayAsync($"{BaseUrl}/{id}/attachments/{attachmentId}/file");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"读取附件失败: {ex.Message}");
            return null;
        }
    }

    public async Task<ApiResponse<object>> DeleteAttachmentAsync(int id, int attachmentId)
    {
        try
        {
            return await _http.DeleteFromJsonAsync<ApiResponse<object>>($"{BaseUrl}/{id}/attachments/{attachmentId}")
                   ?? ApiResponse<object>.Fail("删除附件失败");
        }
        catch (Exception ex) { return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
