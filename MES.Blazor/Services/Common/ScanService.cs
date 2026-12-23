using System.Net.Http.Headers;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Infrastructure;
using MES.Core.DTOs.Quality;
using MES.Core.Interfaces.Quality;

namespace MES.Blazor.Services;

/// <summary>
/// 扫码执行前端服务
/// </summary>
public class ScanService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.Scan;

    public ScanService(AuthHttpClient http) => _http = http;

    /// <summary>
    /// 解析二维码内容（生产批号+生产模式ID）
    /// </summary>
    public async Task<ApiResponse<ScanResolveResultDto>> ResolveAsync(string batchNo, int processGroupId)
    {
        try
        {
            var url = $"{BaseUrl}/resolve?batchNo={Uri.EscapeDataString(batchNo)}&processGroupId={processGroupId}";
            return await _http.GetFromJsonAsync<ApiResponse<ScanResolveResultDto>>(url)
                   ?? ApiResponse<ScanResolveResultDto>.Fail("请求失败");
        }
        catch (Exception ex) { return ApiResponse<ScanResolveResultDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 按生产批号解析，返回批次信息和该批次下所有生产模式选项
    /// </summary>
    public async Task<ApiResponse<ScanBatchResolveResultDto>> GetBatchProcessGroupsAsync(string batchNo)
    {
        try
        {
            var url = $"{BaseUrl}/batch-groups?batchNo={Uri.EscapeDataString(batchNo)}";
            return await _http.GetFromJsonAsync<ApiResponse<ScanBatchResolveResultDto>>(url)
                   ?? ApiResponse<ScanBatchResolveResultDto>.Fail("请求失败");
        }
        catch (Exception ex) { return ApiResponse<ScanBatchResolveResultDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 创建生产记录（扫码报工提交）
    /// </summary>
    public async Task<ApiResponse<ProductionRecordDto>> CreateProductionRecordAsync(CreateProductionRecordRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateProductionRecordRequest, ApiResponse<ProductionRecordDto>>($"{ApiEndpoints.ProductionRecord}/record", request)
                   ?? ApiResponse<ProductionRecordDto>.Fail("提交失败");
        }
        catch (Exception ex) { return ApiResponse<ProductionRecordDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 解析设备码，返回设备信息，用于扫码报修
    /// </summary>
    public async Task<ApiResponse<ScanEquipmentResolveResultDto>> ResolveEquipmentAsync(string code)
    {
        try
        {
            var url = $"{BaseUrl}/resolve-equipment?code={Uri.EscapeDataString(code)}";
            return await _http.GetFromJsonAsync<ApiResponse<ScanEquipmentResolveResultDto>>(url)
                   ?? ApiResponse<ScanEquipmentResolveResultDto>.Fail("请求失败");
        }
        catch (Exception ex) { return ApiResponse<ScanEquipmentResolveResultDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 创建检验记录（扫码检验提交；2026-10-18 过程检/成检合并后统一走检验记录端点）
    /// </summary>
    public async Task<ApiResponse<List<QualityInspectionRecordDto>>> CreateInspectionAsync(CreateQualityInspectionRecordRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<List<CreateQualityInspectionRecordRequest>, ApiResponse<List<QualityInspectionRecordDto>>>(
                $"{ApiEndpoints.QualityInspectionRecord}/batch", new List<CreateQualityInspectionRecordRequest> { request })
                   ?? ApiResponse<List<QualityInspectionRecordDto>>.Fail("提交失败");
        }
        catch (Exception ex) { return ApiResponse<List<QualityInspectionRecordDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ======================================================================
    // 扫码链质量（巡检 / 自检反馈）— 走 api/scan-quality 仅登录端点
    // ======================================================================

    private const string QualityUrl = ApiEndpoints.ScanQuality;

    /// <summary>当前扫码人真实姓名（后端按登录账号解析，只读展示用）</summary>
    public async Task<ApiResponse<string>> GetCurrentOperatorNameAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<string>>($"{QualityUrl}/current-operator")
                   ?? ApiResponse<string>.Fail("获取操作人失败");
        }
        catch (Exception ex) { return ApiResponse<string>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ---------- 巡检 ----------

    /// <summary>按「批次 + 生产模式 + 工段」定位巡检单（未闭环优先）</summary>
    public async Task<ApiResponse<List<InspectionPatrolDto>>> GetPatrolsByKeyAsync(
        string batchNo, int processGroupId, string sectionName)
    {
        try
        {
            var url = $"{QualityUrl}/inspection-patrol/by-key?batchNo={Uri.EscapeDataString(batchNo)}"
                      + $"&processGroupId={processGroupId}&sectionName={Uri.EscapeDataString(sectionName)}";
            return await _http.GetFromJsonAsync<ApiResponse<List<InspectionPatrolDto>>>(url)
                   ?? ApiResponse<List<InspectionPatrolDto>>.Fail("查询失败");
        }
        catch (Exception ex) { return ApiResponse<List<InspectionPatrolDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>巡检单详情（含巡检明细与照片）</summary>
    public async Task<ApiResponse<InspectionPatrolDto>> GetPatrolAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<InspectionPatrolDto>>($"{QualityUrl}/inspection-patrol/{id}")
                   ?? ApiResponse<InspectionPatrolDto>.Fail("获取详情失败");
        }
        catch (Exception ex) { return ApiResponse<InspectionPatrolDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>按生产批号调取批次信息（生产模式/工段下拉）</summary>
    public async Task<ApiResponse<InspectionPatrolLookupResultDto?>> LookupPatrolBatchAsync(string batchNo)
    {
        try
        {
            var url = $"{QualityUrl}/inspection-patrol/lookup-batch?batchNo={Uri.EscapeDataString(batchNo)}";
            return await _http.GetFromJsonAsync<ApiResponse<InspectionPatrolLookupResultDto?>>(url)
                   ?? ApiResponse<InspectionPatrolLookupResultDto?>.Ok(null, "查询成功");
        }
        catch (Exception ex) { return ApiResponse<InspectionPatrolLookupResultDto?>.Ok(null, ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>在产单位/车间 候选</summary>
    public async Task<ApiResponse<InspectionPatrolPositionOptionsDto>> GetPatrolPositionOptionsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<InspectionPatrolPositionOptionsDto>>(
                       $"{QualityUrl}/inspection-patrol/position-options")
                   ?? ApiResponse<InspectionPatrolPositionOptionsDto>.Fail("获取候选失败");
        }
        catch (Exception ex) { return ApiResponse<InspectionPatrolPositionOptionsDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>扫码新建巡检单</summary>
    public async Task<ApiResponse<InspectionPatrolDto>> CreatePatrolAsync(CreateInspectionPatrolRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateInspectionPatrolRequest, ApiResponse<InspectionPatrolDto>>(
                       $"{QualityUrl}/inspection-patrol", request)
                   ?? ApiResponse<InspectionPatrolDto>.Fail("提交失败");
        }
        catch (Exception ex) { return ApiResponse<InspectionPatrolDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>上传巡检照片（base64 已在前端压缩）</summary>
    public async Task<ApiResponse<InspectionPatrolAttachmentDto>> UploadPatrolAttachmentAsync(
        int id, string photoType, byte[] content, string fileName, string contentType)
    {
        try
        {
            using var multipart = new MultipartFormDataContent();
            multipart.Add(new StringContent(photoType), "photoType");
            var fileContent = new ByteArrayContent(content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            multipart.Add(fileContent, "file", fileName);

            return await _http.PostMultipartAsync<ApiResponse<InspectionPatrolAttachmentDto>>(
                       $"{QualityUrl}/inspection-patrol/{id}/attachments", multipart)
                   ?? ApiResponse<InspectionPatrolAttachmentDto>.Fail("上传失败");
        }
        catch (Exception ex) { return ApiResponse<InspectionPatrolAttachmentDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>读取巡检照片字节（缩略图/大图预览）</summary>
    public async Task<byte[]?> GetPatrolAttachmentBytesAsync(int id, int attachmentId)
    {
        try
        {
            return await _http.GetByteArrayAsync($"{QualityUrl}/inspection-patrol/{id}/attachments/{attachmentId}/file");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"读取巡检照片失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>删除巡检照片</summary>
    public async Task<ApiResponse<object>> DeletePatrolAttachmentAsync(int id, int attachmentId)
    {
        try
        {
            return await _http.DeleteFromJsonAsync<ApiResponse<object>>(
                       $"{QualityUrl}/inspection-patrol/{id}/attachments/{attachmentId}")
                   ?? ApiResponse<object>.Fail("删除失败");
        }
        catch (Exception ex) { return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ---------- 自检反馈 ----------

    /// <summary>按生产批号调取批次信息（生产模式/工段下拉）</summary>
    public async Task<ApiResponse<NonconformingFeedbackLookupResultDto?>> LookupFeedbackBatchAsync(string batchNo)
    {
        try
        {
            var url = $"{QualityUrl}/nonconforming-feedback/lookup-batch?batchNo={Uri.EscapeDataString(batchNo)}";
            return await _http.GetFromJsonAsync<ApiResponse<NonconformingFeedbackLookupResultDto?>>(url)
                   ?? ApiResponse<NonconformingFeedbackLookupResultDto?>.Ok(null, "查询成功");
        }
        catch (Exception ex) { return ApiResponse<NonconformingFeedbackLookupResultDto?>.Ok(null, ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>扫码新建自检反馈单</summary>
    public async Task<ApiResponse<NonconformingFeedbackDto>> CreateFeedbackAsync(CreateNonconformingFeedbackRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateNonconformingFeedbackRequest, ApiResponse<NonconformingFeedbackDto>>(
                       $"{QualityUrl}/nonconforming-feedback", request)
                   ?? ApiResponse<NonconformingFeedbackDto>.Fail("提交失败");
        }
        catch (Exception ex) { return ApiResponse<NonconformingFeedbackDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>上传问题照片</summary>
    public async Task<ApiResponse<NonconformingFeedbackAttachmentDto>> UploadFeedbackAttachmentAsync(
        int id, byte[] content, string fileName, string contentType)
    {
        try
        {
            using var multipart = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            multipart.Add(fileContent, "file", fileName);

            return await _http.PostMultipartAsync<ApiResponse<NonconformingFeedbackAttachmentDto>>(
                       $"{QualityUrl}/nonconforming-feedback/{id}/attachments", multipart)
                   ?? ApiResponse<NonconformingFeedbackAttachmentDto>.Fail("上传失败");
        }
        catch (Exception ex) { return ApiResponse<NonconformingFeedbackAttachmentDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>读取问题照片字节</summary>
    public async Task<byte[]?> GetFeedbackAttachmentBytesAsync(int id, int attachmentId)
    {
        try
        {
            return await _http.GetByteArrayAsync($"{QualityUrl}/nonconforming-feedback/{id}/attachments/{attachmentId}/file");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"读取问题照片失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>删除问题照片</summary>
    public async Task<ApiResponse<object>> DeleteFeedbackAttachmentAsync(int id, int attachmentId)
    {
        try
        {
            return await _http.DeleteFromJsonAsync<ApiResponse<object>>(
                       $"{QualityUrl}/nonconforming-feedback/{id}/attachments/{attachmentId}")
                   ?? ApiResponse<object>.Fail("删除失败");
        }
        catch (Exception ex) { return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ---------- 轧拉首检 ----------

    /// <summary>按生产批号调取批次信息（生产模式/规格下拉）</summary>
    public async Task<ApiResponse<ColdRollDrawFirstInspectionLookupResultDto?>> LookupFirstInspectionBatchAsync(string batchNo)
    {
        try
        {
            var url = $"{QualityUrl}/cold-roll-draw-first-inspection/lookup-batch?batchNo={Uri.EscapeDataString(batchNo)}";
            return await _http.GetFromJsonAsync<ApiResponse<ColdRollDrawFirstInspectionLookupResultDto?>>(url)
                   ?? ApiResponse<ColdRollDrawFirstInspectionLookupResultDto?>.Ok(null, "查询成功");
        }
        catch (Exception ex) { return ApiResponse<ColdRollDrawFirstInspectionLookupResultDto?>.Ok(null, ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>扫码新建轧拉首检单</summary>
    public async Task<ApiResponse<ColdRollDrawFirstInspectionDto>> CreateFirstInspectionAsync(CreateColdRollDrawFirstInspectionRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateColdRollDrawFirstInspectionRequest, ApiResponse<ColdRollDrawFirstInspectionDto>>(
                       $"{QualityUrl}/cold-roll-draw-first-inspection", request)
                   ?? ApiResponse<ColdRollDrawFirstInspectionDto>.Fail("提交失败");
        }
        catch (Exception ex) { return ApiResponse<ColdRollDrawFirstInspectionDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>上传首检照片</summary>
    public async Task<ApiResponse<ColdRollDrawFirstInspectionAttachmentDto>> UploadFirstInspectionAttachmentAsync(
        int id, byte[] content, string fileName, string contentType)
    {
        try
        {
            using var multipart = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            multipart.Add(fileContent, "file", fileName);

            return await _http.PostMultipartAsync<ApiResponse<ColdRollDrawFirstInspectionAttachmentDto>>(
                       $"{QualityUrl}/cold-roll-draw-first-inspection/{id}/attachments", multipart)
                   ?? ApiResponse<ColdRollDrawFirstInspectionAttachmentDto>.Fail("上传失败");
        }
        catch (Exception ex) { return ApiResponse<ColdRollDrawFirstInspectionAttachmentDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>读取首检照片字节</summary>
    public async Task<byte[]?> GetFirstInspectionAttachmentBytesAsync(int id, int attachmentId)
    {
        try
        {
            return await _http.GetByteArrayAsync($"{QualityUrl}/cold-roll-draw-first-inspection/{id}/attachments/{attachmentId}/file");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"读取首检照片失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>删除首检照片</summary>
    public async Task<ApiResponse<object>> DeleteFirstInspectionAttachmentAsync(int id, int attachmentId)
    {
        try
        {
            return await _http.DeleteFromJsonAsync<ApiResponse<object>>(
                       $"{QualityUrl}/cold-roll-draw-first-inspection/{id}/attachments/{attachmentId}")
                   ?? ApiResponse<object>.Fail("删除失败");
        }
        catch (Exception ex) { return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ======================================================================
    // 扫码链成品包装 — 走 api/scan-finished-packaging 仅登录端点
    // ======================================================================

    private const string PkgUrl = ApiEndpoints.ScanFinishedPackaging;

    /// <summary>按生产批号带出填充组字段 + 定尺长度候选</summary>
    public async Task<ApiResponse<FinishedPackagingBatchFillDto>> GetFinishedPackagingBatchFillAsync(string productionBatchNo)
    {
        try
        {
            var url = $"{PkgUrl}/batch-fill?productionBatchNo={Uri.EscapeDataString(productionBatchNo)}";
            return await _http.GetFromJsonAsync<ApiResponse<FinishedPackagingBatchFillDto>>(url)
                   ?? ApiResponse<FinishedPackagingBatchFillDto>.Fail("查询失败");
        }
        catch (Exception ex) { return ApiResponse<FinishedPackagingBatchFillDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>附加批次候选：同工单号下其它生产批次</summary>
    public async Task<ApiResponse<List<FinishedPackagingBatchOptionDto>>> GetFinishedPackagingBatchOptionsAsync(
        string? workOrderNo, string? excludeBatchNo)
    {
        try
        {
            var url = $"{PkgUrl}/batch-options?workOrderNo={Uri.EscapeDataString(workOrderNo ?? "")}"
                      + $"&excludeBatchNo={Uri.EscapeDataString(excludeBatchNo ?? "")}";
            return await _http.GetFromJsonAsync<ApiResponse<List<FinishedPackagingBatchOptionDto>>>(url)
                   ?? ApiResponse<List<FinishedPackagingBatchOptionDto>>.Fail("查询失败");
        }
        catch (Exception ex) { return ApiResponse<List<FinishedPackagingBatchOptionDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>炉号校验（单包）</summary>
    public async Task<ApiResponse<List<FinishedPackagingHeatNoIssueDto>>> CheckFinishedPackagingHeatNosAsync(
        FinishedPackagingHeatNoCheckRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<FinishedPackagingHeatNoCheckRequest, ApiResponse<List<FinishedPackagingHeatNoIssueDto>>>(
                       $"{PkgUrl}/heat-no-check", request)
                   ?? ApiResponse<List<FinishedPackagingHeatNoIssueDto>>.Fail("校验失败");
        }
        catch (Exception ex) { return ApiResponse<List<FinishedPackagingHeatNoIssueDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>扫码新建一条成品包装记录（一包）</summary>
    public async Task<ApiResponse<FinishedPackagingDto>> CreateFinishedPackagingAsync(CreateFinishedPackagingRequest request)
    {
        try
        {
            return await _http.PostAsJsonAsync<CreateFinishedPackagingRequest, ApiResponse<FinishedPackagingDto>>(
                       PkgUrl, request)
                   ?? ApiResponse<FinishedPackagingDto>.Fail("提交失败");
        }
        catch (Exception ex) { return ApiResponse<FinishedPackagingDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>上传成品包装照片</summary>
    public async Task<ApiResponse<FinishedPackagingAttachmentDto>> UploadFinishedPackagingAttachmentAsync(
        int id, byte[] content, string fileName, string contentType)
    {
        try
        {
            using var multipart = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            multipart.Add(fileContent, "file", fileName);

            return await _http.PostMultipartAsync<ApiResponse<FinishedPackagingAttachmentDto>>(
                       $"{PkgUrl}/{id}/attachments", multipart)
                   ?? ApiResponse<FinishedPackagingAttachmentDto>.Fail("上传失败");
        }
        catch (Exception ex) { return ApiResponse<FinishedPackagingAttachmentDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }
}
