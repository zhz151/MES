using MES.Core.DTOs.Batch;

namespace MES.Core.Interfaces.Batch;

/// <summary>
/// 实时委外在产汇总查询（批次执行上下文）。
/// 2026-12-09 改版：对齐「月度委外数据」表现有产口径，扁平 3 列（委外单位 / 工段 / 现在产），按工段规范序排序，含厂内车间。
/// </summary>
public interface ISectionOutsourcePendingQueryService
{
    /// <summary>
    /// 实时委外在产扁平表：行 =（委外单位 × 工段，含厂内），末行「合计」。
    /// </summary>
    Task<SectionOutsourcePendingDto> GetPendingSummaryAsync();
}
