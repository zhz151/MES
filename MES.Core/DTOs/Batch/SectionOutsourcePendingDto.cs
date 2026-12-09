namespace MES.Core.DTOs.Batch;

/// <summary>
/// 实时委外在产汇总（扁平表，3 列：委外单位 / 工段 / 现在产，按工段规范序排序）。
/// 2026-12-09 改版：参考「月度委外数据」表口径，去掉月份维度，按（委外单位 × 工段）逐行展示「现在产」；
/// 委外单位含厂内车间（SectionOutsource.IsInternal=true，各车间单独成行）；末行为「合计」。
/// 数据口径 = 当前未回收的委外发出记录发出重量（回收+非正常回收未达发出 × 单工段 0.95 / 多工段 0.90 阈值），
/// 与发出年度无关的实时存量；工段归行按生产记录「月度生产量数据」表全工段样式（ProductionSummaryHelper）。
/// </summary>
public class SectionOutsourcePendingDto
{
    /// <summary>行 =（委外单位 × 工段）组合（含厂内），末尾含「合计」行</summary>
    public List<SectionOutsourcePendingRowDto> Rows { get; set; } = new();
}

/// <summary>实时委外在产行（一个委外单位在一个工段的当前未回收发出重量）。</summary>
public class SectionOutsourcePendingRowDto
{
    /// <summary>委外单位（厂内=车间名；合计行为"合计"）</summary>
    public string OutsourceUnit { get; set; } = string.Empty;

    /// <summary>工段（合计行为"合计"）</summary>
    public string SectionName { get; set; } = string.Empty;

    /// <summary>现在产(kg)：该（委外单位×工段）当前未回收的发出重量合计（前端 /1000 显示 t）</summary>
    public decimal NowInProduction { get; set; }
}
