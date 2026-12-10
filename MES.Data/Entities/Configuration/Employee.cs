namespace MES.Data.Entities.Configuration;

/// <summary>
/// 员工 — 扫码报工基础信息
/// </summary>
public class Employee : BaseEntity
{
    /// <summary>工号（二维码内容）</summary>
    public string Code { get; set; } = null!;

    /// <summary>姓名</summary>
    public string Name { get; set; } = null!;

    /// <summary>部门</summary>
    public string? Department { get; set; }

    /// <summary>岗位</summary>
    public string? Position { get; set; }

    /// <summary>岗位备注</summary>
    public string? PositionRemark { get; set; }

    /// <summary>工段名（存工段英文 Key，如 ColdRolling）— 扫码报工按工段过滤操作人下拉</summary>
    public string? SectionName { get; set; }

    /// <summary>
    /// 生产模式（存生产模式英文 Key 逗号串，如 "ColdRoll60,CutToLength"）— 操作人候选按「工段 ∩ 生产模式」过滤；
    /// 空 = 全生产模式通配；与批次生产模式 ProcessGroup.ProcessName 同构匹配
    /// </summary>
    public string? GroupName { get; set; }

    /// <summary>
    /// 报工职责（存报工职责英文 Key 逗号串，如 "Weighing,OutsourceHandling"）— 用于「工段+生产模式」匹配不适用的
    /// 特殊现场报工（称重/委外经办/巡检），职责命中的员工既是报工人员也是书面记录的可选人员；空 = 无报工职责。
    /// </summary>
    public string? ReportDuties { get; set; }

    /// <summary>是否启用</summary>
    public bool IsActive { get; set; } = true;
}
