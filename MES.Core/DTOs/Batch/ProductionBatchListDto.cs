using MES.Core.Enums;
using MES.Core.Helpers;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 生产批次列表DTO
/// </summary>
public class ProductionBatchListDto
{
    public int Id { get; set; }
    public string ProductionBatchNo { get; set; } = null!;
    public string? TagNo { get; set; }
    /// <summary>开卡日期</summary>
    public DateTime? OpeningDate { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }
    public string WorkOrderNo { get; set; } = null!;
    /// <summary>加工单号（对外加工批次专用，与工单号并列；由投料自动带出）</summary>
    public string? ProcessingOrderNo { get; set; }
    public string SalesOrderNo { get; set; } = null!;
    public ProductionType? ProductionType { get; set; }
    /// <summary>制造物品（批次列为空/非法值时为 null，显示层不得用 default 伪造）</summary>
    public OrderMatch? ManufacturingItem { get; set; }
    public BatchStatus Status { get; set; }
    public bool IsForceCompleted { get; set; }

    public int ProductionRatio { get; set; }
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
    public int? CurrentValidQty { get; set; }
    public int? CurrentValidWeight { get; set; }
    public string CreatedBy { get; set; } = null!;
    public string? UpdatedBy { get; set; }

    // ========== 工单冗余字段 ==========
    public DateTime SignDate { get; set; }
    public string Salesman { get; set; } = null!;
    public string? CustomerShortName { get; set; }
    public DateTime DeliveryDate { get; set; }
    public bool DelayPenalty { get; set; }
    public string MaterialName { get; set; } = null!;
    /// <summary>结算方式（批次列为空/非法值时为 null，显示层不得用 default 伪造）</summary>
    public SettlementMethod? SettlementMethod { get; set; }
    public string StandardCode { get; set; } = null!;
    /// <summary>交货状态（批次列为空/非法值时为 null，显示层不得用 default 伪造）</summary>
    public DeliveryState? DeliveryState { get; set; }
    /// <summary>交态附录（交货状态的补充说明，字典 DeliveryStateAppendixKey，存中文原文）</summary>
    public string? DeliveryStateAppendix { get; set; }
    public DeliveryState? ManufacturingStatus { get; set; }
    public string? ManufacturingStatusDisplay => ManufacturingStatus.HasValue ? EnumHelper.GetDisplayName(ManufacturingStatus.Value) : null;
    /// <summary>制态附录（制造状态的补充说明，字典 DeliveryStateAppendixKey，存中文原文）</summary>
    public string? ManufacturingStatusAppendix { get; set; }
    /// <summary>标准牌号（创建时从工单快照；非工单/为空时 null）</summary>
    public string? StandardGrade { get; set; }
    public string PlantGrade { get; set; } = null!;
    public string Specification { get; set; } = null!;
    /// <summary>长度状态（批次列为空/非法值时为 null，显示层不得用 default 伪造）</summary>
    public LengthStatus? LengthStatus { get; set; }
    public decimal OuterDiameterNegative { get; set; }
    public decimal OuterDiameterPositive { get; set; }
    public decimal WallThicknessNegative { get; set; }
    public decimal WallThicknessPositive { get; set; }
    public decimal? MinLength { get; set; }
    public decimal? MaxLength { get; set; }
    public int TotalQuantity { get; set; }
    public decimal TotalMeters { get; set; }
    public decimal TotalWeight { get; set; }

    /// <summary>
    /// 产品单支量(kg/支) = 总重量/总支数，仅"定尺"批次有效，非定尺为空；保留1位小数
    /// </summary>
    public decimal? ProductUnitWeight { get; set; }

    public string TechnicalRequirements { get; set; } = null!;

    // ========== 定尺跟踪 ==========

    /// <summary>定尺需求：批次中任一生产模式是否含「定尺」工段</summary>
    public bool CutRequirement { get; set; }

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

    /// <summary>定尺存疑：略/正常/疑问-数量/疑问-缺少（显示文本由页面层按 EnumHelper 口径转换）</summary>
    public CutDoubtType? CutDoubt { get; set; }

    // ========== 扩展字段（从 Entity 补充） ==========
    public string? Remark { get; set; }
    public string? SourceHeatNo { get; set; }
    public int TotalItemCount { get; set; }
    public string? SourceSpecification { get; set; }
    public int? InputQuantity { get; set; }
    public decimal? InputWeight { get; set; }
    public string? Remark2 { get; set; }
    public string? Remark3 { get; set; }
    public MaterialForm? SourceMaterialType { get; set; }
    public string? SourceMaterialTypeDisplay => SourceMaterialType.HasValue ? EnumHelper.GetDisplayName(SourceMaterialType.Value) : null;
    public string? SourceName { get; set; }
    public string? SourceInventoryBatchNo { get; set; }
    public string? SourcePlantGrade { get; set; }
    public decimal? SourceUnitWeight { get; set; }
    // 2026-11-12：与详情 DTO 对齐为可空，空/非法值显示「-」而非枚举首成员
    public BatchInputType? InputType { get; set; }
    public LengthStatus? SourceLengthStatus { get; set; }
    public string? SourceProductionNo { get; set; }

    // ========== 理论计算字段（投料口径） ==========
    public int? TheoreticalOutputQty { get; set; }

    /// <summary>
    /// 投料预损成支：仅定尺族批次（定尺/多种定尺）计算，非定尺族为 null（页面显示「-」）；
    /// = floor(投料理论成品支 × 冷轧类/冷拔类/成检各生产模式系数之和)
    /// </summary>
    public int? PreLossOutputQty { get; set; }

    public int? TheoreticalOutputWeight { get; set; }
    public decimal? TheoreticalUnitWeight { get; set; }

    // ========== 实时理论成品（定尺记录 / 检验记录 / 轧拉坯称重 三类来源按全局工序序取最新） ==========
    public int? RealtimeTheoreticalOutputQty { get; set; }

    /// <summary>
    /// 实时预损成支：与 <see cref="PreLossOutputQty"/> 同基数同系数，只累计**尚无报工数据的道次**
    /// （冷轧类 / 冷拔 / 附加成检）；全部道次完成 → 0，一批未开工 → 等于 <see cref="PreLossOutputQty"/>
    /// </summary>
    public int? RealtimePreLossOutputQty { get; set; }

    public int? RealtimeTheoreticalOutputWeight { get; set; }

    // ========== 实时理论次成（累计）+ 数量均衡 ==========
    /// <summary>实时理论次成支（累计）：检验记录「严重次品支数」按倍数法推算后跨组累加</summary>
    public int? RealtimeTheoreticalDefectQty { get; set; }

    /// <summary>实时理论次成重(kg) = 实时理论次成支 ÷ 投料理论成品支 × 投料理论成品重（整数值）</summary>
    public int? RealtimeTheoreticalDefectWeight { get; set; }

    /// <summary>数量均衡：（实时理论次成支 + 实时理论成品支）÷ 投料理论成品支 落在阈值区间内=正常，否则疑问；null=略</summary>
    public BatchQuantityBalanceStatus? QuantityBalance { get; set; }

    // ========== 关联工单状态（派生字段，来自工单执行状况读模型 WorkOrderExecutionSummary，按批次.WorkOrderNo 关联） ==========

    /// <summary>
    /// 工单关注（"实时关注"组"主号-关注"档位）：0=工单暂停 1=工单完成 2=原料锁定 3=生产执行 4=成品检验；null=略（批次为非工单）；-1=无此工单（摘要表无该工单记录）
    /// </summary>
    public int? ScheduleStage { get; set; }

    /// <summary>
    /// 执行匹配英文 Key（稳定值，前端转中文显示）：Normal/Error。Error=工单关注为"无此工单"，或工单关注为"工单完成"但批次现执行状态≠完成
    /// </summary>
    public string? ExecutionMatch { get; set; }

    /// <summary>
    /// 流转判定英文 Key（稳定值，前端转中文显示）：Normal/Doubt（复用 ProductionFlowKeys）。
    /// Doubt=规则1（进度位置日期 ≠ 全量最晚记录日期）或规则2（跳过更靠前的生产模式）或规则3（变形类生产模式缺主工段记录）；未产/强制完成 → Normal
    /// </summary>
    public string? FlowJudgment { get; set; }

    /// <summary>
    /// 流转判定原因（派生字段，不落库；仅 FlowJudgment=Doubt 时有值，多条以「；」拼接）：前端「疑问」Chip 悬停提示用；Normal/强制完成 → null
    /// </summary>
    public string? FlowJudgmentReason { get; set; }
}
