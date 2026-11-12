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
    public string? EquipmentName { get; set; }
    /// <summary>
    /// 工段英文 Key。2026-11-04 起检验项并入本字段：
    /// 成品检验工位存检验项 Key（如 Ultrasonic），过程检验工位固定「表检」Inspection。
    /// </summary>
    public string? SectionName { get; set; }
    public ReportTemplateType ReportType { get; set; }
    public bool IsActive { get; set; } = true;
}
