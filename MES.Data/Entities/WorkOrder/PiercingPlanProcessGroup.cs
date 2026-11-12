namespace MES.Data.Entities.WorkOrder;

/// <summary>
/// 圆棒穿孔计划生产模式 — 对应 RoundBarPiercingPlan 的工艺路线
/// </summary>
public class PiercingPlanProcessGroup : BaseEntity
{
    /// <summary>
    /// 关联圆棒穿孔计划ID
    /// </summary>
    public int RoundBarPiercingPlanId { get; set; }

    /// <summary>
    /// 组内序号
    /// </summary>
    public int SequenceNumber { get; set; }

    // ========== 基础信息 ==========

    public string ProcessName { get; set; } = null!;
    public string? ManufacturingSpec { get; set; }
    public string? OuterDiameterTolerance { get; set; }
    public string? WallThicknessTolerance { get; set; }
    public string? ManufacturingLength { get; set; }
    // 断切倍率（整数，空 = 1）
    public int? CuttingTreatment { get; set; }
    // 内模规（可现场调整，不与外径/壁厚公差联动计算）
    public string? InnerDieSpec { get; set; }
    // 热处理温度（按道次设置，如"1080"）
    public string? HeatTreatmentTemp { get; set; }
    // 热处理保温（按道次设置，如"10"）
    public string? HeatTreatmentSoak { get; set; }
    public string? Remark { get; set; }

    // ========== 工段 ==========

    public int? ColdRolling { get; set; }
    public int? OilPipeCut { get; set; }
    public int? Degrease { get; set; }
    public int? EmulsionWash { get; set; }
    public int? UltrasonicWash { get; set; }
    public int? ClothPolish { get; set; }
    public int? BrightAnnealing { get; set; }
    public int? Solution { get; set; }
    public int? Straighten { get; set; }
    public int? CutToLength { get; set; }
    public int? ThicknessMeasure { get; set; }
    public int? Pickle { get; set; }
    public int? OuterPolish { get; set; }
    public int? InnerPolish { get; set; }
    public int? InnerGrinding { get; set; }
    public int? OuterSpotGrinding { get; set; }
    public int? SandBlasting { get; set; }
    public int? ShotBlasting { get; set; }
    public int? Inspection { get; set; }
    public int? WeldingHead { get; set; }
    public int? Welding { get; set; }
    public int? Lubrication { get; set; }
    public int? Packing { get; set; }
    public int? Warehouse { get; set; }
    public int? Extra1 { get; set; }
    public int? Extra2 { get; set; }

    // ========== 6 个库内自定义工段（2026-09-27 提升为一等工段；空=本生产模式不做该工段） ==========

    public int? ColdDraw { get; set; }
    public int? EndCutting { get; set; }
    public int? InspectionSpare1 { get; set; }
    public int? InspectionSpare2 { get; set; }
    public int? Chamfering { get; set; }
    public int? OtherDeformation { get; set; }

    // ========== 检验项执行顺序（与生产工段共用同一序号空间，空=本生产模式不做该项） ==========

    public int? PMIInspection { get; set; }
    public int? Endoscopy { get; set; }
    public int? HydrostaticPressure { get; set; }
    public int? UnderwaterPneumatic { get; set; }
    public int? EddyCurrent { get; set; }
    public int? Ultrasonic { get; set; }
    public int? PortColoring { get; set; }
}
