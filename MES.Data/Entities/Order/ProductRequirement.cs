using MES.Core.Enums;

namespace MES.Data.Entities.Order;

/// <summary>
/// 产品要求实体（与订单项次一对一关系）
/// </summary>
public class ProductRequirement : BaseEntity
{
    /// <summary>
    /// 订单项次ID（外键）
    /// </summary>
    public int OrderItemId { get; set; }

    /// <summary>
    /// 订单号（从 OrderItem 冗余，用于数据导入覆盖匹配）
    /// </summary>
    public string? OrderNo { get; set; }

    /// <summary>
    /// 项次号（从 OrderItem 冗余，用于数据导入覆盖匹配）
    /// </summary>
    public int? ItemSequence { get; set; }

    /// <summary>
    /// 技术要求类型
    /// </summary>
    public RequirementType RequirementType { get; set; }

    /// <summary>化学分析(成品)</summary>
    public bool ChemicalComposition { get; set; }

    // ⚠️ 9 个成品检验项未赋值时默认「-」（None），不默认「是」——避免漏赋值时假装已要求成检
    /// <summary>PMI检验（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage PmiInspection { get; set; } = InspectionRequirementStage.None;

    /// <summary>表检（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage SurfaceInspection { get; set; } = InspectionRequirementStage.None;

    /// <summary>内窥（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage Endoscopy { get; set; } = InspectionRequirementStage.None;

    /// <summary>液压检验（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage HydrostaticTest { get; set; } = InspectionRequirementStage.None;

    /// <summary>水下气压（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage UnderwaterPressure { get; set; } = InspectionRequirementStage.None;

    /// <summary>涡流探伤（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage EddyCurrent { get; set; } = InspectionRequirementStage.None;

    /// <summary>超声波检验（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage UltrasonicTest { get; set; } = InspectionRequirementStage.None;

    /// <summary>渗透（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage PortColoring { get; set; } = InspectionRequirementStage.None;

    /// <summary>射线探伤（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage RadiographicTest { get; set; } = InspectionRequirementStage.None;

    // ========== 表检 ==========

    /// <summary>外径下差（默认取订单项次同名字段）</summary>
    public decimal OuterDiameterNegative { get; set; }

    /// <summary>外径上差（默认取订单项次同名字段）</summary>
    public decimal OuterDiameterPositive { get; set; }

    /// <summary>壁厚下差（默认取订单项次同名字段）</summary>
    public decimal WallThicknessNegative { get; set; }

    /// <summary>壁厚上差（默认取订单项次同名字段）</summary>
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

    /// <summary>硬度(洛氏)</summary>
    public bool HardnessRockwell { get; set; }

    /// <summary>硬度(布氏)</summary>
    public bool HardnessBrinell { get; set; }

    /// <summary>硬度(维氏)</summary>
    public bool HardnessVickers { get; set; }

    /// <summary>拉伸(室温)</summary>
    public bool TensileRoomTemp { get; set; }

    /// <summary>拉伸(高温)</summary>
    public bool TensileHighTemp { get; set; }

    /// <summary>焊接接头拉伸</summary>
    public bool WeldJointTensile { get; set; }

    /// <summary>冲击试验</summary>
    public bool ImpactTest { get; set; }

    /// <summary>焊接接头冲击</summary>
    public bool WeldJointImpact { get; set; }

    /// <summary>压扁试验</summary>
    public bool FlatteningTest { get; set; }

    /// <summary>卷边试验</summary>
    public bool FlaringTest { get; set; }

    /// <summary>扩口试验</summary>
    public bool ExpandingTest { get; set; }

    /// <summary>弯曲试验</summary>
    public bool BendTest { get; set; }

    /// <summary>焊接接头弯曲</summary>
    public bool WeldJointBend { get; set; }

    /// <summary>晶粒度</summary>
    public bool GrainSize { get; set; }

    /// <summary>晶间腐蚀</summary>
    public bool IntergranularCorrosion { get; set; }

    /// <summary>点腐蚀</summary>
    public bool PittingCorrosion { get; set; }

    /// <summary>金相检验</summary>
    public bool FerriteContent { get; set; }

    /// <summary>低倍组织</summary>
    public bool Macrostructure { get; set; }

    /// <summary>
    /// 喷印内容
    /// </summary>
    public string? PrintingContent { get; set; }

    /// <summary>
    /// 色标要求
    /// </summary>
    public string? ColorMarkRequirement { get; set; }

    /// <summary>
    /// 其他要求
    /// </summary>
    public string? OtherRequirement { get; set; }

    /// <summary>
    /// 所属订单项次
    /// </summary>
    public OrderItem OrderItem { get; set; } = null!;
}
