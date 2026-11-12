using MES.Core.DTOs.Batch;

namespace MES.Core.Interfaces.Batch;

/// <summary>
/// 实时委外在产汇总查询（批次执行上下文）。
/// 2026-11-04 由计划排程上下文的 <c>IBatchPlanService.GetOutsourcePendingAsync</c> 上收，
/// 数据源为生产批次表，不依赖任何计划薄表。
/// </summary>
public interface ISectionOutsourcePendingQueryService
{
    /// <summary>
    /// 实时委外在产二维表：行 = 在产单位，列 = 有数据的工段；末尾含「合计」行。
    /// </summary>
    Task<SectionOutsourcePendingDto> GetPendingSummaryAsync();
}
