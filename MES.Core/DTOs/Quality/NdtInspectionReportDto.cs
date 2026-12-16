using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Core.DTOs.Quality;

/// <summary>
/// 无损检验报告 DTO（涡流/超声波）。
/// 与「检验记录」两笔账：检验记录记流水，本表记 14 项技术参数；按生产批号 + 检验类型 + 检验日期松关联。
/// 2026-12-16 起全部字段均为实体存储列（支持手工修正），炉号/工单号/工厂牌号/标准牌号/产品标准不再只读派生；
/// 新建时留空由服务层按生产批号默认带出。
/// </summary>
public class NdtInspectionReportDto
{
    public int Id { get; set; }

    public string ProductionBatchNo { get; set; } = null!;

    public DateTime InspectionDate { get; set; }

    public string Inspector { get; set; } = null!;

    /// <summary>检验项目（原「检验类型」，<see cref="MES.Core.Constants.SectionKeys"/> 内检验工段 Key，仅 EddyCurrent / Ultrasonic）</summary>
    public string InspectionType { get; set; } = null!;

    // ===== 检验记录同口径字段（全部存储列） =====
    public string? FurnaceNo { get; set; }
    public string? WorkOrderNo { get; set; }
    public string? PlantGrade { get; set; }
    /// <summary>标准牌号</summary>
    public string? StandardGrade { get; set; }
    /// <summary>产品标准</summary>
    public string? ProductStandard { get; set; }
    public string? ManufacturingSpec { get; set; }
    /// <summary>产类（英文 Key，见 <see cref="MES.Core.Constants.ProductStatuses"/>）</summary>
    public string? ProductStatus { get; set; }
    public bool IsFixedLength { get; set; }
    public string? FixedLength { get; set; }
    public int? Quantity { get; set; }
    public int? QualifiedQuantity { get; set; }
    public int? DefectTotalQuantity { get; set; }
    public string? DefectDescription { get; set; }

    // ===== 技术参数 =====
    public string? QualificationLevel { get; set; }
    public string? InspectionStandard { get; set; }
    public string? InspectionGrade { get; set; }
    public string? InstrumentModel { get; set; }
    public string? NdtMethod { get; set; }
    public string? StandardSampleSize { get; set; }
    public string? StandardSampleDefect { get; set; }
    public string? ProbeType { get; set; }
    public string? Couplant { get; set; }
    public string? CalibrationFrequency { get; set; }
    public string? DetectionFrequency { get; set; }
    public string? DetectionSensitivity { get; set; }
    public string? DetectionPhase { get; set; }
    public string? DetectionSpeed { get; set; }

    public DateTimeOffset CreatedTime { get; set; }

    public DateTimeOffset UpdatedTime { get; set; }
}

/// <summary>
/// 创建无损检验报告请求
/// </summary>
public class CreateNdtInspectionReportRequest
{
    [Required(ErrorMessage = "生产批号不能为空")]
    [MaxLength(50)]
    public string ProductionBatchNo { get; set; } = string.Empty;

    [Required(ErrorMessage = "检验日期不能为空")]
    public DateTime InspectionDate { get; set; }

    [Required(ErrorMessage = "检验员不能为空")]
    [MaxLength(50)]
    public string Inspector { get; set; } = string.Empty;

    [Required(ErrorMessage = "检验项目不能为空")]
    [MaxLength(50)]
    public string InspectionType { get; set; } = string.Empty;

    [MaxLength(50)]
    public string? FurnaceNo { get; set; }

    [MaxLength(50)]
    public string? WorkOrderNo { get; set; }

    [MaxLength(50)]
    public string? PlantGrade { get; set; }

    [MaxLength(50)]
    public string? StandardGrade { get; set; }

    [MaxLength(100)]
    public string? ProductStandard { get; set; }

    [MaxLength(100)]
    public string? ManufacturingSpec { get; set; }

    [MaxLength(20)]
    public string? ProductStatus { get; set; }

    public bool IsFixedLength { get; set; }

    [MaxLength(50)]
    public string? FixedLength { get; set; }

    public int? Quantity { get; set; }

    public int? QualifiedQuantity { get; set; }

    public int? DefectTotalQuantity { get; set; }

    [MaxLength(500)]
    public string? DefectDescription { get; set; }

    [MaxLength(100)]
    public string? QualificationLevel { get; set; }

    [MaxLength(100)]
    public string? InspectionStandard { get; set; }

    [MaxLength(50)]
    public string? InspectionGrade { get; set; }

    [MaxLength(100)]
    public string? InstrumentModel { get; set; }

    [MaxLength(50)]
    public string? NdtMethod { get; set; }

    [MaxLength(100)]
    public string? StandardSampleSize { get; set; }

    [MaxLength(100)]
    public string? StandardSampleDefect { get; set; }

    [MaxLength(50)]
    public string? ProbeType { get; set; }

    [MaxLength(50)]
    public string? Couplant { get; set; }

    [MaxLength(50)]
    public string? CalibrationFrequency { get; set; }

    [MaxLength(50)]
    public string? DetectionFrequency { get; set; }

    [MaxLength(50)]
    public string? DetectionSensitivity { get; set; }

    [MaxLength(50)]
    public string? DetectionPhase { get; set; }

    [MaxLength(50)]
    public string? DetectionSpeed { get; set; }
}

/// <summary>
/// 更新无损检验报告请求
/// </summary>
public class UpdateNdtInspectionReportRequest
{
    [Required(ErrorMessage = "检验日期不能为空")]
    public DateTime InspectionDate { get; set; }

    [MaxLength(50)]
    public string? ProductionBatchNo { get; set; }

    [MaxLength(50)]
    public string? Inspector { get; set; }

    [MaxLength(50)]
    public string? InspectionType { get; set; }

    [MaxLength(50)]
    public string? FurnaceNo { get; set; }

    [MaxLength(50)]
    public string? WorkOrderNo { get; set; }

    [MaxLength(50)]
    public string? PlantGrade { get; set; }

    [MaxLength(50)]
    public string? StandardGrade { get; set; }

    [MaxLength(100)]
    public string? ProductStandard { get; set; }

    [MaxLength(100)]
    public string? ManufacturingSpec { get; set; }

    [MaxLength(20)]
    public string? ProductStatus { get; set; }

    /// <summary>null = 保持不变</summary>
    public bool? IsFixedLength { get; set; }

    [MaxLength(50)]
    public string? FixedLength { get; set; }

    public int? Quantity { get; set; }

    public int? QualifiedQuantity { get; set; }

    public int? DefectTotalQuantity { get; set; }

    [MaxLength(500)]
    public string? DefectDescription { get; set; }

    [MaxLength(100)]
    public string? QualificationLevel { get; set; }

    [MaxLength(100)]
    public string? InspectionStandard { get; set; }

    [MaxLength(50)]
    public string? InspectionGrade { get; set; }

    [MaxLength(100)]
    public string? InstrumentModel { get; set; }

    [MaxLength(50)]
    public string? NdtMethod { get; set; }

    [MaxLength(100)]
    public string? StandardSampleSize { get; set; }

    [MaxLength(100)]
    public string? StandardSampleDefect { get; set; }

    [MaxLength(50)]
    public string? ProbeType { get; set; }

    [MaxLength(50)]
    public string? Couplant { get; set; }

    [MaxLength(50)]
    public string? CalibrationFrequency { get; set; }

    [MaxLength(50)]
    public string? DetectionFrequency { get; set; }

    [MaxLength(50)]
    public string? DetectionSensitivity { get; set; }

    [MaxLength(50)]
    public string? DetectionPhase { get; set; }

    [MaxLength(50)]
    public string? DetectionSpeed { get; set; }
}
