using MES.Core.DTOs.Batch;

namespace MES.Core.Interfaces.Batch;

/// <summary>
/// 生产量汇总查询服务（批次执行上下文，只读）。
/// 数据源全部为核心表：ProductionRecord / OutsourceRecovery / QualityInspectionRecords，
/// 不读取任何计划薄表（WorkOrderPlan / BatchPlanSchedule / ColdRoll*）。
/// 消费者：批次生产记录页、报表总览、计划排程「批次计划」页（后者为消费方，非数据源）。
/// </summary>
public interface IProductionSummaryQueryService
{
    /// <summary>
    /// 近日生产量汇总：全库跨批次按工段统计前6日/前3日（均不含今日）/今日（实时）产量重量(kg)。
    /// </summary>
    Task<List<BatchPlanSummaryRowDto>> GetRecentSummaryAsync();

    /// <summary>
    /// 月度生产量汇总：全库跨批次按工段统计本年 1月~12月各月产量重量(kg)。
    /// </summary>
    Task<List<BatchPlanMonthlySummaryRowDto>> GetMonthlySummaryAsync();
}
