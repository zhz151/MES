using MES.Core.Enums;

namespace MES.Data.Entities.Quality;

/// <summary>
/// 无损检验报告（2026-11-01）。
/// <para>
/// 无损检测（涡流 <see cref="MES.Core.Constants.SectionKeys.EddyCurrent"/> / 超声波 <see cref="MES.Core.Constants.SectionKeys.Ultrasonic"/>）
/// 分两笔账：
/// 1) 流水账 = <see cref="QualityInspectionRecord"/>（只记检验项目、日期、检验员、支数、重量、合格/不合格去向）；
/// 2) 报告 = 本表（记载 14 项 NDT 技术参数）。
/// 两笔账**松关联**：按 <see cref="ProductionBatchNo"/> + <see cref="InspectionType"/> + <see cref="InspectionDate"/> 对应，
/// 不建外键（与「理化检测」9 类记录的建模方式一致）。
/// </para>
/// </summary>
public class NdtInspectionReport : BaseEntity
{
    // ========== 关联 ==========

    /// <summary>生产批号（与检验记录/理化检测同口径，松关联）</summary>
    public string ProductionBatchNo { get; set; } = null!;

    // ========== 执行信息 ==========

    /// <summary>检验日期</summary>
    public DateTime InspectionDate { get; set; }

    /// <summary>检验员</summary>
    public string Inspector { get; set; } = null!;

    /// <summary>班次</summary>
    public ShiftType? Shift { get; set; }

    /// <summary>
    /// 检验类型（检验工段英文 Key，见 <see cref="MES.Core.Constants.SectionKeys"/>）。
    /// 仅允许 EddyCurrent（涡流）/ Ultrasonic（超声波），服务层校验。
    /// ⚠️ 2026-11-02 起原 <c>InspectionItem</c> 枚举删除，本列直接存工段 Key。
    /// </summary>
    public string InspectionType { get; set; } = null!;

    // ========== 技术参数（2026-11-01 自 QualityInspectionRecord 平移） ==========

    /// <summary>资格等级</summary>
    public string? QualificationLevel { get; set; }

    /// <summary>检验标准</summary>
    public string? InspectionStandard { get; set; }

    /// <summary>检验等级</summary>
    public string? InspectionGrade { get; set; }

    /// <summary>仪器型号</summary>
    public string? InstrumentModel { get; set; }

    /// <summary>检验方式</summary>
    public string? NdtMethod { get; set; }

    /// <summary>标样尺寸</summary>
    public string? StandardSampleSize { get; set; }

    /// <summary>标样缺陷</summary>
    public string? StandardSampleDefect { get; set; }

    /// <summary>探头类型</summary>
    public string? ProbeType { get; set; }

    /// <summary>耦合剂</summary>
    public string? Couplant { get; set; }

    /// <summary>校准频率</summary>
    public string? CalibrationFrequency { get; set; }

    /// <summary>检测频率</summary>
    public string? DetectionFrequency { get; set; }

    /// <summary>检测灵敏度</summary>
    public string? DetectionSensitivity { get; set; }

    /// <summary>检测相位</summary>
    public string? DetectionPhase { get; set; }

    /// <summary>检测速度</summary>
    public string? DetectionSpeed { get; set; }

    // ========== 判定与备注 ==========

    /// <summary>判定结论（合格 / 不合格）</summary>
    public string? Judgment { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
