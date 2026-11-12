namespace MES.Core.DTOs.Batch;

/// <summary>
/// 实时委外在产汇总（二维表，折叠卡片展示）。
/// 2026-11-04 由计划排程上下文整体上收至批次执行上下文：数据 100% 来自生产批次表，
/// 不含任何计划属性（原「流转 / 特急」两值已删除）。
/// 行 = 在产单位，列 = 有数据的工段（配置规范序），末尾追加「合计」行（列合计 + 行合计）。
/// 数据口径 = 状态在产/未产且有当前委外单位的批次「有效投料重量」（CurrentValidWeight），
/// 按（在产单位, 当前生产模式/当前工段）聚合，不依赖委外发出/回收（SectionOutsource/OutsourceRecovery）。
/// 单元格仅总量（kg，前端 /1000 显示 t，保留 1 位），0 值留空。
/// </summary>
public class SectionOutsourcePendingDto
{
    /// <summary>列 = 工段中文名（仅包含有数据的列，配置规范序）</summary>
    public List<string> Sections { get; set; } = new();

    /// <summary>行 = 在产单位（总量降序），末尾含「合计」行</summary>
    public List<SectionOutsourcePendingRowDto> Rows { get; set; } = new();
}

/// <summary>实时委外在产行（一个在产单位在各工段的在产重量）。</summary>
public class SectionOutsourcePendingRowDto
{
    /// <summary>在产单位（委外单位/厂内车间），「合计」行为合计</summary>
    public string OutsourceUnit { get; set; } = string.Empty;

    /// <summary>单元格，key = 工段中文名（与 <see cref="SectionOutsourcePendingDto.Sections"/> 对齐）</summary>
    public Dictionary<string, SectionOutsourcePendingCellDto> Cells { get; set; } = new();

    /// <summary>该在产单位所有工段合计</summary>
    public SectionOutsourcePendingCellDto TotalCell { get; set; } = new();
}

/// <summary>委外在产单元格（一个在产单位 × 一个工段）的重量。</summary>
public class SectionOutsourcePendingCellDto
{
    /// <summary>总量(kg)：该格所有批次有效投料重量之和</summary>
    public decimal Total { get; set; }
}
