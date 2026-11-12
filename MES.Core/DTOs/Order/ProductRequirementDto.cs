// 文件路径: MES.Core/DTOs/ProductRequirementDto.cs
using MES.Core.Enums;

namespace MES.Core.DTOs.Order;

/// <summary>
/// 产品要求 DTO
/// </summary>
public class ProductRequirementDto
{
    public int Id { get; set; }
    public int OrderItemId { get; set; }
    public RequirementType RequirementType { get; set; }
    public bool ChemicalComposition { get; set; }
    public InspectionRequirementStage PmiInspection { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage SurfaceInspection { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage Endoscopy { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage HydrostaticTest { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage UnderwaterPressure { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage EddyCurrent { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage UltrasonicTest { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage PortColoring { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage RadiographicTest { get; set; } = InspectionRequirementStage.None;

    // ===== 表检 =====
    /// <summary>外径下差</summary>
    public decimal OuterDiameterNegative { get; set; }
    /// <summary>外径上差</summary>
    public decimal OuterDiameterPositive { get; set; }
    /// <summary>壁厚下差</summary>
    public decimal WallThicknessNegative { get; set; }
    /// <summary>壁厚上差</summary>
    public decimal WallThicknessPositive { get; set; }
    /// <summary>表面质量</summary>
    public string? SurfaceQuality { get; set; }
    /// <summary>长度偏差</summary>
    public string? LengthDeviation { get; set; }
    /// <summary>直线度</summary>
    public string? Straightness { get; set; }
    /// <summary>椭圆度</summary>
    public string? Ovality { get; set; }
    /// <summary>粗糙度</summary>
    public string? Roughness { get; set; }
    /// <summary>管帽</summary>
    public string? PipeCap { get; set; }

    public bool HardnessRockwell { get; set; }
    public bool HardnessBrinell { get; set; }
    public bool HardnessVickers { get; set; }
    public bool TensileRoomTemp { get; set; }
    public bool TensileHighTemp { get; set; }
    public bool WeldJointTensile { get; set; }
    public bool ImpactTest { get; set; }
    public bool WeldJointImpact { get; set; }
    public bool FlatteningTest { get; set; }
    public bool FlaringTest { get; set; }
    public bool ExpandingTest { get; set; }
    public bool BendTest { get; set; }
    public bool WeldJointBend { get; set; }
    public bool GrainSize { get; set; }
    public bool IntergranularCorrosion { get; set; }
    public bool PittingCorrosion { get; set; }
    public bool FerriteContent { get; set; }
    public bool Macrostructure { get; set; }

    /// <summary>喷印内容</summary>
    public string? PrintingContent { get; set; }

    /// <summary>色标要求</summary>
    public string? ColorMarkRequirement { get; set; }

    public string? OtherRequirement { get; set; }

    /// <summary>
    /// 项次号（用于前端展示）
    /// </summary>
    public int Sequence { get; set; }

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTimeOffset CreatedTime { get; set; }

    /// <summary>
    /// 更新时间
    /// </summary>
    public DateTimeOffset UpdatedTime { get; set; }

    /// <summary>
    /// 创建人
    /// </summary>
    public string CreatedBy { get; set; } = "";

    /// <summary>
    /// 更新人
    /// </summary>
    public string UpdatedBy { get; set; } = "";
}

/// <summary>
/// 创建/更新产品要求请求
/// </summary>
public class CreateProductRequirementRequest
{
    public RequirementType RequirementType { get; set; } = RequirementType.Normal;
    public bool ChemicalComposition { get; set; }
    public InspectionRequirementStage PmiInspection { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage SurfaceInspection { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage Endoscopy { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage HydrostaticTest { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage UnderwaterPressure { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage EddyCurrent { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage UltrasonicTest { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage PortColoring { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage RadiographicTest { get; set; } = InspectionRequirementStage.None;

    // ===== 表检 =====
    /// <summary>外径下差</summary>
    public decimal OuterDiameterNegative { get; set; }
    /// <summary>外径上差</summary>
    public decimal OuterDiameterPositive { get; set; }
    /// <summary>壁厚下差</summary>
    public decimal WallThicknessNegative { get; set; }
    /// <summary>壁厚上差</summary>
    public decimal WallThicknessPositive { get; set; }
    /// <summary>表面质量</summary>
    public string? SurfaceQuality { get; set; }
    /// <summary>长度偏差</summary>
    public string? LengthDeviation { get; set; }
    /// <summary>直线度</summary>
    public string? Straightness { get; set; }
    /// <summary>椭圆度</summary>
    public string? Ovality { get; set; }
    /// <summary>粗糙度</summary>
    public string? Roughness { get; set; }
    /// <summary>管帽</summary>
    public string? PipeCap { get; set; }

    public bool HardnessRockwell { get; set; }
    public bool HardnessBrinell { get; set; }
    public bool HardnessVickers { get; set; }
    public bool TensileRoomTemp { get; set; }
    public bool TensileHighTemp { get; set; }
    public bool WeldJointTensile { get; set; }
    public bool ImpactTest { get; set; }
    public bool WeldJointImpact { get; set; }
    public bool FlatteningTest { get; set; }
    public bool FlaringTest { get; set; }
    public bool ExpandingTest { get; set; }
    public bool BendTest { get; set; }
    public bool WeldJointBend { get; set; }
    public bool GrainSize { get; set; }
    public bool IntergranularCorrosion { get; set; }
    public bool PittingCorrosion { get; set; }
    public bool FerriteContent { get; set; }
    public bool Macrostructure { get; set; }

    /// <summary>喷印内容</summary>
    public string? PrintingContent { get; set; }

    /// <summary>色标要求</summary>
    public string? ColorMarkRequirement { get; set; }

    public string? OtherRequirement { get; set; }

    /// <summary>
    /// 交货状态（同步保存到订单项次 OrderItem.DeliveryState）
    /// </summary>
    public DeliveryState DeliveryState { get; set; }
}

/// <summary>
/// 新建技术要求默认值（按标准号从工厂检验项要求带出，必检→「是」，按需→「-」）
/// ⚠️ 标准号为空、或在工厂检验项要求里查不到时，9 个成品检验项保持「-」（None）——不默认「是」
/// ⚠️ 「表检 / 涡流 / 技术要求」三组文本项不在本 DTO 内：其默认值由前端硬编码兜底
/// ⚠️ 4 个上下差亦不在本 DTO 内：其默认值取订单项次同名字段，由前端按项次直接带出
/// </summary>
public class ProductRequirementDefaultsDto
{
    public bool ChemicalComposition { get; set; }
    public InspectionRequirementStage PmiInspection { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage SurfaceInspection { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage Endoscopy { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage HydrostaticTest { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage UnderwaterPressure { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage EddyCurrent { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage UltrasonicTest { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage PortColoring { get; set; } = InspectionRequirementStage.None;
    public InspectionRequirementStage RadiographicTest { get; set; } = InspectionRequirementStage.None;

    public bool HardnessRockwell { get; set; }
    public bool HardnessBrinell { get; set; }
    public bool HardnessVickers { get; set; }
    public bool TensileRoomTemp { get; set; }
    public bool TensileHighTemp { get; set; }
    public bool WeldJointTensile { get; set; }
    public bool ImpactTest { get; set; }
    public bool WeldJointImpact { get; set; }
    public bool FlatteningTest { get; set; }
    public bool FlaringTest { get; set; }
    public bool ExpandingTest { get; set; }
    public bool BendTest { get; set; }
    public bool WeldJointBend { get; set; }
    public bool GrainSize { get; set; }
    public bool IntergranularCorrosion { get; set; }
    public bool PittingCorrosion { get; set; }
    public bool FerriteContent { get; set; }
    public bool Macrostructure { get; set; }
}
