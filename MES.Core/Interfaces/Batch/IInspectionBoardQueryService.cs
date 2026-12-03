using MES.Core.DTOs.Batch;

namespace MES.Core.Interfaces.Batch;

/// <summary>
/// 成检看板查询服务（批次执行上下文，只读）。
/// 数据源全部为核心表：ProductionBatch（Status==InFinalInspection）/ ProductionRecord /
/// QualityInspectionRecord / InventoryBatch / WorkOrderExecutionSummary / ProductRequirement，
/// 不读取任何计划薄表（WorkOrderPlan / BatchPlanSchedule / ColdRoll*）。
/// 消费者：订单进度树、工单执行看板（Stage3）、生产总览成品检验行。
/// </summary>
public interface IInspectionBoardQueryService
{
    /// <summary>
    /// 获取成检看板行（待检验 / 检验中 / 完成检验待入库 三档）。
    /// 行粒度 = 生产批号 + 成检类型；已入库批次脱离看板。
    /// </summary>
    Task<List<FinalInspectionPlanDto>> GetKanbanAsync();

    /// <summary>
    /// 获取「待检批支重汇总」：行=8 个成品检验项，列=待检验/检验中/汇总数据。
    /// 2026-11-04 由计划排程成检服务上收（数据源 100% 看板核心表，不读计划薄表），
    /// 报表总览消费。
    /// </summary>
    Task<List<FinalInspectionPlanSummaryRowDto>> GetSummaryAsync();
}
