using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 生产批次详情DTO
/// </summary>
public class ProductionBatchDetailDto
{
    // ========== 批次自身 ==========
    public int Id { get; set; }
    public string ProductionBatchNo { get; set; } = null!;
    public BatchStatus Status { get; set; }
    public string? TagNo { get; set; }
    /// <summary>开卡日期</summary>
    public DateTime? OpeningDate { get; set; }
    public ProductionType? ProductionType { get; set; }
    /// <summary>制造物品（批次列为空/非法值时为 null，显示层不得用 default 伪造）</summary>
    public OrderMatch? ManufacturingItem { get; set; }
    public int ProductionRatio { get; set; }
    public bool IsForceCompleted { get; set; }
    public string? Remark3 { get; set; }
    public string? Remark2 { get; set; }
    public DateTime? CurrentExecDate { get; set; }
    public string? CurrentGroupName { get; set; }
    public string? CurrentSectionName { get; set; }
    public string? CurrentEquipmentName { get; set; }
    public string? CurrentOutsource { get; set; }
    public string? CurrentSpec { get; set; }
    public string? NextSectionName { get; set; }
    public string? CorrespondingSpec { get; set; }
    public string? NextProcess { get; set; }
    public bool? CurrentSectionCompleted { get; set; }
    public int RemainingWorkDays { get; set; }
    public int TotalWorkDays { get; set; }
    public string? Remark { get; set; }

    // ========== 工单冗余 ==========
    public string WorkOrderNo { get; set; } = null!;
    /// <summary>加工单号（对外加工批次专用，与工单号并列；由投料自动带出）</summary>
    public string? ProcessingOrderNo { get; set; }
    public string SalesOrderNo { get; set; } = null!;
    public DateTime SignDate { get; set; }
    public string Salesman { get; set; } = null!;
    public string? CustomerShortName { get; set; }
    public DateTime DeliveryDate { get; set; }
    public bool DelayPenalty { get; set; }
    public string MaterialName { get; set; } = null!;
    /// <summary>结算方式（非工单批次为空：批次列为空/非法值时为 null）</summary>
    public SettlementMethod? SettlementMethod { get; set; }
    public string StandardCode { get; set; } = null!;
    /// <summary>交货状态（批次列为空/非法值时为 null，显示层不得用 default 伪造）</summary>
    public DeliveryState? DeliveryState { get; set; }
    public string? DeliveryStateAppendix { get; set; }
    public DeliveryState? ManufacturingStatus { get; set; }
    public string? ManufacturingStatusDisplay => ManufacturingStatus.HasValue ? EnumHelper.GetDisplayName(ManufacturingStatus.Value) : null;
    /// <summary>制态附录（制造状态的补充说明，字典 DeliveryStateAppendixKey，存中文原文）</summary>
    public string? ManufacturingStatusAppendix { get; set; }
    /// <summary>标准牌号（创建时从工单快照；非工单/为空时 null）</summary>
    public string? StandardGrade { get; set; }
    public string PlantGrade { get; set; } = null!;
    public string Specification { get; set; } = null!;
    public decimal OuterDiameterNegative { get; set; }
    public decimal OuterDiameterPositive { get; set; }
    public decimal WallThicknessNegative { get; set; }
    public decimal WallThicknessPositive { get; set; }
    /// <summary>长度状态（批次列为空/非法值时为 null，显示层不得用 default 伪造）</summary>
    public LengthStatus? LengthStatus { get; set; }
    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }
    public int TotalQuantity { get; set; }
    public decimal TotalMeters { get; set; }
    public decimal TotalWeight { get; set; }

    /// <summary>
    /// 产品单支量(kg/支) = 总重量/总支数，仅"定尺"批次有效，非定尺为空；保留1位小数
    /// </summary>
    public decimal? ProductUnitWeight { get; set; }

    public int TotalItemCount { get; set; }
    public string? ItemDetails { get; set; }
    public string TechnicalRequirements { get; set; } = null!;

    // ========== 技术要求快照（工单技术要求卡） ==========
    // 注：4 个上下差已在上方「工单冗余」段声明。

    // ---- 表检：6 个文本项 ----
    public string? SurfaceQuality { get; set; }
    public string? LengthDeviation { get; set; }
    public string? Straightness { get; set; }
    public string? Ovality { get; set; }
    public string? Roughness { get; set; }
    public string? PipeCap { get; set; }

    // ---- 成品检验：8 个检验项（检验阶段：是 / -）----
    public InspectionRequirementStage PmiInspection { get; set; }
    public InspectionRequirementStage SurfaceInspection { get; set; }
    public InspectionRequirementStage Endoscopy { get; set; }
    public InspectionRequirementStage HydrostaticTest { get; set; }
    public InspectionRequirementStage UnderwaterPressure { get; set; }
    public InspectionRequirementStage EddyCurrent { get; set; }
    public InspectionRequirementStage UltrasonicTest { get; set; }
    public InspectionRequirementStage PortColoring { get; set; }

    // ---- 技术要求：3 个文本项 ----
    public string? PrintingContent { get; set; }
    public string? ColorMarkRequirement { get; set; }
    public string? OtherRequirement { get; set; }

    // ========== 投料信息 ==========
    public string? SourceInventoryBatchNo { get; set; }
    public MaterialForm? SourceMaterialType { get; set; }
    public string? SourceName { get; set; }
    public string? SourceHeatNo { get; set; }
    public string? SourcePlantGrade { get; set; }
    public string? SourceSpecification { get; set; }
    public LengthStatus? SourceLengthStatus { get; set; }
    public decimal? SourceUnitWeight { get; set; }
    public int? InputQuantity { get; set; }
    public decimal? InputWeight { get; set; }
    public BatchInputType? InputType { get; set; }
    public string? SourceRemark { get; set; }
    public string? SourceProductionNo { get; set; }
    public int? CurrentValidQty { get; set; }
    public int? CurrentValidWeight { get; set; }
    public int? TheoreticalOutputQty { get; set; }
    public int? TheoreticalOutputWeight { get; set; }
    public decimal? TheoreticalUnitWeight { get; set; }

    /// <summary>实时理论成品支（三类来源按全局工序序取最新；不可用时回落投料理论成品支）</summary>
    public int? RealtimeTheoreticalOutputQty { get; set; }

    /// <summary>实时理论成品重(kg) = 实时支数 ÷ 投料理论成品支 × 投料理论成品重</summary>
    public int? RealtimeTheoreticalOutputWeight { get; set; }

    /// <summary>实时理论次成支（累计）：检验记录「严重次品支数」按倍数法推算后跨组累加</summary>
    public int? RealtimeTheoreticalDefectQty { get; set; }

    /// <summary>实时理论次成重(kg) = 实时理论次成支 ÷ 投料理论成品支 × 投料理论成品重</summary>
    public int? RealtimeTheoreticalDefectWeight { get; set; }

    /// <summary>数量均衡：（实时理论次成支 + 实时理论成品支）÷ 投料理论成品支 落在阈值区间内=正常，否则疑问；null=略</summary>
    public BatchQuantityBalanceStatus? QuantityBalance { get; set; }

    // ========== 定尺跟踪 ==========

    /// <summary>定尺需求：批次中任一生产模式是否含「定尺」工段</summary>
    public bool CutRequirement { get; set; }
    public string CutRequirementDisplay => CutRequirement ? "是" : "否";

    /// <summary>定尺执行：需求=否→略；「最后一个含定尺工段的生产模式」内已有定尺生产记录→是；否则→否</summary>
    public bool? CutExecution { get; set; }

    /// <summary>过程检次成支：定尺工位（含）之前的全部过程检验项按倍数法 ×Σ严重次品支累加；只要有定尺工段即有值，无定尺工段→null（略）</summary>
    public int? ProcessInspectionDefectQty { get; set; }

    /// <summary>定尺支数：「最后一个含定尺工段的生产模式」的定尺生产记录，按明细行 PostCutQuantity 汇总（排除 IsPreCut=true 预成切行）；无记录→略</summary>
    public int? CutQuantity { get; set; }

    /// <summary>
    /// 余料未切量（纯展示）：最后一个含定尺工段的生产模式的定尺记录中，各记录非空文本去重后以「；」拼接。
    /// ⚠️ 不参与任何判定。
    /// </summary>
    public string? UncutRemainderRemark { get; set; }

    /// <summary>定尺存疑：略/正常/疑问-数量/疑问-缺少</summary>
    public CutDoubtType? CutDoubt { get; set; }

    // ========== 审计字段 ==========
    public DateTimeOffset CreatedTime { get; set; }
    public string CreatedBy { get; set; } = null!;
    public DateTimeOffset UpdatedTime { get; set; }
    public string UpdatedBy { get; set; } = null!;

    // ========== 乐观锁 ==========
    public byte[] RowVersion { get; set; } = null!;

    // ========== 生产模式列表 ==========
    public List<ProcessGroupDto> ProcessGroups { get; set; } = new();

    // ========== 合并投料来源 ==========

    /// <summary>
    /// 来源库存批次列表
    /// </summary>
    public List<SourceBatchItemDto> SourceItems { get; set; } = new();
}
