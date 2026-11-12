using System.Net.Http.Headers;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Shared;

namespace MES.Blazor.Services;

public class ProductionRecordService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.ProductionRecord;

    public ProductionRecordService(AuthHttpClient http) => _http = http;

    // ========== 内部生产记录 ==========

    public async Task<ApiResponse<List<ProductionRecordDto>>> BatchCreateProductionRecordsAsync(List<CreateProductionRecordRequest> requests)
    {
        try
        {
            return await _http.PostAsJsonAsync<List<CreateProductionRecordRequest>, ApiResponse<List<ProductionRecordDto>>>($"{BaseUrl}/records/batch", requests)
                   ?? ApiResponse<List<ProductionRecordDto>>.Fail("批量创建失败");
        }
        catch (Exception ex) { return ApiResponse<List<ProductionRecordDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<ProductionRecordDto>> UpdateProductionRecordAsync(int id, UpdateProductionRecordRequest request)
    {
        try
        {
            return await _http.PutAsJsonAsync<UpdateProductionRecordRequest, ApiResponse<ProductionRecordDto>>($"{BaseUrl}/record/{id}", request)
                   ?? ApiResponse<ProductionRecordDto>.Fail("更新失败");
        }
        catch (Exception ex) { return ApiResponse<ProductionRecordDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 「加工重量」自动填充取数：上一生产模式表检单位重量/合格重量、
    /// 本批次最小合格重量、批次现有效原料重量
    /// </summary>
    public async Task<ApiResponse<ProductionRecordInspectionDefaultsDto>> GetInspectionDefaultsAsync(int productionBatchId, int processGroupId)
    {
        try
        {
            var url = $"{BaseUrl}/inspection-defaults?productionBatchId={productionBatchId}&processGroupId={processGroupId}";
            return await _http.GetFromJsonAsync<ApiResponse<ProductionRecordInspectionDefaultsDto>>(url)
                   ?? ApiResponse<ProductionRecordInspectionDefaultsDto>.Fail("获取自动填充数据失败");
        }
        catch (Exception ex) { return ApiResponse<ProductionRecordInspectionDefaultsDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>仅替换定尺切割明细（列表页子表弹窗专用）</summary>
    /// <param name="forceSubmit">强制提交（2026-11-06）：非预成切长度不符合工单定尺时不再阻断</param>
    public async Task<ApiResponse<ProductionRecordDto>> UpdateCutLinesAsync(
        int id, List<SaveProductionRecordCutLineRequest> lines, bool forceSubmit = false)
    {
        try
        {
            var url = $"{BaseUrl}/record/{id}/cut-lines?forceSubmit={(forceSubmit ? "true" : "false")}";
            return await _http.PutAsJsonAsync<List<SaveProductionRecordCutLineRequest>, ApiResponse<ProductionRecordDto>>(url, lines)
                   ?? ApiResponse<ProductionRecordDto>.Fail("更新失败");
        }
        catch (Exception ex) { return ApiResponse<ProductionRecordDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>取工单定尺长度集合（提交前做定尺切割长度 A 档判定用）</summary>
    public async Task<ApiResponse<List<decimal>>> GetWorkOrderFixedLengthsAsync(string workOrderNo)
    {
        try
        {
            var url = $"{BaseUrl}/work-order-fixed-lengths?workOrderNo={Uri.EscapeDataString(workOrderNo ?? "")}";
            return await _http.GetFromJsonAsync<ApiResponse<List<decimal>>>(url)
                   ?? ApiResponse<List<decimal>>.Fail("获取工单定尺长度失败");
        }
        catch (Exception ex) { return ApiResponse<List<decimal>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>取订单定尺长度集合（提交前做 B 档提醒 / C 档红警判定用）</summary>
    public async Task<ApiResponse<List<decimal>>> GetOrderFixedLengthsAsync(string salesOrderNo)
    {
        try
        {
            var url = $"{BaseUrl}/order-fixed-lengths?salesOrderNo={Uri.EscapeDataString(salesOrderNo ?? "")}";
            return await _http.GetFromJsonAsync<ApiResponse<List<decimal>>>(url)
                   ?? ApiResponse<List<decimal>>.Fail("获取订单定尺长度失败");
        }
        catch (Exception ex) { return ApiResponse<List<decimal>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    public async Task<ApiResponse<object>> DeleteProductionRecordAsync(int id)
    {
        try
        {
            return await _http.DeleteFromJsonAsync<ApiResponse<object>>($"{BaseUrl}/record/{id}")
                   ?? ApiResponse<object>.Fail("删除失败");
        }
        catch (Exception ex) { return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 工段委外 ==========

    // ========== 跨批次查询（用于独立页面） ==========

    public async Task<ApiResponse<PagedResult<ProductionRecordDto>>> GetAllProductionRecordsAsync(int pageIndex = 1, int pageSize = 20, string? keyword = null, string? sortBy = null, bool isDescending = true, DateTime? execDateFrom = null, DateTime? execDateTo = null, string? filters = null)
    {
        try
        {
            var url = $"{BaseUrl}/all/records?pageIndex={pageIndex}&pageSize={pageSize}&isDescending={isDescending.ToString().ToLower()}";
            if (!string.IsNullOrEmpty(keyword)) url += $"&keyword={Uri.EscapeDataString(keyword)}";
            if (!string.IsNullOrEmpty(sortBy)) url += $"&sortBy={Uri.EscapeDataString(sortBy)}";
            if (execDateFrom.HasValue) url += $"&execDateFrom={execDateFrom.Value:yyyy-MM-dd}";
            if (execDateTo.HasValue) url += $"&execDateTo={execDateTo.Value:yyyy-MM-dd}";
            if (!string.IsNullOrEmpty(filters)) url += $"&filters={Uri.EscapeDataString(filters)}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<ProductionRecordDto>>>(url)
                   ?? ApiResponse<PagedResult<ProductionRecordDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<ProductionRecordDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 跨生产批号查询所有定尺切割明细（平铺，供「定尺数据」只读页面使用）
    /// </summary>
    public async Task<ApiResponse<PagedResult<ProductionRecordCutLineListDto>>> GetAllCutLinesAsync(int pageIndex = 1, int pageSize = 20, string? keyword = null, string? sortBy = null, bool isDescending = true, DateTime? execDateFrom = null, DateTime? execDateTo = null, decimal? cutLengthFrom = null, decimal? cutLengthTo = null, string? filters = null)
    {
        try
        {
            var url = $"{BaseUrl}/all/cut-lines?pageIndex={pageIndex}&pageSize={pageSize}&isDescending={isDescending.ToString().ToLower()}";
            if (!string.IsNullOrEmpty(keyword)) url += $"&keyword={Uri.EscapeDataString(keyword)}";
            if (!string.IsNullOrEmpty(sortBy)) url += $"&sortBy={Uri.EscapeDataString(sortBy)}";
            if (execDateFrom.HasValue) url += $"&execDateFrom={execDateFrom.Value:yyyy-MM-dd}";
            if (execDateTo.HasValue) url += $"&execDateTo={execDateTo.Value:yyyy-MM-dd}";
            if (cutLengthFrom.HasValue) url += $"&cutLengthFrom={cutLengthFrom.Value.ToString("G29")}";
            if (cutLengthTo.HasValue) url += $"&cutLengthTo={cutLengthTo.Value.ToString("G29")}";
            if (!string.IsNullOrEmpty(filters)) url += $"&filters={Uri.EscapeDataString(filters)}";
            return await _http.GetFromJsonAsync<ApiResponse<PagedResult<ProductionRecordCutLineListDto>>>(url)
                   ?? ApiResponse<PagedResult<ProductionRecordCutLineListDto>>.Fail("获取数据失败");
        }
        catch (Exception ex) { return ApiResponse<PagedResult<ProductionRecordCutLineListDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 筛选上下文 ==========

    /// <summary>
    /// 获取定尺明细筛选上下文（各列去重值），用于「定尺数据」页 ExcelFilter 下拉选项
    /// </summary>
    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetCutLineFilterContextsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/all/cut-lines/filter-contexts")
                   ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex) { return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 获取生产记录筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetFilterContextsAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/all/filter-contexts")
                   ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex) { return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 批次跟踪字段 ==========

    /// <summary>
    /// 获取批次跟踪可视化数据
    /// </summary>
    public async Task<ApiResponse<BatchTrackingVisualDto>> GetTrackingVisualAsync(int batchId)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<BatchTrackingVisualDto>>($"{ApiEndpoints.Batch}/{batchId}/tracking")
                   ?? ApiResponse<BatchTrackingVisualDto>.Fail("获取跟踪数据失败");
        }
        catch (Exception ex) { return ApiResponse<BatchTrackingVisualDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    // ========== 照片附件 ==========

    public async Task<ApiResponse<List<ProductionRecordAttachmentDto>>> GetAttachmentsAsync(int id)
    {
        try
        {
            return await _http.GetFromJsonAsync<ApiResponse<List<ProductionRecordAttachmentDto>>>($"{BaseUrl}/{id}/attachments")
                   ?? ApiResponse<List<ProductionRecordAttachmentDto>>.Fail("获取照片失败");
        }
        catch (Exception ex) { return ApiResponse<List<ProductionRecordAttachmentDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>上传照片（base64 转字节，前端已压缩）</summary>
    public async Task<ApiResponse<ProductionRecordAttachmentDto>> UploadAttachmentAsync(
        int id, byte[] content, string fileName, string contentType)
    {
        try
        {
            using var multipart = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(content);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            multipart.Add(fileContent, "file", fileName);

            return await _http.PostMultipartAsync<ApiResponse<ProductionRecordAttachmentDto>>(
                       $"{BaseUrl}/{id}/attachments", multipart)
                   ?? ApiResponse<ProductionRecordAttachmentDto>.Fail("上传失败");
        }
        catch (Exception ex) { return ApiResponse<ProductionRecordAttachmentDto>.Fail(ErrorMessageHelper.ToChinese(ex)); }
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
