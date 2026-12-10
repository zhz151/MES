namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 员工信息
/// </summary>
public class EmployeeDto
{
    public int Id { get; set; }
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Department { get; set; }
    public string? Position { get; set; }
    public string? PositionRemark { get; set; }
    /// <summary>工段名（英文 Key），扫码报工按工段过滤操作人</summary>
    public string? SectionName { get; set; }
    /// <summary>生产模式（生产模式英文 Key 逗号串可多生产模式），操作人候选按「工段 ∩ 生产模式」过滤；空=全生产模式通配</summary>
    public string? GroupName { get; set; }
    /// <summary>报工职责（ReportDutyKeys 英文 Key 逗号串），特殊现场报工（称重/委外经办/巡检）候选来源；空=无报工职责</summary>
    public string? ReportDuties { get; set; }
    public bool IsActive { get; set; } = true;
}
