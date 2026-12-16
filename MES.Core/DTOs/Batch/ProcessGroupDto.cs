namespace MES.Core.DTOs.Batch;

/// <summary>
/// 生产模式DTO
/// </summary>
public class ProcessGroupDto
{
    public int Id { get; set; }
    public int ProductionBatchId { get; set; }
    public int SequenceNumber { get; set; }
    public string ProcessName { get; set; } = null!;
    public string? ManufacturingSpec { get; set; }
    public string? OuterDiameterTolerance { get; set; }
    public string? WallThicknessTolerance { get; set; }
    public string? ManufacturingLength { get; set; }
    /// <summary>断切倍率（最多 1 位小数，空 = 1；小数时备注必填）</summary>
    public decimal? CuttingTreatment { get; set; }
    public string? InnerDieSpec { get; set; }
    public string? HeatTreatmentTemp { get; set; }
    public string? HeatTreatmentSoak { get; set; }
    public string? Remark { get; set; }

    // 工段执行顺序（属性名 = 稳定 Key，见 SectionKeys）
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

    // 6个库内自定义工段（2026-09-27 提升为一等工段）
    public int? ColdDraw { get; set; }
    public int? EndCutting { get; set; }
    public int? InspectionSpare1 { get; set; }
    public int? InspectionSpare2 { get; set; }
    public int? Chamfering { get; set; }
    // 其它变形（2026-10-14 新增；原「弯管/打波/打翅」已转为生产模式，不再占工段位）
    public int? OtherDeformation { get; set; }

    // 7个检验项执行顺序（与工段共用同一序号空间；第 8 项「表检」由 Inspection 承载）
    public int? PMIInspection { get; set; }
    public int? Endoscopy { get; set; }
    public int? HydrostaticPressure { get; set; }
    public int? UnderwaterPneumatic { get; set; }
    public int? EddyCurrent { get; set; }
    public int? Ultrasonic { get; set; }
    public int? PortColoring { get; set; }

    // 审计字段
    public DateTimeOffset CreatedTime { get; set; }
    public string CreatedBy { get; set; } = null!;
}
