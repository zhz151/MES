using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 创建生产批次请求
/// </summary>
public class CreateProductionBatchRequest
{
    /// <summary>
    /// 手工生产批号（仅当生产批号规则设为「编辑」时允许；留空=按规则自动生成）
    /// </summary>
    [MaxLength(50)]
    public string? ProductionBatchNo { get; set; }

    [MaxLength(50)]
    public string? WorkOrderNo { get; set; }

    [MaxLength(50)]
    public string? TagNo { get; set; }

    /// <summary>开卡日期（必填不可清空，未传时由服务端默认系统当天）</summary>
    public DateTime? OpeningDate { get; set; }

    public ProductionType? ProductionType { get; set; }

    public OrderMatch? ManufacturingItem { get; set; }

    public int ProductionRatio { get; set; }

    [MaxLength(500)]
    public string? Remark3 { get; set; }

    [MaxLength(500)]
    public string? Remark2 { get; set; }

    [MaxLength(500)]
    public string? Remark { get; set; }

    // 仓库来源
    [MaxLength(50)]
    public string? SourceInventoryBatchNo { get; set; }

    public MaterialForm? SourceMaterialType { get; set; }

    [MaxLength(200)]
    public string? SourceName { get; set; }

    [MaxLength(50)]
    public string? SourceHeatNo { get; set; }

    [MaxLength(50)]
    public string? SourcePlantGrade { get; set; }

    [MaxLength(100)]
    public string? SourceSpecification { get; set; }

    public MES.Core.Enums.LengthStatus? SourceLengthStatus { get; set; }

    public decimal? SourceUnitWeight { get; set; }

    public int? InputQuantity { get; set; }

    public decimal? InputWeight { get; set; }

    public BatchInputType InputType { get; set; } = BatchInputType.SplitFromNumber;

    [MaxLength(500)]
    public string? SourceRemark { get; set; }

    [MaxLength(50)]
    public string? SourceProductionNo { get; set; }

    public int? CurrentValidQty { get; set; }

    public int? CurrentValidWeight { get; set; }

    // ========== 工单字段（前端可修改，不传则从工单自动复制） ==========

    [MaxLength(50)]
    public string? SalesOrderNo { get; set; }

    public DateTime? SignDate { get; set; }

    [MaxLength(50)]
    public string? Salesman { get; set; }

    [MaxLength(200)]
    public string? CustomerShortName { get; set; }

    public DateTime? DeliveryDate { get; set; }

    public bool? DelayPenalty { get; set; }

    public PipeManufacturingType? MaterialName { get; set; }

    public SettlementMethod? SettlementMethod { get; set; }

    [MaxLength(50)]
    public string? StandardCode { get; set; }

    public DeliveryState? DeliveryState { get; set; }

    /// <summary>
    /// 交态附录（前端可修改，不传则从工单自动复制）
    /// </summary>
    [MaxLength(200)]
    public string? DeliveryStateAppendix { get; set; }

    public DeliveryState? ManufacturingStatus { get; set; }

    /// <summary>
    /// 制态附录（制造状态的补充说明，字典 DeliveryStateAppendixKey，存中文原文）
    /// </summary>
    [MaxLength(200)]
    public string? ManufacturingStatusAppendix { get; set; }

    [MaxLength(50)]
    public string? StandardGrade { get; set; }

    [MaxLength(50)]
    public string? PlantGrade { get; set; }

    [MaxLength(100)]
    public string? Specification { get; set; }

    public decimal? OuterDiameterNegative { get; set; }
    public decimal? OuterDiameterPositive { get; set; }
    public decimal? WallThicknessNegative { get; set; }
    public decimal? WallThicknessPositive { get; set; }

    public LengthStatus? LengthStatus { get; set; }

    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }
    public int? TotalQuantity { get; set; }
    public decimal? TotalMeters { get; set; }
    public decimal? TotalWeight { get; set; }
    public int? TotalItemCount { get; set; }

    public string? ItemDetails { get; set; }

    public RequirementType? TechnicalRequirements { get; set; }

    // ========== 工单技术要求（前端可修改，不传则从订单技术要求自动复制） ==========
    // 注：4 个上下差（OuterDiameterNegative/OuterDiameterPositive/WallThicknessNegative/WallThicknessPositive）
    //     已在上方「表检」段声明，两份共用同一字段。

    // ---- 表检：6 个文本项 ----

    public string? SurfaceQuality { get; set; }

    public string? LengthDeviation { get; set; }

    public string? Straightness { get; set; }

    public string? Ovality { get; set; }

    public string? Roughness { get; set; }

    public string? PipeCap { get; set; }

    // ---- 成品检验：8 个检验项（检验阶段：是 / -）----

    public InspectionRequirementStage? PmiInspection { get; set; }

    public InspectionRequirementStage? SurfaceInspection { get; set; }

    public InspectionRequirementStage? Endoscopy { get; set; }

    public InspectionRequirementStage? HydrostaticTest { get; set; }

    public InspectionRequirementStage? UnderwaterPressure { get; set; }

    public InspectionRequirementStage? EddyCurrent { get; set; }

    public InspectionRequirementStage? UltrasonicTest { get; set; }

    public InspectionRequirementStage? PortColoring { get; set; }

    // ---- 技术要求：3 个文本项 ----

    public string? PrintingContent { get; set; }

    public string? ColorMarkRequirement { get; set; }

    public string? OtherRequirement { get; set; }

    // 生产模式列表（可选，创建时可不带生产模式，后续添加生产模式）
    public List<CreateProcessGroupRequest>? ProcessGroups { get; set; }

    // ========== 合并投料 ==========

    /// <summary>
    /// 来源批次列表（支持多库存批次合并投料）
    /// </summary>
    public List<SourceBatchItemRequest>? SourceItems { get; set; }

}
