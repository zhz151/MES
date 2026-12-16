namespace MES.Data.Entities.Quality;

/// <summary>
/// 无损检验报告参数默认值配置（按检验项目一行：EddyCurrent=涡流 / Ultrasonic=超声波）。
/// 新建无损检验报告页选中检验项目时，按此表带出该行的参数默认值（仍可单条手工改，不影响已保存报告）。
/// 不适用项按类型存 NULL：涡流不适用「探头类型/耦合剂」，超声波不适用「检测灵敏度/检测相位」。
/// 标样尺寸两组均为空、可手填，不纳入本表。
/// </summary>
public class NdtInspectionParamConfig : BaseEntity
{
    /// <summary>检验项目（检验工段 Key：EddyCurrent / Ultrasonic）</summary>
    public string InspectionType { get; set; } = string.Empty;

    /// <summary>检验仪器型号</summary>
    public string? InstrumentModel { get; set; }

    /// <summary>检验方式</summary>
    public string? NdtMethod { get; set; }

    /// <summary>标样人工缺陷</summary>
    public string? StandardSampleDefect { get; set; }

    /// <summary>探头类型（超声波专用；涡流为空）</summary>
    public string? ProbeType { get; set; }

    /// <summary>耦合剂（超声波专用；涡流为空）</summary>
    public string? Couplant { get; set; }

    /// <summary>检测设备校准频率</summary>
    public string? CalibrationFrequency { get; set; }

    /// <summary>检测频率</summary>
    public string? DetectionFrequency { get; set; }

    /// <summary>检测灵敏度（涡流专用；超声波为空）</summary>
    public string? DetectionSensitivity { get; set; }

    /// <summary>检测相位（涡流专用；超声波为空）</summary>
    public string? DetectionPhase { get; set; }

    /// <summary>检测速度</summary>
    public string? DetectionSpeed { get; set; }
}
