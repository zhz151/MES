
using MES.Core.DTOs.Scheduling;
namespace MES.Core.Interfaces.Scheduling;

/// <summary>
/// 批次计划薄表服务接口 — 计划员手工编辑批次计划。
/// </summary>
public interface IBatchPlanScheduleService
{
    /// <summary>获取所有批次计划</summary>
    Task<List<BatchPlanScheduleDto>> GetAllAsync();

    /// <summary>保存单条批次计划</summary>
    Task<bool> SaveAsync(BatchPlanScheduleDto dto);

    /// <summary>全量计划：按当前视图计算并重置覆盖全部自动字段，清空手工调整标记</summary>
    Task<bool> PlanAllAsync(string? sectionTab);

    /// <summary>进度调整保留计划：自动行照常刷新，手工调整行保留目标组与备注</summary>
    Task<bool> PlanKeepAdjustmentAsync(string? sectionTab);

    /// <summary>单批重算（写路径调用：自动行刷新 + G11 薄表快照同步）</summary>
    Task<bool> RefreshBatchAsync(int batchId);

    /// <summary>批量重算指定批次（批次/报工/委外/需求调整等写路径调用）</summary>
    Task<bool> RefreshBatchesAsync(IReadOnlyCollection<int> batchIds);

    /// <summary>按工单号批量重算（工单排程/需求调整/工单执行读模型刷新后调用）</summary>
    Task<bool> RefreshByWorkOrderNosAsync(IEnumerable<string> workOrderNos);

    /// <summary>全量活跃批次重算（冷轧排程小表保存后调用）</summary>
    Task<bool> RefreshAllActiveAsync();
}
