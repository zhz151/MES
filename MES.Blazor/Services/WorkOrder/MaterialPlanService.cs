using MES.Shared.Constants;
using MES.Core.Enums;
using MES.Core.Models;
using MES.Core.DTOs.Batch;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.WorkOrder;

namespace MES.Blazor.Services;

/// <summary>
/// 用料计划前端服务
/// </summary>
public class MaterialPlanService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.MaterialPlan;

    public MaterialPlanService(AuthHttpClient http)
    {
        _http = http;
    }

    #region 原料采购计划

    public async Task<ApiResponse<List<PurchaseSemiPlanDto>>> GetSemiPlansAsync(int workOrderId)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<PurchaseSemiPlanDto>>>($"{BaseUrl}/semi/{workOrderId}");
            return response ?? ApiResponse<List<PurchaseSemiPlanDto>>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<PurchaseSemiPlanDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<PurchaseSemiPlanDto>> GetSemiPlanByIdAsync(int id)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<PurchaseSemiPlanDto>>($"{BaseUrl}/semi/detail/{id}");
            return response ?? ApiResponse<PurchaseSemiPlanDto>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PurchaseSemiPlanDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<PurchaseSemiPlanDto>> CreateSemiPlanAsync(CreatePurchaseSemiPlanRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<CreatePurchaseSemiPlanRequest, ApiResponse<PurchaseSemiPlanDto>>($"{BaseUrl}/semi", request);
            return response ?? ApiResponse<PurchaseSemiPlanDto>.Fail("创建失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PurchaseSemiPlanDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<PurchaseSemiPlanDto>> UpdateSemiPlanAsync(int id, CreatePurchaseSemiPlanRequest request)
    {
        try
        {
            var response = await _http.PutAsJsonAsync<CreatePurchaseSemiPlanRequest, ApiResponse<PurchaseSemiPlanDto>>($"{BaseUrl}/semi/{id}", request);
            return response ?? ApiResponse<PurchaseSemiPlanDto>.Fail("保存失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PurchaseSemiPlanDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse> DeleteSemiPlanAsync(int id)
    {
        try
        {
            var response = await _http.DeleteFromJsonAsync<ApiResponse>($"{BaseUrl}/semi/{id}");
            return response ?? ApiResponse.Fail("删除失败");
        }
        catch (Exception ex)
        {
            return ApiResponse.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    #endregion

    #region 成品采购计划

    public async Task<ApiResponse<List<PurchaseFinishedPlanDto>>> GetFinishedPlansAsync(int workOrderId)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<PurchaseFinishedPlanDto>>>($"{BaseUrl}/finished/{workOrderId}");
            return response ?? ApiResponse<List<PurchaseFinishedPlanDto>>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<PurchaseFinishedPlanDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<PurchaseFinishedPlanDto>> GetFinishedPlanByIdAsync(int id)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<PurchaseFinishedPlanDto>>($"{BaseUrl}/finished/detail/{id}");
            return response ?? ApiResponse<PurchaseFinishedPlanDto>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PurchaseFinishedPlanDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<PurchaseFinishedPlanDto>> UpdateFinishedPlanAsync(int id, CreatePurchaseFinishedPlanRequest request)
    {
        try
        {
            var response = await _http.PutAsJsonAsync<CreatePurchaseFinishedPlanRequest, ApiResponse<PurchaseFinishedPlanDto>>($"{BaseUrl}/finished/{id}", request);
            return response ?? ApiResponse<PurchaseFinishedPlanDto>.Fail("更新失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<PurchaseFinishedPlanDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<List<PurchaseFinishedPlanDto>>> CreateFinishedPlanBatchAsync(List<CreatePurchaseFinishedPlanRequest> requests)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<List<CreatePurchaseFinishedPlanRequest>, ApiResponse<List<PurchaseFinishedPlanDto>>>($"{BaseUrl}/finished/batch", requests);
            return response ?? ApiResponse<List<PurchaseFinishedPlanDto>>.Fail("批量创建失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<PurchaseFinishedPlanDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse> DeleteFinishedPlanAsync(int id)
    {
        try
        {
            var response = await _http.DeleteFromJsonAsync<ApiResponse>($"{BaseUrl}/finished/{id}");
            return response ?? ApiResponse.Fail("删除失败");
        }
        catch (Exception ex)
        {
            return ApiResponse.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    #endregion

    #region 库存使用 / 库料改制（仅查询有无料，不再创建计划）

    /// <summary>
    /// 按入库号批量查询用料计划所属工单号（仓库出库页自动填充「出库工单号」用）
    /// 只返回唯一命中一个有效计划工单的批次
    /// </summary>
    public async Task<ApiResponse<List<InventoryPlanWorkOrderDto>>> GetInventoryPlanWorkOrdersAsync(IEnumerable<string> inventoryBatchNos)
    {
        try
        {
            var nos = string.Join(",", inventoryBatchNos
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => Uri.EscapeDataString(n.Trim())));
            if (string.IsNullOrEmpty(nos))
                return ApiResponse<List<InventoryPlanWorkOrderDto>>.Ok(new List<InventoryPlanWorkOrderDto>(), "查询成功");

            var response = await _http.GetFromJsonAsync<ApiResponse<List<InventoryPlanWorkOrderDto>>>($"{BaseUrl}/plan-work-orders?batchNos={nos}");
            return response ?? ApiResponse<List<InventoryPlanWorkOrderDto>>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<InventoryPlanWorkOrderDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<List<AvailableInventoryBatchDto>>> GetAvailableInventoryAsync(int workOrderId, int? excludePlanId = null)
    {
        try
        {
            var url = $"{BaseUrl}/inventory/available/{workOrderId}";
            if (excludePlanId.HasValue)
                url += $"?excludePlanId={excludePlanId.Value}";
            var response = await _http.GetFromJsonAsync<ApiResponse<List<AvailableInventoryBatchDto>>>(url);
            return response ?? ApiResponse<List<AvailableInventoryBatchDto>>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<AvailableInventoryBatchDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<List<AvailableInventoryBatchDto>>> GetAvailableReworkInventoryAsync(int workOrderId, ReworkType reworkType, int? excludePlanId = null)
    {
        try
        {
            var url = $"{BaseUrl}/rework-inventory/{workOrderId}?reworkType={reworkType}";
            if (excludePlanId.HasValue)
                url += $"&excludePlanId={excludePlanId.Value}";
            var response = await _http.GetFromJsonAsync<ApiResponse<List<AvailableInventoryBatchDto>>>(url);
            return response ?? ApiResponse<List<AvailableInventoryBatchDto>>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<AvailableInventoryBatchDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    #endregion

    #region 圆棒穿孔计划

    public async Task<ApiResponse<List<RoundBarPiercingPlanDto>>> GetPiercingPlansAsync(int workOrderId)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<List<RoundBarPiercingPlanDto>>>($"{BaseUrl}/piercing/{workOrderId}");
            return response ?? ApiResponse<List<RoundBarPiercingPlanDto>>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<RoundBarPiercingPlanDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<RoundBarPiercingPlanDto>> GetPiercingPlanByIdAsync(int id)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<RoundBarPiercingPlanDto>>($"{BaseUrl}/piercing/detail/{id}");
            return response ?? ApiResponse<RoundBarPiercingPlanDto>.Fail("获取数据失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<RoundBarPiercingPlanDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<RoundBarPiercingPlanDto>> CreatePiercingPlanAsync(CreateRoundBarPiercingPlanRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<CreateRoundBarPiercingPlanRequest, ApiResponse<RoundBarPiercingPlanDto>>($"{BaseUrl}/piercing", request);
            return response ?? ApiResponse<RoundBarPiercingPlanDto>.Fail("创建失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<RoundBarPiercingPlanDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse<RoundBarPiercingPlanDto>> UpdatePiercingPlanAsync(int id, UpdateRoundBarPiercingPlanRequest request)
    {
        try
        {
            var response = await _http.PutAsJsonAsync<UpdateRoundBarPiercingPlanRequest, ApiResponse<RoundBarPiercingPlanDto>>($"{BaseUrl}/piercing/{id}", request);
            return response ?? ApiResponse<RoundBarPiercingPlanDto>.Fail("更新失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<RoundBarPiercingPlanDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    public async Task<ApiResponse> DeletePiercingPlanAsync(int id)
    {
        try
        {
            var response = await _http.DeleteFromJsonAsync<ApiResponse>($"{BaseUrl}/piercing/{id}");
            return response ?? ApiResponse.Fail("删除失败");
        }
        catch (Exception ex)
        {
            return ApiResponse.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    #endregion

    #region 测算

    public async Task<ApiResponse<MaterialCalculateResult>> CalculateAsync(MaterialCalculateRequest request)
    {
        try
        {
            var response = await _http.PostAsJsonAsync<MaterialCalculateRequest, ApiResponse<MaterialCalculateResult>>($"{BaseUrl}/calculate", request);
            return response ?? ApiResponse<MaterialCalculateResult>.Fail("测算失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<MaterialCalculateResult>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    #endregion
}
