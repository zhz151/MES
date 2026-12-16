using System.Net.Http.Headers;
using MES.Core.Constants;
using MES.Core.DTOs.Quality;
using MES.Core.Enums;
using MES.Core.Models;
using MES.Shared.Constants;

namespace MES.Blazor.Services;

/// <summary>
/// 理化检验 / 炉号登记通用照片附件（前端服务）。
/// 路由首段为记录类型枚举名 <see cref="QualityTestType"/>。
/// </summary>
public class QualityTestAttachmentService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.QualityTestAttachment;

    /// <summary>照片张数上限（配置表 QualityThreshold.PhotoMaxPerRecord 注入，缺省 4）</summary>
    public static int MaxAttachmentCount => QualityPhotoLimits.PerRecord;

    public QualityTestAttachmentService(AuthHttpClient http) => _http = http;

    /// <summary>批量查询照片张数（列表页「照片(N)」用）</summary>
    public async Task<ApiResponse<Dictionary<int, int>>> GetCountsAsync(
        QualityTestType testType, IReadOnlyCollection<int> recordIds)
    {
        try
        {
            if (recordIds.Count == 0)
                return ApiResponse<Dictionary<int, int>>.Ok(new Dictionary<int, int>());

            var query = string.Join("&", recordIds.Select(id => $"recordIds={id}"));
            return await _http.GetFromJsonAsync<ApiResponse<Dictionary<int, int>>>(
                       $"{BaseUrl}/{testType}/counts?{query}")
                   ?? ApiResponse<Dictionary<int, int>>.Fail("获取照片张数失败");
        }
        catch (Exception ex) { return ApiResponse<Dictionary<int, int>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>查询某条记录的照片列表</summary>
    public async Task<ApiResponse<List<QualityTestAttachmentDto>>> GetAttachmentsAsync(
        QualityTestType testType, int recordId)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<QualityTestAttachmentDto>>>(
                       $"{BaseUrl}/{testType}/{recordId}/attachments")
                   ?? ApiResponse<List<QualityTestAttachmentDto>>.Fail("获取照片失败");
        }
        catch (Exception ex) { return ApiResponse<List<QualityTestAttachmentDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>上传照片（字节，前端已压缩）</summary>
    public async Task<ApiResponse<QualityTestAttachmentDto>> UploadAttachmentAsync(
        QualityTestType testType, int recordId, byte[] content, string fileName, string contentType)
    {
        try
        {
            using var multipart = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            multipart.Add(fileContent, "file", fileName);

            return await _http.PostMultipartAsync<ApiResponse<QualityTestAttachmentDto>>(
                       $"{BaseUrl}/{testType}/{recordId}/attachments", multipart)
                   ?? ApiResponse<QualityTestAttachmentDto>.Fail("上传失败");
        }
        catch (Exception ex) { return ApiResponse<QualityTestAttachmentDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>读取照片字节（用于缩略图/大图预览）</summary>
    public async Task<byte[]?> GetAttachmentBytesAsync(QualityTestType testType, int recordId, int attachmentId)
    {
        try
        {
            return await _http.GetByteArrayAsync(
                $"{BaseUrl}/{testType}/{recordId}/attachments/{attachmentId}/file");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"读取照片失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>删除单张照片（同时删除磁盘文件）</summary>
    public async Task<ApiResponse<object>> DeleteAttachmentAsync(
        QualityTestType testType, int recordId, int attachmentId)
    {
        try
        {
            return await _http.DeleteFromJsonAsync<ApiResponse<object>>(
                       $"{BaseUrl}/{testType}/{recordId}/attachments/{attachmentId}")
                   ?? ApiResponse<object>.Fail("删除照片失败");
        }
        catch (Exception ex) { return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
