using MES.Core.Enums;
using MES.Core.Models;

using MES.Core.DTOs.Warehouse;
using MES.Core.DTOs.Materials;
using MES.Core.DTOs.WorkOrder;
using MES.Core.DTOs.Batch;
namespace MES.Core.Interfaces.WorkOrder;

/// <summary>
/// 用料计划服务接口
/// </summary>
public interface IMaterialPlanService
{
    // ========== 原料采购计划 ==========

    /// <summary>
    /// 获取工单的原料采购计划列表
    /// </summary>
    Task<List<PurchaseSemiPlanDto>> GetSemiPlansAsync(int workOrderId);

    /// <summary>
    /// 获取单个原料采购计划详情
    /// </summary>
    Task<PurchaseSemiPlanDto> GetSemiPlanByIdAsync(int id);

    /// <summary>
    /// 创建原料采购计划（含测算）
    /// </summary>
    Task<PurchaseSemiPlanDto> CreateSemiPlanAsync(CreatePurchaseSemiPlanRequest request);

    /// <summary>
    /// 更新原料采购计划
    /// </summary>
    Task<PurchaseSemiPlanDto> UpdateSemiPlanAsync(int id, CreatePurchaseSemiPlanRequest request);

    /// <summary>
    /// 删除原料采购计划
    /// </summary>
    Task DeleteSemiPlanAsync(int id);

    // ========== 成品采购计划 ==========

    /// <summary>
    /// 获取工单的成品采购计划列表
    /// </summary>
    Task<List<PurchaseFinishedPlanDto>> GetFinishedPlansAsync(int workOrderId);

    /// <summary>
    /// 获取单个成品采购计划详情
    /// </summary>
    Task<PurchaseFinishedPlanDto> GetFinishedPlanByIdAsync(int id);

    /// <summary>
    /// 创建成品采购计划
    /// </summary>
    Task<PurchaseFinishedPlanDto> CreateFinishedPlanAsync(CreatePurchaseFinishedPlanRequest request);

    /// <summary>
    /// 批量创建成品采购计划
    /// </summary>
    Task<List<PurchaseFinishedPlanDto>> CreateFinishedPlanBatchAsync(List<CreatePurchaseFinishedPlanRequest> requests);

    /// <summary>
    /// 更新成品采购计划
    /// </summary>
    Task<PurchaseFinishedPlanDto> UpdateFinishedPlanAsync(int id, CreatePurchaseFinishedPlanRequest request);

    /// <summary>
    /// 删除成品采购计划
    /// </summary>
    Task DeleteFinishedPlanAsync(int id);

    // ========== 库存使用 / 库料改制（仅查询有无料，不再创建计划） ==========

    /// <summary>
    /// 获取工单可用库存批次列表
    /// </summary>
    Task<List<AvailableInventoryBatchDto>> GetAvailableInventoryAsync(int workOrderId, int? excludePlanId = null);

    /// <summary>
    /// 获取工单可用改制库存（根据改制类型筛选）
    /// </summary>
    Task<List<AvailableInventoryBatchDto>> GetAvailableReworkInventoryAsync(int workOrderId, ReworkType reworkType, int? excludePlanId = null);

    // ========== 用料测算 ==========

    /// <summary>
    /// 执行用料测算（前端传参，后端计算）
    /// </summary>
    Task<MaterialCalculateResult> CalculateAsync(MaterialCalculateRequest request);

    // ========== 圆棒穿孔计划 ==========

    /// <summary>
    /// 获取工单的圆棒穿孔计划列表
    /// </summary>
    Task<List<RoundBarPiercingPlanDto>> GetPiercingPlansAsync(int workOrderId);

    /// <summary>
    /// 获取单个圆棒穿孔计划详情
    /// </summary>
    Task<RoundBarPiercingPlanDto> GetPiercingPlanByIdAsync(int id);

    /// <summary>
    /// 创建圆棒穿孔计划（含测算）
    /// </summary>
    Task<RoundBarPiercingPlanDto> CreatePiercingPlanAsync(CreateRoundBarPiercingPlanRequest request);

    /// <summary>
    /// 更新圆棒穿孔计划
    /// </summary>
    Task<RoundBarPiercingPlanDto> UpdatePiercingPlanAsync(int id, UpdateRoundBarPiercingPlanRequest request);

    /// <summary>
    /// 删除圆棒穿孔计划
    /// </summary>
    Task DeletePiercingPlanAsync(int id);

    // ========== 打印 ==========

    /// <summary>
    /// 生成原料采购申请单PDF（返回byte[]）
    /// </summary>
    Task<byte[]> PrintSemiPlanAsync(int planId);

    /// <summary>
    /// 生成成品采购申请单PDF（返回byte[]）
    /// </summary>
    Task<byte[]> PrintFinishedPlanAsync(int planId);

    /// <summary>
    /// 生成圆棒穿孔计划PDF（返回byte[]）
    /// </summary>
    Task<byte[]> PrintPiercingPlanAsync(int planId);

    /// <summary>
    /// 批量打印选中工单的指定类型用料计划    /// </summary>
    Task<byte[]> PrintSelectedPlansAsync(MaterialPlanBatchPrintRequest request);

    // ========== 仓库出库工单号回填 ==========

    /// <summary>
    /// 按入库号批量查询用料计划所属工单号（仓库出库页自动填充「出库工单号」用）。
    /// 只返回该批次唯一命中一个有效计划工单（Planned/Confirmed）的记录；
    /// 多工单、无计划、已取消/已完成均不返回。
    /// </summary>
    Task<List<InventoryPlanWorkOrderDto>> GetInventoryPlanWorkOrdersAsync(IEnumerable<string> inventoryBatchNos);
}
