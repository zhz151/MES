using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.Infrastructure;

/// <summary>
/// 按生产批号扫码解析结果（含该批次下的所有生产模式选项）
/// </summary>
public class ScanBatchResolveResultDto
{
    /// <summary>生产批号</summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>批次状态</summary>
    public BatchStatus Status { get; set; }

    /// <summary>批次状态中文显示</summary>
    public string StatusDisplay => EnumHelper.GetDisplayName(Status);

    /// <summary>工厂牌号（钢种）</summary>
    public string PlantGrade { get; set; } = null!;

    /// <summary>规格</summary>
    public string Specification { get; set; } = null!;

    /// <summary>挂牌号</summary>
    public string? TagNo { get; set; }

    /// <summary>单支重量（总重量/总支数，Round 4），用于扫码自动算重</summary>
    public decimal? UnitWeight { get; set; }

    /// <summary>批次当前委外单位（非空 = 委外在产，巡检表单带出「在产单位/车间」默认值）</summary>
    public string? CurrentOutsource { get; set; }

    // ---------- 当前位置建议（巡检按批次自动定位：在产当前工段 / 待产下一工段） ----------

    /// <summary>建议巡检工段所属生产模式 Id（解析不到为 null）</summary>
    public int? SuggestedProcessGroupId { get; set; }

    /// <summary>建议巡检工段 Key（英文；解析不到为 null）</summary>
    public string? SuggestedSectionKey { get; set; }

    /// <summary>建议工段位置：true=待产（当前工段已完工/批次未开工）、false=在产</summary>
    public bool SuggestedIsPending { get; set; }

    /// <summary>该批次下的所有生产模式选项</summary>
    public List<ProcessGroupOption> ProcessGroups { get; set; } = new();
}

/// <summary>
/// 生产模式选项
/// </summary>
public class ProcessGroupOption
{
    /// <summary>生产模式ID（数据库主键）</summary>
    public int Id { get; set; }

    /// <summary>序号</summary>
    public int SequenceNumber { get; set; }

    /// <summary>生产模式名称</summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>制造规格</summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>该生产模式包含的工段名称列表（用于按工位工段过滤）</summary>
    public List<string> SectionNames { get; set; } = new();

    /// <summary>是否检验生产模式（ProcessGroup.Inspection 有值）：成检可选组/自动匹配以此为准</summary>
    public bool IsInspectionGroup { get; set; }
}
