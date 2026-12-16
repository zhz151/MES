using System.ComponentModel.DataAnnotations;

namespace MES.Core.DTOs.Quality;

/// <summary>
/// 无损检验报告参数默认值配置 DTO（按检验项目：EddyCurrent 涡流 / Ultrasonic 超声波）。
/// 新建无损检验报告页选中检验项目时自动带出；不适用项存 NULL。
/// </summary>
public class NdtInspectionParamConfigDto
{
    public int Id { get; set; }

    /// <summary>检验项目（EddyCurrent / Ultrasonic）</summary>
    [Required(ErrorMessage = "检验项目不能为空")]
    [MaxLength(50)]
    public string InspectionType { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? InstrumentModel { get; set; }

    [MaxLength(50)]
    public string? NdtMethod { get; set; }

    [MaxLength(100)]
    public string? StandardSampleDefect { get; set; }

    /// <summary>探头类型（超声波专用；涡流置空）</summary>
    [MaxLength(50)]
    public string? ProbeType { get; set; }

    /// <summary>耦合剂（超声波专用；涡流置空）</summary>
    [MaxLength(50)]
    public string? Couplant { get; set; }

    [MaxLength(50)]
    public string? CalibrationFrequency { get; set; }

    [MaxLength(50)]
    public string? DetectionFrequency { get; set; }

    /// <summary>检测灵敏度（涡流专用；超声波置空）</summary>
    [MaxLength(50)]
    public string? DetectionSensitivity { get; set; }

    /// <summary>检测相位（涡流专用；超声波置空）</summary>
    [MaxLength(50)]
    public string? DetectionPhase { get; set; }

    [MaxLength(50)]
    public string? DetectionSpeed { get; set; }

    public DateTimeOffset? UpdatedTime { get; set; }
}
