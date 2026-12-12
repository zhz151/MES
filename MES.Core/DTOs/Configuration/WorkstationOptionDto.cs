using MES.Core.Enums;

namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 工位下拉选项（扫码页「选择工位」用，仅登录可读）。
/// 2026-12-12：现场工位码缺失/损坏时，员工按「报工类型 → 工段」分组选择工位，替代原手输编码。
/// </summary>
public class WorkstationOptionDto
{
    public string Code { get; set; } = null!;
    public string? Name { get; set; }
    /// <summary>工段/检验项英文 Key（不绑定工段的报工类型为 null）</summary>
    public string? SectionName { get; set; }
    public ReportTemplateType ReportType { get; set; }
}
