using System.Text.Json;
using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Order;
using MES.Core.DTOs.Warehouse;
using MES.Core.Enums;

namespace MES.Blazor.Services;

public class InventoryService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.Inventory;

    public InventoryService(AuthHttpClient http)
    {
        _http = http;
    }

    public async Task<ApiResponse<PagedResult<InventoryBatchDto>>> GetPagedAsync(InventoryQueryParams query, string? filters = null)
    {
        try
        {
            var url = $"{BaseUrl}/list?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";

            if (!string.IsNullOrEmpty(query.Keyword))
                url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";

            if (query.WarehouseId.HasValue)
                url += $"&warehouseId={query.WarehouseId.Value}";

            if (query.InboundDateFrom.HasValue)
                url += $"&inboundDateFrom={query.InboundDateFrom.Value:yyyy-MM-dd}";

            if (query.InboundDateTo.HasValue)
                url += $"&inboundDateTo={query.InboundDateTo.Value:yyyy-MM-dd}";

            if (!string.IsNullOrEmpty(query.MaterialForm))
                url += $"&materialForm={Uri.EscapeDataString(query.MaterialForm)}";

            if (!string.IsNullOrEmpty(query.QualityStatus))
                url += $"&qualityStatus={Uri.EscapeDataString(query.QualityStatus)}";

            if (!string.IsNullOrEmpty(query.InboundSource))
                url += $"&inboundSource={Uri.EscapeDataString(query.InboundSource)}";

            if (!string.IsNullOrEmpty(query.PlantGrade))
                url += $"&plantGrade={Uri.EscapeDataString(query.PlantGrade)}";

            url += $"&onlyWithStock={query.OnlyWithStock}";

            if (!string.IsNullOrEmpty(query.WorkOrderNo))
                url += $"&workOrderNo={Uri.EscapeDataString(query.WorkOrderNo)}";

            if (!string.IsNullOrEmpty(filters)) url += $"&filters={Uri.EscapeDataString(filters)}";

            var response = await _http.GetFromJsonAsync<ApiResponse<PagedResult<InventoryBatchDto>>>(url);
            return response ?? ApiResponse<PagedResult<InventoryBatchDto>>.Fail("获取库存列表失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PagedResult<InventoryBatchDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<BatchInboundResult>> BatchInboundAsync(BatchInboundRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<BatchInboundRequest, ApiResponse<BatchInboundResult>>($"{BaseUrl}/batch-inbound", request);
            return response ?? ApiResponse<BatchInboundResult>.Fail("批量入库失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<BatchInboundResult>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 单条入库（免检转入确认走此路径：携带 SourceOutboundRecordId）
    /// </summary>
    public async Task<ApiResponse<InventoryBatchDto>> InboundAsync(CreateInboundRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<CreateInboundRequest, ApiResponse<InventoryBatchDto>>($"{BaseUrl}/inbound", request);
            return response ?? ApiResponse<InventoryBatchDto>.Fail("入库失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<InventoryBatchDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<BatchOutboundResult>> BatchOutboundAsync(BatchOutboundRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<BatchOutboundRequest, ApiResponse<BatchOutboundResult>>($"{BaseUrl}/batch-outbound", request);
            return response ?? ApiResponse<BatchOutboundResult>.Fail("批量出库失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<BatchOutboundResult>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<PagedResult<OutboundRecordDto>>> GetOutboundRecordsAsync(OutboundQueryParams query, string? filters = null)
    {
        try
        {
            var url = $"{BaseUrl}/outbound-records?pageIndex={query.PageIndex}&pageSize={query.PageSize}&sortBy={Uri.EscapeDataString(query.SortBy)}&isDescending={query.IsDescending}";

            if (query.InventoryBatchId.HasValue)
                url += $"&inventoryBatchId={query.InventoryBatchId.Value}";

            if (!string.IsNullOrEmpty(query.OutboundType))
                url += $"&outboundType={Uri.EscapeDataString(query.OutboundType)}";

            if (query.WarehouseId.HasValue)
                url += $"&warehouseId={query.WarehouseId.Value}";

            if (query.StartDate.HasValue)
                url += $"&startDate={query.StartDate.Value:yyyy-MM-dd}";

            if (query.EndDate.HasValue)
                url += $"&endDate={query.EndDate.Value:yyyy-MM-dd}";

            if (!string.IsNullOrEmpty(query.Keyword))
                url += $"&keyword={Uri.EscapeDataString(query.Keyword)}";

            if (!string.IsNullOrEmpty(filters)) url += $"&filters={Uri.EscapeDataString(filters)}";

            var response = await _http.GetFromJsonAsync<ApiResponse<PagedResult<OutboundRecordDto>>>(url);
            return response ?? ApiResponse<PagedResult<OutboundRecordDto>>.Fail("获取出库记录失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PagedResult<OutboundRecordDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 待确认的免检转出清单（指定目标仓库，2026-12-05）
    /// </summary>
    public async Task<ApiResponse<List<PendingExemptTransferDto>>> GetPendingExemptTransfersAsync(int warehouseId)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<PendingExemptTransferDto>>>(
                $"{BaseUrl}/exempt-transfers/pending?warehouseId={warehouseId}");
            return response ?? ApiResponse<List<PendingExemptTransferDto>>.Fail("获取待确认免检转入失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<PendingExemptTransferDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>未完成待入库：物料采购（Open / Partial，余量按重量差；按目标仓库允许形态过滤）</summary>
    public Task<ApiResponse<List<PendingPurchaseInboundDto>>> GetPendingPurchasesAsync(string? warehouseCode, string? keyword = null)
        => GetPendingInboundAsync<PendingPurchaseInboundDto>("pending-purchases", warehouseCode, keyword, "获取采购待入库失败");

    /// <summary>未完成待入库：委外穿孔子项（已发出、未完成；按目标仓库允许形态过滤）</summary>
    public Task<ApiResponse<List<PendingPiercingInboundDto>>> GetPendingPiercingsAsync(string? warehouseCode, string? keyword = null)
        => GetPendingInboundAsync<PendingPiercingInboundDto>("pending-piercings", warehouseCode, keyword, "获取委外穿孔待入库失败");

    /// <summary>未完成待入库：委外制成品（已发出、未完成）</summary>
    public Task<ApiResponse<List<PendingSubcontractFinishedInboundDto>>> GetPendingSubcontractFinishedAsync(string? warehouseCode, string? keyword = null)
        => GetPendingInboundAsync<PendingSubcontractFinishedInboundDto>("pending-subcontract-finished", warehouseCode, keyword, "获取委外制成品待入库失败");

    private async Task<ApiResponse<List<T>>> GetPendingInboundAsync<T>(string action, string? warehouseCode, string? keyword, string failMessage)
    {
        try
        {
            var query = new List<string>();
            if (!string.IsNullOrWhiteSpace(warehouseCode))
                query.Add($"warehouseCode={Uri.EscapeDataString(warehouseCode.Trim())}");
            if (!string.IsNullOrWhiteSpace(keyword))
                query.Add($"keyword={Uri.EscapeDataString(keyword.Trim())}");
            var url = query.Count > 0
                ? $"{BaseUrl}/{action}?{string.Join("&", query)}"
                : $"{BaseUrl}/{action}";
            var response = await _http.GetFromJsonAsync<ApiResponse<List<T>>>(url);
            return response ?? ApiResponse<List<T>>.Fail(failMessage);
        }
        catch (Exception ex)
        {
            return ApiResponse<List<T>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<InventoryBatchDto>> UpdateInventoryBatchAsync(int id, UpdateInventoryBatchRequest request)
    {
        try
        {
            var response = await _http.PutAsJsonAsync<UpdateInventoryBatchRequest, ApiResponse<InventoryBatchDto>>($"{BaseUrl}/{id}", request);
            return response ?? ApiResponse<InventoryBatchDto>.Fail("更新失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<InventoryBatchDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<object>> HardDeleteInventoryBatchAsync(int id)
    {
        try
        {
            var response = await _http.DeleteFromJsonAsync<ApiResponse<object>>($"{BaseUrl}/{id}");
            return response ?? ApiResponse<object>.Fail("删除失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<OutboundRecordDto>> UpdateOutboundRecordAsync(long id, UpdateOutboundRecordRequest request)
    {
        try
        {
            var response = await _http.PutAsJsonAsync<UpdateOutboundRecordRequest, ApiResponse<OutboundRecordDto>>($"{BaseUrl}/outbound-records/{id}", request);
            return response ?? ApiResponse<OutboundRecordDto>.Fail("更新失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<OutboundRecordDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<object>> HardDeleteOutboundRecordAsync(long id)
    {
        try
        {
            var response = await _http.DeleteFromJsonAsync<ApiResponse<object>>($"{BaseUrl}/outbound-records/{id}");
            return response ?? ApiResponse<object>.Fail("删除失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<object>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<SourceOrderValidationResult>> ValidateSourceOrderAsync(string sourceOrderNo, string inboundSource, int? sourceOrderSequence = null)
    {
        try
        {
            return await _http.PostAsJsonAsync<object, ApiResponse<SourceOrderValidationResult>>(
                $"{BaseUrl}/validate-source-order",
                new { sourceOrderNo, inboundSource, sourceOrderSequence })
                ?? ApiResponse<SourceOrderValidationResult>.Fail("验证失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<SourceOrderValidationResult>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<SourceOrderValidationResult>> ValidateProductionBatchAsync(string productionBatchNo)
    {
        try
        {
            return await _http.PostAsJsonAsync<object, ApiResponse<SourceOrderValidationResult>>(
                $"{BaseUrl}/validate-production-batch",
                new { productionBatchNo })
                ?? ApiResponse<SourceOrderValidationResult>.Fail("验证失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<SourceOrderValidationResult>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    // ========== 工单号验证 ==========

    /// <summary>
    /// 获取入库批次中工单号不存在的批次列表（实时扫描）
    /// </summary>
    public async Task<ApiResponse<List<InventoryBatchWorkOrderMismatchDto>>> GetMismatchedBatchesAsync(int? warehouseId = null)
    {
        try
        {
            var url = $"{BaseUrl}/mismatched-batches";
            if (warehouseId.HasValue)
                url += $"?warehouseId={warehouseId.Value}";
            var response = await _http.GetFromJsonAsync<ApiResponse<List<InventoryBatchWorkOrderMismatchDto>>>(url);
            return response ?? ApiResponse<List<InventoryBatchWorkOrderMismatchDto>>.Fail("查询失败");
        }
        catch (Exception ex) { return ApiResponse<List<InventoryBatchWorkOrderMismatchDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 获取来源单号关联工单号已变更的入库批次列表（实时扫描）
    /// </summary>
    public async Task<ApiResponse<List<SourceOrderChangedBatchDto>>> GetSourceOrderChangedBatchesAsync(int? warehouseId = null)
    {
        try
        {
            var url = $"{BaseUrl}/source-order-changed-batches";
            if (warehouseId.HasValue)
                url += $"?warehouseId={warehouseId.Value}";
            var response = await _http.GetFromJsonAsync<ApiResponse<List<SourceOrderChangedBatchDto>>>(url);
            return response ?? ApiResponse<List<SourceOrderChangedBatchDto>>.Fail("查询失败");
        }
        catch (Exception ex) { return ApiResponse<List<SourceOrderChangedBatchDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 按入库批次来源（采购单号/委外单号+序号/生产批号）解析应关联的工单号+订单号
    /// （入库更正页点击「关联工单=是」时即时回填）
    /// </summary>
    public async Task<ApiResponse<SourceOrderValidationResult>> ResolveLinkedWorkOrderAsync(int batchId)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<SourceOrderValidationResult>>(
                $"{BaseUrl}/resolve-linked-work-order?batchId={batchId}");
            return response ?? ApiResponse<SourceOrderValidationResult>.Fail("查询失败");
        }
        catch (Exception ex) { return ApiResponse<SourceOrderValidationResult>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 退货出库「原采购/委外单」候选（按生产批次投料链自动溯源）
    /// </summary>
    public async Task<ApiResponse<List<ReturnSourceCandidateDto>>> GetReturnSourceCandidatesAsync(int batchId)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<ReturnSourceCandidateDto>>>(
                $"{BaseUrl}/return-source-candidates?batchId={batchId}");
            return response ?? ApiResponse<List<ReturnSourceCandidateDto>>.Fail("查询失败");
        }
        catch (Exception ex) { return ApiResponse<List<ReturnSourceCandidateDto>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 按出库工单号查客户简称（销售出库「目标单位」自动填充，2026-11-24）
    /// </summary>
    public async Task<ApiResponse<string?>> GetWorkOrderCustomerNameAsync(string workOrderNo)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<string?>>(
                $"{BaseUrl}/workorder-customer-name?workOrderNo={Uri.EscapeDataString(workOrderNo)}");
            return response ?? ApiResponse<string?>.Fail("查询失败");
        }
        catch (Exception ex) { return ApiResponse<string?>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 按委外单号查供应商名称（委外出库「目标单位」自动填充，WW/WZ 自动识别，2026-11-24）
    /// </summary>
    public async Task<ApiResponse<string?>> GetSourceOrderSupplierAsync(string sourceOrderNo)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<string?>>(
                $"{BaseUrl}/source-order-supplier?sourceOrderNo={Uri.EscapeDataString(sourceOrderNo)}");
            return response ?? ApiResponse<string?>.Fail("查询失败");
        }
        catch (Exception ex) { return ApiResponse<string?>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

    /// <summary>
    /// 获取仓库入库批次中引用的所有工单号（用于过滤工单变更通知）
    /// </summary>
    public async Task<ApiResponse<List<string>>> GetWorkOrderNosByWarehouseAsync(int warehouseId)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<string>>>($"{BaseUrl}/workorder-nos/{warehouseId}");
            return response ?? ApiResponse<List<string>>.Fail("查询失败");
        }
        catch (Exception ex) { return ApiResponse<List<string>>.Fail(ErrorMessageHelper.ToChinese(ex)); }
    }

// ========== 筛选上下文 ==========

    /// <summary>
    /// 获取出库记录筛选上下文（各列去重值），用于 ExcelFilter 下拉选项
    /// </summary>
    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetFilterContextsAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/outbound-filter-contexts");
            return response ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 获取库存批次筛选上下文（各列去重值），用于 ExcelFilter 下拉选项（入库/库存页面使用）
    /// </summary>
    /// <summary>
    /// 获取成品包装记录候选（成品库入库页「包装编号」下拉 + 自动填充）
    /// </summary>
    /// <param name="warehouseCode">目标仓库编码：只返回入库向匹配的包装记录（FG / FG_STOCK）</param>
    /// <param name="destination">直接指定入库向（对外库 = EntrustedFinished）；优先于 warehouseCode</param>
    public async Task<ApiResponse<List<PackagingInboundOptionDto>>> GetPackagingOptionsAsync(
        string? keyword = null, string? warehouseCode = null, PackagingDestination? destination = null)
    {
        try
        {
            var query = new List<string>();
            if (!string.IsNullOrWhiteSpace(keyword))
                query.Add($"keyword={Uri.EscapeDataString(keyword)}");
            if (!string.IsNullOrWhiteSpace(warehouseCode))
                query.Add($"warehouseCode={Uri.EscapeDataString(warehouseCode)}");
            if (destination is { } dest)
                query.Add($"destination={dest}");
            var url = query.Count > 0
                ? $"{BaseUrl}/packaging-options?{string.Join("&", query)}"
                : $"{BaseUrl}/packaging-options";
            var response = await _http.GetFromJsonAsync<ApiResponse<List<PackagingInboundOptionDto>>>(url);
            return response ?? ApiResponse<List<PackagingInboundOptionDto>>.Fail("获取包装编号候选失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<PackagingInboundOptionDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<Dictionary<string, List<string>>>> GetInventoryFilterContextsAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<Dictionary<string, List<string>>>>($"{BaseUrl}/inventory-filter-contexts");
            return response ?? ApiResponse<Dictionary<string, List<string>>>.Fail("获取筛选上下文失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<Dictionary<string, List<string>>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>
    /// 月度库存变化汇总（行=材料，列=期初+12月入/出/结+合计；结存为真实全口径，入/出按来源/类型 5 分）
    /// </summary>
    public async Task<ApiResponse<MonthlyStockSummaryResultDto>> GetMonthlyStockSummaryAsync()
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<MonthlyStockSummaryResultDto>>($"{BaseUrl}/monthly-stock-summary");
            return response ?? ApiResponse<MonthlyStockSummaryResultDto>.Fail("获取月度库存汇总失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<MonthlyStockSummaryResultDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
