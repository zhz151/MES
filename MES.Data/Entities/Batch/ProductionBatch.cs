using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Data.Entities.Batch;

/// <summary>
/// 生产批次（生产批号）
/// <para>
/// 字段分为三层语义，开卡（创建）时由工单/订单联通填充一次，之后不与仓库、工单建立强耦合：
/// ① 批次自身字段（标识、备注、执行跟踪、定尺、过程检）—— 由批次业务自己产生；
/// ② 工单/订单快照 —— 开卡时从 WorkOrder 复制，只读；
/// ③ 技术要求快照 —— 开卡时从订单技术要求（ProductRequirement）复制，只读。
/// </para>
/// </summary>
public class ProductionBatch : BaseEntity
{
    #region 1. 批次标识

    /// <summary>
    /// 生产批号（业务唯一标识）
    /// 格式：YYMM-0001（年的后两位+月+4位序号）
    /// </summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>
    /// 批次状态（None=未产 InProgress=在产 Completed=完成）
    /// </summary>
    public BatchStatus Status { get; set; } = BatchStatus.None;

    /// <summary>
    /// 挂牌号（批次的补充标识）
    /// </summary>
    public string? TagNo { get; set; }

    /// <summary>
    /// 开卡日期（工艺卡开卡日期，独立于登记时间 CreatedTime；必填不可清空，新建默认系统当天）
    /// </summary>
    public DateTime? OpeningDate { get; set; }

    /// <summary>
    /// 生产类型（荒管生产/半成品生产/库料改制/库料成检/外购成检/委外成检/对外加工）
    /// </summary>
    public string? ProductionType { get; set; }

    /// <summary>
    /// 制造物品（OrderMatch 枚举名：Stock=备料，Order=订单成品，Critical=临界成品）
    /// <para>2026-11-16 由 MaterialType 改为 OrderMatch：订单/临界区分保留，备料成品与余库料合并为 Stock。</para>
    /// </summary>
    public OrderMatch ManufacturingItem { get; set; }

    /// <summary>
    /// 制成倍数（定尺时= floor(投料单重/工单单重)）
    /// </summary>
    public int ProductionRatio { get; set; }

    /// <summary>
    /// 状态辅助（false=自动计算，true=强制完成）
    /// </summary>
    public bool IsForceCompleted { get; set; }

    /// <summary>
    /// 备注1
    /// </summary>
    public string? Remark { get; set; }

    /// <summary>
    /// 备注2（原「固溶参数」，如"1080℃ ±15℃"；由牌号对照 HeatTreatment 自动填充）
    /// </summary>
    public string? Remark2 { get; set; }

    /// <summary>
    /// 备注3（原「质量备注」，与工艺流转卡「备注要求」对齐）
    /// </summary>
    public string? Remark3 { get; set; }

    #endregion

    #region 2. 工单/订单快照（开卡时从工单复制，只读）

    /// <summary>
    /// 关联工单号
    /// </summary>
    public string WorkOrderNo { get; set; } = null!;

    /// <summary>
    /// 加工单号（对外加工批次专用，与工单号并列：内部生产→工单号，对外加工→加工单号）。
    /// 由投料（对外加工库来料区出库记录）自动带出，取值 = {EntrustedProcessingOrder.OrderNo}-{Sequence:D2}；
    /// 同批次多笔投料须来自同一加工单号。非对外加工批次为空。
    /// </summary>
    public string? ProcessingOrderNo { get; set; }

    /// <summary>
    /// 源订单号
    /// </summary>
    public string SalesOrderNo { get; set; } = null!;

    /// <summary>
    /// 签订日期
    /// </summary>
    public DateTime SignDate { get; set; }

    /// <summary>
    /// 业务员
    /// </summary>
    public string Salesman { get; set; } = null!;

    /// <summary>
    /// 客户简称
    /// </summary>
    public string? CustomerShortName { get; set; }

    /// <summary>
    /// 交货日期
    /// </summary>
    public DateTime DeliveryDate { get; set; }

    /// <summary>
    /// 是否延期罚款
    /// </summary>
    public bool DelayPenalty { get; set; }

    /// <summary>
    /// 钢管制造类别（SeamlessPipe/WeldedPipe）
    /// </summary>
    public string MaterialName { get; set; } = null!;

    /// <summary>
    /// 结算方式
    /// </summary>
    public string SettlementMethod { get; set; } = null!;

    /// <summary>
    /// 产品标准编码
    /// </summary>
    public string StandardCode { get; set; } = null!;

    /// <summary>
    /// 交货状态（工单约定的交付要求）
    /// </summary>
    public string DeliveryState { get; set; } = null!;

    /// <summary>
    /// 交态附录（开卡时从工单 WorkOrder.DeliveryStateAppendix 快照，只读）
    /// </summary>
    public string? DeliveryStateAppendix { get; set; }

    /// <summary>
    /// 制造状态（批次执行的实际制造状态，与交货状态同枚举）
    /// </summary>
    public string? ManufacturingStatus { get; set; }

    /// <summary>
    /// 制态附录（制造状态的补充说明，字典 DeliveryStateAppendixKey，存中文原文）
    /// </summary>
    public string? ManufacturingStatusAppendix { get; set; }

    /// <summary>
    /// 标准牌号（创建时从工单 WorkOrder.StandardGrade 快照；非工单/为空时 null）
    /// </summary>
    public string? StandardGrade { get; set; }

    /// <summary>
    /// 工厂牌号（钢种）
    /// </summary>
    public string PlantGrade { get; set; } = null!;

    /// <summary>
    /// 规格（外径*壁厚）
    /// </summary>
    public string Specification { get; set; } = null!;

    #endregion

    #region 3. 定尺几何 / 数量汇总

    /// <summary>
    /// 长度状态
    /// </summary>
    public string LengthStatus { get; set; } = null!;

    /// <summary>
    /// 最小长度(mm)
    /// </summary>
    public decimal? MinLength { get; set; }

    /// <summary>
    /// 最大长度(mm)
    /// </summary>
    public decimal? MaxLength { get; set; }

    /// <summary>
    /// 总数量（支数）
    /// </summary>
    public int TotalQuantity { get; set; }

    /// <summary>
    /// 总米数
    /// </summary>
    public decimal TotalMeters { get; set; }

    /// <summary>
    /// 总重量
    /// </summary>
    public decimal TotalWeight { get; set; }

    /// <summary>
    /// 产品单支量(kg/支) = 总重量/总支数，仅"定尺"批次有效，非定尺为空；保留1位小数
    /// </summary>
    public decimal? ProductUnitWeight { get; set; }

    /// <summary>
    /// 总项次数
    /// </summary>
    public int TotalItemCount { get; set; }

    /// <summary>
    /// 明细（格式：项次号,长度mm,支数;）
    /// </summary>
    public string? ItemDetails { get; set; }

    #endregion

    #region 4. 技术要求快照（开卡时从订单技术要求 ProductRequirement 复制，只读）

    /// <summary>
    /// 技术要求类型（RequirementType）
    /// </summary>
    public string TechnicalRequirements { get; set; } = null!;

    // ---- 表检：4 个上下差 ----

    /// <summary>
    /// 外径下差
    /// </summary>
    public decimal OuterDiameterNegative { get; set; }

    /// <summary>
    /// 外径上差
    /// </summary>
    public decimal OuterDiameterPositive { get; set; }

    /// <summary>
    /// 壁厚下差
    /// </summary>
    public decimal WallThicknessNegative { get; set; }

    /// <summary>
    /// 壁厚上差
    /// </summary>
    public decimal WallThicknessPositive { get; set; }

    // ---- 表检：6 个文本项 ----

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

    // ---- 成品检验：8 个检验项（检验阶段：是 / -；射线探伤仅属焊管范畴，本层不设）----

    /// <summary>PMI检验（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage PmiInspection { get; set; } = InspectionRequirementStage.FinalOnly;

    /// <summary>表检（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage SurfaceInspection { get; set; } = InspectionRequirementStage.FinalOnly;

    /// <summary>内窥（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage Endoscopy { get; set; } = InspectionRequirementStage.FinalOnly;

    /// <summary>液压检验（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage HydrostaticTest { get; set; } = InspectionRequirementStage.FinalOnly;

    /// <summary>水下气压（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage UnderwaterPressure { get; set; } = InspectionRequirementStage.FinalOnly;

    /// <summary>涡流探伤（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage EddyCurrent { get; set; } = InspectionRequirementStage.FinalOnly;

    /// <summary>超声波检验（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage UltrasonicTest { get; set; } = InspectionRequirementStage.FinalOnly;

    /// <summary>渗透（检验阶段：是 或 -）</summary>
    public InspectionRequirementStage PortColoring { get; set; } = InspectionRequirementStage.FinalOnly;

    // ---- 技术要求：3 个文本项 ----

    /// <summary>喷印内容</summary>
    public string? PrintingContent { get; set; }

    /// <summary>色标要求</summary>
    public string? ColorMarkRequirement { get; set; }

    /// <summary>其他要求</summary>
    public string? OtherRequirement { get; set; }

    #endregion

    #region 5. 投料信息

    /// <summary>
    /// 来源库存批号
    /// </summary>
    public string? SourceInventoryBatchNo { get; set; }

    /// <summary>
    /// 原料类型（MaterialForm 枚举名：荒管/半成品/成品管/圆棒）
    /// </summary>
    public MaterialForm? SourceMaterialType { get; set; }

    /// <summary>
    /// 来料单位
    /// </summary>
    public string? SourceName { get; set; }

    /// <summary>
    /// 炉号
    /// </summary>
    public string? SourceHeatNo { get; set; }

    /// <summary>
    /// 来源工厂牌号（钢种）
    /// </summary>
    public string? SourcePlantGrade { get; set; }

    /// <summary>
    /// 来源名义规格
    /// </summary>
    public string? SourceSpecification { get; set; }

    /// <summary>
    /// 来源长度状态
    /// </summary>
    public string? SourceLengthStatus { get; set; }

    /// <summary>
    /// 单支重(kg)
    /// </summary>
    public decimal? SourceUnitWeight { get; set; }

    /// <summary>
    /// 领料支数
    /// </summary>
    public int? InputQuantity { get; set; }

    /// <summary>
    /// 领料重量
    /// </summary>
    public decimal? InputWeight { get; set; }

    /// <summary>
    /// 投料类型：SplitFromNumber=编号拆分  Other=其它
    /// </summary>
    public BatchInputType InputType { get; set; } = BatchInputType.SplitFromNumber;

    /// <summary>
    /// 投料备注
    /// </summary>
    [MaxLength(500)]
    public string? SourceRemark { get; set; }

    /// <summary>
    /// 源生产批号
    /// </summary>
    [MaxLength(50)]
    public string? SourceProductionNo { get; set; }

    /// <summary>
    /// 现有效原料支数
    /// </summary>
    public int? CurrentValidQty { get; set; }

    /// <summary>
    /// 现有效原料重量(kg，整数值)
    /// </summary>
    public int? CurrentValidWeight { get; set; }

    /// <summary>
    /// 理论成品支 = CurrentValidQty × ProductionRatio（整数值）
    /// </summary>
    public int? TheoreticalOutputQty { get; set; }

    /// <summary>
    /// 投料预损成支（整数值）：**仅定尺族批次**（定尺 / 多种定尺）计算，非定尺族为 null（页面显示「-」）。
    /// 口径：按批次的生产模式逐个累加系数（冷轧类 / 冷拔类 / 成检各一档，成检再按
    /// <see cref="ProductionType"/> 是否「外购成检」分两档），累计系数 × <see cref="TheoreticalOutputQty"/> 向下取整。
    /// 业务动因：定尺成品对总长有硬性要求，冷轧拔环节拉断的钢管无法满足定尺长度；
    /// 非定尺交货时拉断管仍可作成品交付，故不计此损耗。
    /// </summary>
    public int? PreLossOutputQty { get; set; }

    /// <summary>
    /// 理论成品重 = CurrentValidWeight × (1 - 有效生产模式数 × 折扣率)（整数值）
    /// </summary>
    public int? TheoreticalOutputWeight { get; set; }

    /// <summary>
    /// 理论单支重 = TheoreticalOutputWeight / TheoreticalOutputQty（保留1位小数）
    /// </summary>
    public decimal? TheoreticalUnitWeight { get; set; }

    /// <summary>
    /// 实时理论成品支：定尺记录 / 检验记录 / 轧拉坯称重 三类来源按全局工序序取最新者换算所得；
    /// 三类均不可用时回落 <see cref="TheoreticalOutputQty"/>
    /// </summary>
    public int? RealtimeTheoreticalOutputQty { get; set; }

    /// <summary>
    /// 实时预损成支（整数值）：与 <see cref="PreLossOutputQty"/> 同构（同基数、同 4 档系数、同仅定尺族），
    /// 唯一区别是**只累计尚无报工数据（生产记录 / 检验记录）的生产道次**（冷轧类 / 冷拔 / 附加成检）。
    /// 全部道次已完成 → 0；一批未开工 → 与 <see cref="PreLossOutputQty"/> 相等。
    /// 用途：「实时成品支 − 实时预损成支」≈ 预计最终可交付支数。
    /// </summary>
    public int? RealtimePreLossOutputQty { get; set; }

    /// <summary>
    /// 实时理论成品重(kg) = 实时理论成品支 ÷ 投料理论成品支 × 投料理论成品重（整数值）；
    /// 三类均不可用时回落 <see cref="TheoreticalOutputWeight"/>
    /// </summary>
    public int? RealtimeTheoreticalOutputWeight { get; set; }

    /// <summary>
    /// 实时理论次成支（累计）：检验记录「严重次品支」按倍数法（同实时理论成品支）推算，
    /// 按「生产模式 + 检验项」组内汇总后跨组累加所得
    /// </summary>
    public int? RealtimeTheoreticalDefectQty { get; set; }

    /// <summary>
    /// 实时理论次成重(kg) = 实时理论次成支 ÷ 投料理论成品支 × 投料理论成品重（整数值）
    /// </summary>
    public int? RealtimeTheoreticalDefectWeight { get; set; }

    /// <summary>
    /// 数量均衡 =（实时理论次成支 + 实时理论成品支）÷ 投料理论成品支 的范围判定；
    /// null = 无法判定（投料理论成品支为空或 ≤0）
    /// </summary>
    public BatchQuantityBalanceStatus? QuantityBalance { get; set; }

    #endregion

    #region 6. 执行跟踪（读模型，刷新时计算落库）

    /// <summary>
    /// 截止执行日
    /// </summary>
    public DateTime? CurrentExecDate { get; set; }

    /// <summary>
    /// 当前执行的生产模式名称
    /// </summary>
    public string? CurrentGroupName { get; set; }

    /// <summary>
    /// 当前执行的工段名称
    /// </summary>
    public string? CurrentSectionName { get; set; }

    /// <summary>
    /// 在产设备名称
    /// </summary>
    public string? CurrentEquipmentName { get; set; }

    /// <summary>
    /// 当前委外单位
    /// </summary>
    public string? CurrentOutsource { get; set; }

    /// <summary>
    /// 当前规格（当前工段所在生产模式块的制造规格）
    /// </summary>
    public string? CurrentSpec { get; set; }

    /// <summary>
    /// 下个执行工段
    /// </summary>
    public string? NextSectionName { get; set; }

    /// <summary>
    /// 对应规格（下个工段所在生产模式块的制造规格）
    /// </summary>
    public string? CorrespondingSpec { get; set; }

    /// <summary>
    /// 下一生产模式（本批次内序号 +1 的生产模式名称；缺号为空，显示「-」）
    /// </summary>
    public string? NextProcess { get; set; }

    /// <summary>
    /// 当前工段是否完工：冷轧拔总重≥有效原料×95%→完工；工段委外有回收→完工；其它有记录即完工
    /// null=无记录、true=完工、false=生产中
    /// </summary>
    public bool? CurrentSectionCompleted { get; set; }

    /// <summary>
    /// 剩余工量（天）：从当前工段到最终完成日的预计天数，根据各工段类型累加计算
    /// 完成/作废状态为0；四舍五入取整
    /// </summary>
    public int RemainingWorkDays { get; set; }

    /// <summary>
    /// 全工量（天）：从组内序号1开始，所有工段的标准天数累加
    /// 用于反映批次总工时，不受当前进度影响；四舍五入取整
    /// </summary>
    public int TotalWorkDays { get; set; }

    #endregion

    #region 7. 定尺跟踪（读模型，刷新时计算落库）

    /// <summary>
    /// 定尺需求：批次中任一生产模式是否含「定尺」工段
    /// </summary>
    public bool CutRequirement { get; set; }

    /// <summary>
    /// 定尺执行：需求=否 → null（略）；「最后一个含定尺工段的生产模式」内已有定尺生产记录 → true（是）；否则 → false（否）
    /// </summary>
    public bool? CutExecution { get; set; }

    /// <summary>
    /// 过程检次成支（2026-11-12 新增）：定尺工位（含）之前的过程检验记录（非「成检」生产模式行，含全部检验项）
    /// 按「生产模式 + 检验项」分组后，用与实时理论成品支同一倍数法 × Σ严重次品支数，跨组累加；
    /// 只要有定尺工段即可算出（不依赖定尺是否已执行）；无定尺工段 → null（显示「略」）；
    /// 有定尺工段但无过程检记录 / 投料理论单支重不可用 → 0
    /// </summary>
    public int? ProcessInspectionDefectQty { get; set; }

    /// <summary>
    /// 定尺支数：「最后一个含定尺工段的生产模式」的定尺生产记录，按明细行 <c>PostCutQuantity</c> 汇总（排除 <c>IsPreCut=true</c> 预成切行）；无记录 → null
    /// </summary>
    public int? CutQuantity { get; set; }

    /// <summary>
    /// 余料未切量（2026-11-12 新增，纯展示）：最后一个含定尺工段的生产模式的定尺生产记录中，
    /// 各记录「余料未切量」非空文本去重后以「；」拼接；无 → null。
    /// ⚠️ 纯标识 / 备注性质，不用于任何判定 —— 定尺存疑、数量均衡等口径均不受影响。
    /// </summary>
    public string? UncutRemainderRemark { get; set; }

    /// <summary>
    /// 定尺存疑：无需求 或 执行=否未到成检/完成 或 理论成品支不可得 → null（略）；
    /// 有定尺记录且 |(定尺支数 + 过程检次成支) − 投料理论成品支| / 投料理论成品支 &gt; 阈值（默认 6%） → QuantityMismatch（疑问-数量），≤ 阈值 → Normal（正常）；
    /// 需求=是 且 执行=否 但批次已到成检/完成 且 非强制完成 → MissingRecords（疑问-缺少，即缺少定尺切割记录）
    /// </summary>
    public CutDoubtType? CutDoubt { get; set; }

    #endregion

    #region 8. 并发控制 / 导航属性

    /// <summary>
    /// 乐观并发控制版本号
    /// </summary>
    public byte[] RowVersion { get; set; } = null!;

    /// <summary>
    /// 生产模式列表
    /// </summary>
    public List<ProcessGroup> ProcessGroups { get; set; } = new();

    /// <summary>
    /// 来源库存批次关联（合并投料）
    /// </summary>
    public List<ProductionBatchInventory> ProductionBatchInventories { get; set; } = new();

    #endregion
}
