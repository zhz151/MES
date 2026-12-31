using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 批量保存生产批次请求（头更新 + 状态 + 生产模式全量替换，单事务）
/// </summary>
public class SaveBatchRequest
{
    // ========== 批次头字段 ==========
    [MaxLength(50)]
    public string? TagNo { get; set; }

    /// <summary>开卡日期（必填不可清空，传 null 保持原值）</summary>
    public DateTime? OpeningDate { get; set; }

    [MaxLength(500)]
    public string? Remark3 { get; set; }

    [MaxLength(500)]
    public string? Remark2 { get; set; }

    public ProductionType? ProductionType { get; set; }

    [MaxLength(500)]
    public string? Remark { get; set; }

    public OrderMatch? ManufacturingItem { get; set; }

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

    public BatchInputType? InputType { get; set; }

    [MaxLength(500)]
    public string? SourceRemark { get; set; }

    [MaxLength(50)]
    public string? SourceProductionNo { get; set; }

    public int? CurrentValidQty { get; set; }

    public int? CurrentValidWeight { get; set; }

    public bool? IsForceCompleted { get; set; }

    public int? ProductionRatio { get; set; }

    // ========== 工单冗余字段（全部可空，有值时更新） ==========

    [MaxLength(50)]
    public string? WorkOrderNo { get; set; }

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

    // ========== 工单技术要求（前端可修改，不传则保留原值） ==========
    // 注：4 个上下差（OuterDiameterNegative/.../WallThicknessPositive）已在上方声明，两份共用同一字段。
    public string? SurfaceQuality { get; set; }
    public string? LengthDeviation { get; set; }
    public string? Straightness { get; set; }
    public string? Ovality { get; set; }
    public string? Roughness { get; set; }
    public string? PipeCap { get; set; }
    public InspectionRequirementStage? PmiInspection { get; set; }
    public InspectionRequirementStage? SurfaceInspection { get; set; }
    public InspectionRequirementStage? Endoscopy { get; set; }
    public InspectionRequirementStage? HydrostaticTest { get; set; }
    public InspectionRequirementStage? UnderwaterPressure { get; set; }
    public InspectionRequirementStage? EddyCurrent { get; set; }
    public InspectionRequirementStage? UltrasonicTest { get; set; }
    public InspectionRequirementStage? PortColoring { get; set; }
    public string? PrintingContent { get; set; }
    public string? ColorMarkRequirement { get; set; }
    public string? OtherRequirement { get; set; }

    // ========== 状态更新 ==========

    /// <summary>更新后的批次状态（null=不更新）</summary>
    public BatchStatus? Status { get; set; }

    // ========== 乐观锁 ==========

    [Required(ErrorMessage = "RowVersion不能为空")]
    public byte[] RowVersion { get; set; } = null!;

    // ========== 生产模式：全量替换 ==========

    /// <summary>替换后的生产模式列表（删除全部旧生产模式后创建）</summary>
    public List<CreateProcessGroupRequest> ProcessGroups { get; set; } = new();

    // ========== 合并投料 ==========

    /// <summary>
    /// 来源批次列表（支持多库存批次合并投料，null=不更新）
    /// </summary>
    public List<SourceBatchItemRequest>? SourceItems { get; set; }

    // ========== 删除生产模式时关联记录清理确认 ==========

    /// <summary>
    /// 是否已确认清理待删除生产模式的关联记录（前端二次确认后传 true）；
    /// false 时若存在关联记录将不落库，返回 RequiresCleanupConfirm + CleanupImpact 供前端提示。
    /// </summary>
    public bool ForceDeleteRelated { get; set; }

    /// <summary>首次保存返回的清理确认令牌，用于校验确认期间关联记录是否发生变化</summary>
    public string? CleanupToken { get; set; }

}
