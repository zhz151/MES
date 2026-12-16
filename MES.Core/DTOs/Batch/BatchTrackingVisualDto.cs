using MES.Core.Enums;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 批次跟踪可视化DTO — 前端进度图展示用
/// </summary>
public class BatchTrackingVisualDto
{
    public int BatchId { get; set; }
    public string ProductionBatchNo { get; set; } = null!;

    // ===== 整体进度 =====
    public int TotalSectionCount { get; set; }
    public int CompletedSectionCount { get; set; }
    public double ProgressPercent => TotalSectionCount > 0
        ? Math.Round((double)CompletedSectionCount / TotalSectionCount * 100, 1)
        : 0;

    // ===== 当前执行摘要 =====
    public string? CurrentGroupName { get; set; }
    public string? CurrentSectionName { get; set; }
    public string? CurrentEquipmentName { get; set; }
    public string? CurrentOutsource { get; set; }
    public string? CurrentSpec { get; set; }
    public string? NextSectionName { get; set; }
    public string? NextProcess { get; set; }

    /// <summary>
    /// 当前工段是否完工（与 ProductionBatch.CurrentSectionCompleted 同语义）：
    /// true=完工 / false=生产中 / null=无当前工段或已入库（不适用）
    /// </summary>
    public bool? CurrentSectionCompleted { get; set; }

    /// <summary>当前工段仓库入库明细（仅入库工段有值）</summary>
    public List<WarehouseDetailDto>? CurrentWarehouseDetails { get; set; }

    // ===== 批次基础信息（进度卡查询辅助用，2026-12-16 新增） =====
    public string? TagNo { get; set; }
    public ProductionType? ProductionType { get; set; }
    public OrderMatch? ManufacturingItem { get; set; }
    public DeliveryState? ManufacturingStatus { get; set; }
    public string? ManufacturingStatusAppendix { get; set; }
    public int ProductionRatio { get; set; }

    // ===== 投料基础信息（进度卡查询辅助用，2026-12-16 新增） =====
    public BatchInputType? InputType { get; set; }
    public MaterialForm? SourceMaterialType { get; set; }
    public string? SourceName { get; set; }
    public string? SourceHeatNo { get; set; }
    public string? SourcePlantGrade { get; set; }
    public string? SourceSpecification { get; set; }
    public LengthStatus? SourceLengthStatus { get; set; }
    /// <summary>领料支数（批次 InputQuantity，区别于下文 InputQuantity=现有效原料支数）</summary>
    public int? SourceInputQuantity { get; set; }
    /// <summary>领料重量(kg)（批次 InputWeight）</summary>
    public decimal? SourceInputWeight { get; set; }

    // ===== 工单基础信息（进度卡查询辅助用，2026-12-16 新增） =====
    public string? WorkOrderNo { get; set; }
    public DeliveryState? DeliveryState { get; set; }
    public string? DeliveryStateAppendix { get; set; }
    public string? PlantGrade { get; set; }
    public string? Specification { get; set; }
    public decimal OuterDiameterNegative { get; set; }
    public decimal OuterDiameterPositive { get; set; }
    public decimal WallThicknessNegative { get; set; }
    public decimal WallThicknessPositive { get; set; }
    public LengthStatus? LengthStatus { get; set; }
    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }

    // ===== 投料与目标统计 =====

    /// <summary>原料投料支数 = 批次现有效原料支数（CurrentValidQty）</summary>
    public int? InputQuantity { get; set; }
    /// <summary>原料投料重量(kg) = 批次现有效原料重量（CurrentValidWeight）</summary>
    public int? InputWeight { get; set; }
    /// <summary>成品目标支数 = 原料投料支数 × 制成倍数</summary>
    public int? TargetQuantity { get; set; }
    /// <summary>成品目标重量(kg) = 按各生产模式折扣系数递减后的最终重量</summary>
    public int? TargetWeight { get; set; }

    /// <summary>实时成品支数 = 批次 RealtimeTheoreticalOutputQty（与批次列表「实时成品支」同源）</summary>
    public int? RealtimeOutputQuantity { get; set; }
    /// <summary>实时成品重量(kg) = 批次 RealtimeTheoreticalOutputWeight（与批次列表「实时成品重」同源）</summary>
    public int? RealtimeOutputWeight { get; set; }

    // ===== 生产模式列表（含工段级数据） =====
    public List<ProcessGroupVisualDto> ProcessGroups { get; set; } = new();

    // ===== 炉号化学成分与批次理化检测（2026-12-16 新增，进度卡最下方展示） =====
    /// <summary>第1行：质量-炉号登记（按批次投料炉号取最新一条；无关联炉号时为 null，有关联炉号但未登记时仅含 HeatNo）</summary>
    public HeatChemicalRowDto? HeatRegistration { get; set; }
    /// <summary>第2行：质量-化学检验（按批次投料炉号取最新一条；无关联炉号或无记录时为 null）</summary>
    public HeatChemicalRowDto? HeatChemicalAnalysis { get; set; }
    /// <summary>批次理化检测 8 类分属块（无数据的分属块不入列表）</summary>
    public List<LabTestBlockDto> LabTests { get; set; } = new();
}

/// <summary>
/// 生产模式可视化DTO
/// </summary>
public class ProcessGroupVisualDto
{
    public int Id { get; set; }
    public int SequenceNumber { get; set; }
    public string ProcessName { get; set; } = null!;
    public string? ManufacturingSpec { get; set; }
    /// <summary>断切倍率（null=1；进度卡组标题展示用，1 或空不显示）</summary>
    public decimal? CuttingTreatment { get; set; }

    /// <summary>组内工段总数</summary>
    public int TotalSections { get; set; }
    /// <summary>组内已完成工段数</summary>
    public int CompletedSections { get; set; }

    /// <summary>组内工段列表（按执行序号排序）</summary>
    public List<SectionVisualDto> Sections { get; set; } = new();

    /// <summary>该生产模式最近一次的轧拉坯称重（同模式多次称重取最近一次；无记录为 null）</summary>
    public BatchWeighingVisualDto? LatestWeighing { get; set; }
}

/// <summary>
/// 轧拉坯称重可视化摘要（进度卡按生产模式取最近一次）
/// </summary>
public class BatchWeighingVisualDto
{
    /// <summary>坯料支数（人工点支数）</summary>
    public int Quantity { get; set; }
    /// <summary>坯料重量(kg)</summary>
    public decimal Weight { get; set; }
    /// <summary>称重日期</summary>
    public DateTime WeighDate { get; set; }
    /// <summary>称重人</summary>
    public string? WeighMan { get; set; }
}

/// <summary>
/// 工段可视化DTO
/// </summary>
public class SectionVisualDto
{
    public string SectionName { get; set; } = null!;
    public int SequenceNumber { get; set; }
    public int ProcessGroupId { get; set; }

    /// <summary>状态: Completed / InProgress / Outsource / Next / Pending</summary>
    public SectionStatus Status { get; set; } = SectionStatus.Pending;

    // ===== 若有生产记录 =====
    /// <summary>主执行日期：生产=最近报工日、去油酸洗=入缸日、委外=发出日、检验（过程/成品）=检验日、入库=入库日</summary>
    public DateTime? ExecDate { get; set; }
    public string? EquipmentName { get; set; }
    public int? Quantity { get; set; }
    public decimal? Weight { get; set; }
    public string? Operator { get; set; }

    // ===== 多日期/区间（执行进度卡片的日期区扩展） =====
    /// <summary>首日期标签：入缸/发出；普通执行与检验无标签为 null</summary>
    public string? DateLabel { get; set; }
    /// <summary>次日期标签：出缸/回收（仅双节点工段）</summary>
    public string? DateLabel2 { get; set; }
    /// <summary>第二日期：去油酸洗=出缸日、委外=回收日（未发生则 null）</summary>
    public DateTime? ExecDate2 { get; set; }
    /// <summary>起始日期：同一工段多次报工跨日时区间起点（=ExecDate 单日时为 null）</summary>
    public DateTime? ExecDateStart { get; set; }
    /// <summary>次执行人：去油酸洗出缸操作人（与 Operator=入缸操作人区分）</summary>
    public string? Operator2 { get; set; }

    // ===== 委外信息 =====
    public string? OutsourceVendor { get; set; }
    public decimal? OutsourceProgress { get; set; }
    /// <summary>正常回收支数合计（RecoveryQuantity，不含未加工退回）</summary>
    public int? RecoveryQuantity { get; set; }
    /// <summary>正常回收重量合计(kg)（RecoveryWeight，不含未加工退回）</summary>
    public decimal? RecoveryWeight { get; set; }

    // ===== 检验 4 值（仅过程检验工段有值：合格支/合格重、次品支/次品重） =====
    public int? QualifiedQuantity { get; set; }
    public decimal? QualifiedWeight { get; set; }
    public int? DefectQuantity { get; set; }
    public decimal? DefectWeight { get; set; }

    // ===== 仓库入库信息（仅入库工段有值） =====
    public List<WarehouseDetailDto>? WarehouseDetails { get; set; }
}

/// <summary>
/// 仓库入库明细DTO
/// </summary>
public class WarehouseDetailDto
{
    public string WarehouseName { get; set; } = null!;
    public int? Quantity { get; set; }
    public decimal? Weight { get; set; }
    public DateTime? InboundDate { get; set; }
}

/// <summary>
/// 炉号化学成分行（进度卡最下方：第1行=来料炉号登记，第2行=炉号化学检验）
/// </summary>
public class HeatChemicalRowDto
{
    /// <summary>炉号</summary>
    public string? HeatNo { get; set; }
    /// <summary>第1行=登记牌号（RegisteredGrade）、第2行=化学检验牌号（Grade）</summary>
    public string? Grade { get; set; }
    /// <summary>第1行=来料日期、第2行=检验日期</summary>
    public DateTime? Date { get; set; }
    /// <summary>第1行=来料单位（RawMaterialUnit）、第2行=检验员（Analyst）</summary>
    public string? UnitOrInspector { get; set; }

    public decimal? C { get; set; }
    public decimal? Si { get; set; }
    public decimal? Mn { get; set; }
    public decimal? P { get; set; }
    public decimal? S { get; set; }
    public decimal? Ni { get; set; }
    public decimal? Cr { get; set; }
    public decimal? Mo { get; set; }
    public decimal? Cu { get; set; }
    public decimal? N { get; set; }
    public decimal? Nb { get; set; }
    public decimal? Ti { get; set; }
    public decimal? Fe { get; set; }
    public decimal? Al { get; set; }
    public decimal? W { get; set; }
    public decimal? V { get; set; }
}

/// <summary>
/// 批次理化检测分属块（室温拉伸 / 硬度 / 压扁 / 扩口 / 晶粒度 / 金相 / 晶间腐蚀 / 点腐蚀）
/// </summary>
public class LabTestBlockDto
{
    /// <summary>分属块标题（如「室温拉伸」）</summary>
    public string Title { get; set; } = null!;
    /// <summary>检验日期（yyyy-MM-dd，展示在标题后）</summary>
    public string Date { get; set; } = null!;
    /// <summary>检验员（展示在标题后，与检验日期并列）</summary>
    public string Inspector { get; set; } = null!;
    public List<LabTestFieldDto> Fields { get; set; } = new();
}

/// <summary>
/// 理化检测字段（Label/Value 均为已格式化的展示文本）
/// </summary>
public class LabTestFieldDto
{
    public string Label { get; set; } = null!;
    public string Value { get; set; } = null!;
}
