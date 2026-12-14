using MES.Core.Enums;

namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 工位信息
/// </summary>
public class WorkstationDto
{
    public int Id { get; set; }
    public string Code { get; set; } = null!;
    public string? Name { get; set; }
    /// <summary>
    /// 工段/检验项英文 Key（2026-12-11 起）：
    /// 普通报工工位存生产工段 Key 或 8 个检验项 Key（如 Ultrasonic / Inspection 表检）；
    /// 入缸出缸工位存生产工段 Key；委外收发/轧拉坯称重/巡检/自检不绑定工段，恒为 null。
    /// </summary>
    public string? SectionName { get; set; }
    public ReportTemplateType ReportType { get; set; }
    public bool IsActive { get; set; } = true;
}
