using MES.Shared.Constants;
using MES.Core.Models;
using MES.Core.DTOs.WorkOrder;

namespace MES.Blazor.Services;

/// <summary>
/// 「待投料量汇总」前端服务
/// （2026-10-15 起：原「原锁计划及执行」列表页连同 GetPagedAsync / SetPreExecuteFlagsAsync
/// 一并删除，本类只服务 报表总览 Tab3 与 工单用料页卡片）
/// </summary>
public class RawMaterialLockPlanAndExecutionService
{
    private readonly AuthHttpClient _http;
    private const string BaseUrl = ApiEndpoints.RawMaterialLockPlan;

    public RawMaterialLockPlanAndExecutionService(AuthHttpClient http)
    {
        _http = http;
    }

    /// <summary>原锁「待投料量汇总」（标量 + 待投料矩阵，全部数值 kg）</summary>
    /// <param name="splitRows">true = 拆行模式（待投料 7 行 = 完善用料单行 + 执行 5 阶段 + 质量补料；成购 4 行 = 未购/已购未至/已至在库/已出库未开卡）；报表总览 Tab3 与工单用料计划总览页传 true</param>
    public async Task<ApiResponse<RawMaterialLockPendingSummaryDto>> GetPendingSummaryAsync(bool splitRows = false)
    {
        try
        {
            var response = await _http.GetFromJsonAsync<ApiResponse<RawMaterialLockPendingSummaryDto>>($"{BaseUrl}/pending-summary?splitRows={splitRows}");
            return response ?? ApiResponse<RawMaterialLockPendingSummaryDto>.Fail("获取待投料量汇总失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<RawMaterialLockPendingSummaryDto>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }

    /// <summary>「待投料量汇总」矩阵单元格下钻：该格（备注 × 紧急性）对应的工单清单</summary>
    /// <param name="remarkKey">备注英文 Key（ImprovePlan / ExecutePlan）或拆行伪键（RawMaterialLockMatrixRows）</param>
    /// <param name="urgencyKey">紧急性英文 Key</param>
    /// <param name="purchaseOnly">true = 成购矩阵格</param>
    public async Task<ApiResponse<List<PendingMaterialOrderDto>>> GetPendingOrdersAsync(string remarkKey, string urgencyKey, bool purchaseOnly)
    {
        try
        {
            var url = $"{BaseUrl}/pending-orders?remarkKey={Uri.EscapeDataString(remarkKey)}" +
                      $"&urgencyKey={Uri.EscapeDataString(urgencyKey ?? string.Empty)}&purchaseOnly={purchaseOnly}";
            var response = await _http.GetFromJsonAsync<ApiResponse<List<PendingMaterialOrderDto>>>(url);
            return response ?? ApiResponse<List<PendingMaterialOrderDto>>.Fail("获取工单清单失败");
        }
        catch (Exception ex)
        {
            return ApiResponse<List<PendingMaterialOrderDto>>.Fail(ErrorMessageHelper.ToChinese(ex));
        }
    }
}
