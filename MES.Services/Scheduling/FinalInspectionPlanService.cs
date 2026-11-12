using MES.Core.DTOs.Shared;
using MES.Core.Interfaces.Batch;
using MES.Core.Interfaces.Scheduling;
using MES.Services.Printing;

namespace MES.Services.Scheduling;

/// <summary>
/// 成检计划服务（计划排程上下文）— 2026-11-04 起为**薄壳**：
/// 看板主体的查询与判定逻辑已上收至批次执行上下文的 <see cref="IInspectionBoardQueryService"/>
/// （数据源 100% 核心表，不读计划薄表）；本服务只保留计划页自身特有的「待检批支重汇总」与打印。
/// </summary>
public class FinalInspectionPlanService : IFinalInspectionPlanService
{
    private readonly IInspectionBoardQueryService _board;

    public FinalInspectionPlanService(IInspectionBoardQueryService board)
    {
        _board = board;
    }

    /// <summary>获取成检看板行（委托批次执行上下文的核心实现，行为与上收前完全一致）</summary>
    public Task<List<FinalInspectionPlanDto>> GetKanbanAsync() => _board.GetKanbanAsync();

    /// <summary>
    /// 获取成检计划「待检批支重汇总」：2026-11-04 起整段逻辑已上收至批次执行上下文
    /// （<see cref="IInspectionBoardQueryService.GetSummaryAsync"/>，数据源 100% 核心表），
    /// 本方法仅为计划页保留的薄转发，口径与报表总览完全一致。
    /// </summary>
    public Task<List<FinalInspectionPlanSummaryRowDto>> GetSummaryAsync() => _board.GetSummaryAsync();

    /// <summary>打印选中行（Mode A：前端已准备数据）</summary>
    public Task<byte[]> PrintFileAsync(string title, List<Dictionary<string, object>> items, List<PrintColumnDef> columns)
    {
        var pdfBytes = FinalInspectionPlanPrintHelper.GeneratePdf(title, items, columns);
        return Task.FromResult(pdfBytes);
    }
}
