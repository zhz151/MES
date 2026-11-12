using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Core.DTOs.Quality;

// ========== 检验记录（2026-10-18 由过程检验 + 成品检验合并） ==========

/// <summary>
/// 检验记录 DTO。
/// <para>
/// 2026-11-02 起检验项与生产工段并级：<see cref="SectionName"/> 一律存检验工段 Key
/// （表检 = <see cref="SectionKeys.Inspection"/>；其余如 HydrostaticPressure / EddyCurrent …），
/// 过程检验与成品检验不再有双语义。存量枚举名由
/// <see cref="MES.Core.Constants.InspectionItemDefs.ToSectionKey"/> 归一。
/// </para>
/// </summary>
public class QualityInspectionRecordDto
{
    public int Id { get; set; }

    /// <summary>检验工段 Key</summary>
    public string SectionName { get; set; } = null!;

    /// <summary>检验日期</summary>
    public DateTime InspectionDate { get; set; }

    /// <summary>生产批号</summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>关联生产批次ID</summary>
    public int ProductionBatchId { get; set; }

    /// <summary>挂牌号</summary>
    public string? TagNo { get; set; }

    /// <summary>关联工单号</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>关联订单号</summary>
    public string? SalesOrderNo { get; set; }

    /// <summary>来料单位</summary>
    public string? SourceUnit { get; set; }

    /// <summary>炉号</summary>
    public string? FurnaceNo { get; set; }

    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }

    /// <summary>规格</summary>
    public string? Specification { get; set; }

    /// <summary>是否定尺（true 时定尺长度必填；false 时定尺长度恒为空）</summary>
    public bool IsFixedLength { get; set; }

    /// <summary>定尺长度（是否定尺=是时填写）</summary>
    public string? FixedLength { get; set; }

    /// <summary>班次</summary>
    public ShiftType? Shift { get; set; }

    /// <summary>设备名称（2026-11-03 新增，手工录入）</summary>
    public string? EquipmentName { get; set; }

    /// <summary>检验员（原过程检 Inspector / 原成检 Operator 统一）</summary>
    public string? Inspector { get; set; }

    /// <summary>检验支数</summary>
    public int? Quantity { get; set; }

    /// <summary>生产模式行 Id</summary>
    public int? ProcessGroupId { get; set; }

    /// <summary>生产模式名称（ProcessKeys 英文 Key 快照，前端经 ProcessDisplayHelper 显示中文）</summary>
    public string? ProcessName { get; set; }

    /// <summary>制造规格（从生产模式冗余，过程检验用）</summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>执行序号（生产模式中该工段/检验项的步骤号；过程检验与成品检验一律取）</summary>
    public int SequenceNumber { get; set; }

    /// <summary>产类（荒管/在制/成品，过程检验用）</summary>
    public string? ProductStatus { get; set; }

    /// <summary>检验重量(kg)</summary>
    public decimal? Weight { get; set; }

    /// <summary>流转支数（已包含让步支数）</summary>
    public int? QualifiedQuantity { get; set; }

    /// <summary>让步支数（属流转支数的一部分，仅作不合格标识）</summary>
    public int? ConcessionQuantity { get; set; }

    /// <summary>让步说明</summary>
    public string? ConcessionDescription { get; set; }

    /// <summary>严重次品支数（次品总支数）</summary>
    public int? DefectTotalQuantity { get; set; }

    /// <summary>次品情况描述</summary>
    public string? DefectDescription { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>外径范围（表检专用）</summary>
    public string? OuterDiameterRange { get; set; }

    /// <summary>壁厚范围（表检专用）</summary>
    public string? WallThicknessRange { get; set; }

    /// <summary>压力Mpa（水压/水下气压专用）</summary>
    public decimal? Pressure { get; set; }

    /// <summary>保压时间s（水压/水下气压专用）</summary>
    public int? HoldTime { get; set; }

    /// <summary>创建时间</summary>
    public DateTimeOffset CreatedTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTimeOffset UpdatedTime { get; set; }

    /// <summary>数据来源（SCAN=扫码报工，MANUAL=手动录入）</summary>
    public string? DataSource { get; set; }

    /// <summary>检验照片附件张数（列表页展示「照片(N)」）</summary>
    public int AttachmentCount { get; set; }
}

/// <summary>
/// 检验记录附件 DTO
/// </summary>
public class QualityInspectionRecordAttachmentDto
{
    public int Id { get; set; }

    /// <summary>原始文件名</summary>
    public string FileName { get; set; } = null!;

    /// <summary>内容类型</summary>
    public string ContentType { get; set; } = null!;

    /// <summary>文件大小（字节）</summary>
    public long SizeBytes { get; set; }

    public int SortOrder { get; set; }

    public DateTimeOffset CreatedTime { get; set; }
}

/// <summary>
/// 批次调取结果DTO（用于新建页自动填充）
/// </summary>
public class BatchLookupResultDto
{
    /// <summary>生产批次ID</summary>
    public int ProductionBatchId { get; set; }

    /// <summary>挂牌号</summary>
    public string? TagNo { get; set; }

    /// <summary>关联工单号</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>关联订单号</summary>
    public string? SalesOrderNo { get; set; }

    /// <summary>来料单位</summary>
    public string? SourceUnit { get; set; }

    /// <summary>炉号</summary>
    public string? FurnaceNo { get; set; }

    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }

    /// <summary>规格</summary>
    public string? Specification { get; set; }

    /// <summary>定尺长度（批次长度状态=定尺时填写；扫码成品检验仍自动带出）</summary>
    public string? FixedLength { get; set; }

    /// <summary>
    /// 该批次所属工单的定尺长度集合（2026-11-06）。
    /// 集合非空 = 工单为「定尺」或「多种定尺」；检验记录新建页据此做本地提醒校验（不再自动带出定尺长度）。
    /// </summary>
    public List<decimal> FixedLengths { get; set; } = new();

    /// <summary>
    /// 该批次所属订单的定尺长度集合（2026-11-13）。
    /// 取 <see cref="MES.Data.Entities.Order.OrderItem"/> 中该订单号下所有定尺族（定尺 / 多种定尺）项次的 MaxLength 去重。
    /// </summary>
    public List<decimal> OrderFixedLengths { get; set; } = new();

    /// <summary>
    /// 「定尺」字段默认值（2026-11-13）：批次所属工单的长度状态是否定尺族（定尺 / 多种定尺）。
    /// 由服务端统一推导，前端直接取用。
    /// </summary>
    public bool IsFixedLengthDefault { get; set; }

    /// <summary>该批次可选生产模式（新建页下拉：选「成检」行=成检，其它行无成检类型）</summary>
    public List<BatchProcessModeOptionDto> ProcessModes { get; set; } = new();

    /// <summary>单支重（定尺=总重/总支，非定尺=理论单支重；用于前端重量自动回填）</summary>
    public decimal? UnitWeight { get; set; }
}

/// <summary>
/// 批次可选生产模式（检验记录新建页下拉）
/// </summary>
public class BatchProcessModeOptionDto
{
    /// <summary>生产模式行 Id</summary>
    public int ProcessGroupId { get; set; }

    /// <summary>生产模式名称（英文 Key）</summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>
    /// 制造规格（2026-11-03 新增）：新建页下拉显示「生产模式名（制造规格）」以消除同名生产模式歧义，
    /// 选中后同步到只读「制造规格」列并随请求提交（服务端也会按生产模式自动带出，二者同口径）。
    /// </summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>是否为「成检」行（选它=成检）</summary>
    public bool IsFinalInspectionMode { get; set; }

    /// <summary>
    /// 本生产模式做完后的单支重（kg/支）—— 检验记录「理论检验重量」自动折算用（2026-11-06）。
    /// <para>
    /// 成检模式 = 成品单支重（定尺取产品单支量，否则取理论单支重）；
    /// 非成检模式 = 本道次做完后理论重量 ÷ 本道次支数（支数含本模式断切倍率；在制检不扣自身损耗）。
    /// 批次无现有效重量/支数时为空，前端回落为用户手工填写。
    /// </para>
    /// </summary>
    public decimal? SectionUnitWeight { get; set; }
}

/// <summary>
/// 创建检验记录请求
/// </summary>
public class CreateQualityInspectionRecordRequest
{
    /// <summary>
    /// 检验项 / 工段 Key（如 <see cref="SectionKeys.Inspection"/> / HydrostaticPressure / EddyCurrent …）。
    /// ⚠️ 2026-11-03 起**只表达检验项目**，与「过程检验 / 成品检验」归属无关 ——
    /// 归属由 <see cref="ProcessGroupId"/> 所选生产模式决定。
    /// </summary>
    [Required(ErrorMessage = "检验项目不能为空")]
    [MaxLength(50)]
    public string SectionName { get; set; } = string.Empty;

    [Required(ErrorMessage = "检验日期不能为空")]
    public DateTime InspectionDate { get; set; }

    [Required(ErrorMessage = "生产批号不能为空")]
    [MaxLength(50)]
    public string ProductionBatchNo { get; set; } = string.Empty;

    /// <summary>生产批次ID（可由ProductionBatchNo自动解析）</summary>
    public int ProductionBatchId { get; set; }

    /// <summary>
    /// 生产模式行 Id：过程检验必填；成品检验不传时服务端自动选择（优先「成检」行）。
    /// </summary>
    public int? ProcessGroupId { get; set; }

    /// <summary>制造规格（过程检验必填，从生产模式冗余）</summary>
    [MaxLength(100)]
    public string? ManufacturingSpec { get; set; }

    /// <summary>执行序号（不传则按生产模式中该工段/检验项的步骤号自动对齐，过程与成品检验一律对齐）</summary>
    public int? SequenceNumber { get; set; }

    [MaxLength(50)]
    public string? TagNo { get; set; }
    [MaxLength(50)]
    public string? WorkOrderNo { get; set; }
    [MaxLength(50)]
    public string? SalesOrderNo { get; set; }
    [MaxLength(200)]
    public string? SourceUnit { get; set; }
    [MaxLength(50)]
    public string? FurnaceNo { get; set; }
    [MaxLength(50)]
    public string? PlantGrade { get; set; }
    [MaxLength(100)]
    public string? Specification { get; set; }

    /// <summary>
    /// 是否定尺（2026-11-13）。为 true 时定尺长度必填（过程检验同样生效）；
    /// 为 false 时服务端忽略并清空定尺长度。
    /// </summary>
    public bool IsFixedLength { get; set; }

    [MaxLength(50)]
    public string? FixedLength { get; set; }
    public ShiftType? Shift { get; set; }

    /// <summary>设备名称（2026-11-03 新增，手工录入）</summary>
    [MaxLength(100)]
    public string? EquipmentName { get; set; }

    /// <summary>检验员（原成检侧字段名 Operator，合并后统一 Inspector）</summary>
    [MaxLength(100)]
    public string? Inspector { get; set; }

    public int? Quantity { get; set; }

    /// <summary>检验重量（kg，允许小数；不再按整型截断）</summary>
    public decimal? Weight { get; set; }

    /// <summary>流转支数（已包含让步支数）</summary>
    public int? QualifiedQuantity { get; set; }

    /// <summary>让步支数（属流转支数的一部分）</summary>
    public int? ConcessionQuantity { get; set; }
    [MaxLength(500)]
    public string? ConcessionDescription { get; set; }

    /// <summary>严重次品支数（次品总支数）</summary>
    public int? DefectTotalQuantity { get; set; }
    [MaxLength(500)]
    public string? DefectDescription { get; set; }
    [MaxLength(500)]
    public string? Remark { get; set; }
    [MaxLength(100)]
    public string? OuterDiameterRange { get; set; }
    [MaxLength(100)]
    public string? WallThicknessRange { get; set; }
    public decimal? Pressure { get; set; }
    public int? HoldTime { get; set; }

    /// <summary>
    /// 数据来源（SCAN=扫码报工，MANUAL=手动录入）
    /// </summary>
    [MaxLength(10)]
    public string? DataSource { get; set; }

    /// <summary>
    /// 强制提交（2026-11-06）：仅跳过定尺长度的「提醒型」校验 ——
    /// ① 成检且工单为定尺，但所填长度不属于该工单；② 工单非定尺却填写了定尺长度。
    /// 「成检 + 定尺工单」的定尺长度必填不受此开关影响，仍硬阻断。
    /// </summary>
    public bool ForceSubmit { get; set; }
}

/// <summary>
/// 更新检验记录请求（内联编辑用）
/// </summary>
public class UpdateQualityInspectionRecordRequest
{
    [Required(ErrorMessage = "检验日期不能为空")]
    public DateTime InspectionDate { get; set; }

    /// <summary>
    /// 生产模式行 Id：传了则更新生产模式快照；不传保留原值
    /// </summary>
    public int? ProcessGroupId { get; set; }

    /// <summary>
    /// 是否定尺（2026-11-13）。null = 保留原值（兼容旧客户端）。
    /// </summary>
    public bool? IsFixedLength { get; set; }

    [MaxLength(50)]
    public string? FixedLength { get; set; }

    public ShiftType? Shift { get; set; }

    /// <summary>设备名称（2026-11-03 新增，手工录入）</summary>
    [MaxLength(100)]
    public string? EquipmentName { get; set; }

    /// <summary>检验员（原成检侧字段名 Operator，合并后统一 Inspector）</summary>
    [MaxLength(100)]
    public string? Inspector { get; set; }

    public int? Quantity { get; set; }

    /// <summary>检验重量（kg，允许小数；不再按整型截断）</summary>
    public decimal? Weight { get; set; }

    /// <summary>流转支数（已包含让步支数）</summary>
    public int? QualifiedQuantity { get; set; }

    /// <summary>让步支数（属流转支数的一部分）</summary>
    public int? ConcessionQuantity { get; set; }
    [MaxLength(500)]
    public string? ConcessionDescription { get; set; }

    /// <summary>严重次品支数（次品总支数）</summary>
    public int? DefectTotalQuantity { get; set; }
    [MaxLength(500)]
    public string? DefectDescription { get; set; }
    [MaxLength(500)]
    public string? Remark { get; set; }
    [MaxLength(100)]
    public string? OuterDiameterRange { get; set; }
    [MaxLength(100)]
    public string? WallThicknessRange { get; set; }
    public decimal? Pressure { get; set; }
    public int? HoldTime { get; set; }

    /// <summary>
    /// 强制提交（2026-11-06 新增）：仅豁免定尺长度的两类**提醒型**校验
    /// （工单定尺但所填长度不属该工单 / 工单非定尺却填写了定尺长度）；必填缺失与格式非法不豁免。
    /// </summary>
    public bool ForceSubmit { get; set; }
}

/// <summary>
/// 检验记录健康汇总DTO（按当前筛选条件统计「未关联生产模式」的生产批号）
/// </summary>
public class QualityInspectionRecordHealthSummaryDto
{
    /// <summary>筛选后的检验记录总数</summary>
    public int TotalCount { get; set; }

    /// <summary>未关联生产模式：记录的生产模式行为空或已不存在</summary>
    public List<string> MissingProcessModeBatchNos { get; set; } = new();

    public int MissingProcessModeCount => MissingProcessModeBatchNos.Count;
    public int NormalCount => TotalCount - MissingProcessModeCount;
    public int IssueCount => MissingProcessModeCount;
}
