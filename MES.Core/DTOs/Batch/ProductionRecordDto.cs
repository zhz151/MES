using System.ComponentModel.DataAnnotations;

using MES.Core.DTOs.Shared;
using MES.Core.Enums;
namespace MES.Core.DTOs.Batch;

// ========== 内部生产记录 ==========

/// <summary>
/// 内部生产记录DTO
/// </summary>
public class ProductionRecordDto
{
    public int Id { get; set; }
    public int ProductionBatchId { get; set; }
    public int ProcessGroupId { get; set; }
    public string ProcessName { get; set; } = null!;
    public string? ManufacturingSpec { get; set; }
    public string SectionName { get; set; } = null!;
    public int SequenceNumber { get; set; }
    public DateTime ExecDate { get; set; }
    public string? EquipmentName { get; set; }
    public string? Operator { get; set; }
    public ShiftType? Shift { get; set; }
    public int? Quantity { get; set; }
    public decimal? Weight { get; set; }

    /// <summary>产类（荒管/在制/成品），由系统自动计算</summary>
    public string? ProductStatus { get; set; }

    /// <summary>
    /// 余料未切量（仅「定尺」工段填写）：成品定尺数量已满足、多余坯料不再定尺时的近似文字说明。
    /// ⚠️ 纯标识 / 备注性质，不参与任何判定。
    /// </summary>
    public string? UncutRemainderRemark { get; set; }

    /// <summary>定尺切割明细行（仅「定尺」工段使用）</summary>
    public List<ProductionRecordCutLineDto> CutLines { get; set; } = new();

    /// <summary>照片附件张数（列表展示用；不含文件内容）</summary>
    public int AttachmentCount { get; set; }

    public string? TagNo { get; set; }
    public string? PlantGrade { get; set; }
    public string? Remark { get; set; }

    // ========== 完工信息（仅去油/酸洗入缸-出缸 1:1 使用） ==========

    /// <summary>完工（出缸）日期；为空表示仍在浸泡中</summary>
    public DateTime? CompletedDate { get; set; }

    /// <summary>完工（出缸）操作人</summary>
    public string? CompletedOperator { get; set; }

    /// <summary>完工（出缸）班次</summary>
    public ShiftType? CompletedShift { get; set; }

    /// <summary>完工（出缸）备注</summary>
    public string? CompletedRemark { get; set; }

    /// <summary>完工（出缸）数据来源：SCAN=扫码登记，MANUAL=手工登记，未完工为 null</summary>
    public string? CompletedDataSource { get; set; }

    /// <summary>数据来源（记录创建/入缸环节）：SCAN=扫码登记，MANUAL=手工登记</summary>
    public string? DataSource { get; set; }

    /// <summary>去油/酸洗出缸状态（非去油/酸洗工段为 null）</summary>
    public PicklingStatus? OutTankStatus
        => CompletedDate.HasValue
            ? MES.Core.Enums.PicklingStatus.Completed
            : (SectionName == MES.Core.Constants.SectionKeys.Degrease || SectionName == MES.Core.Constants.SectionKeys.Pickle)
                ? MES.Core.Enums.PicklingStatus.Soaking
                : null;

    /// <summary>生产批号（冗余，用于跨批次列表展示）</summary>
    public string? ProductionBatchNo { get; set; }

    /// <summary>工单号（从批次导航属性投影）</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>订单号（从批次导航属性投影）</summary>
    public string? SalesOrderNo { get; set; }

    /// <summary>创建时间</summary>
    public DateTimeOffset CreatedTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTimeOffset UpdatedTime { get; set; }
}

/// <summary>
/// 创建内部生产记录请求
/// </summary>
public class CreateProductionRecordRequest
{
    /// <summary>
    /// 生产批号，由前端文本输入，提交时服务端自动解析为ProductionBatchId
    /// </summary>
    [Required(ErrorMessage = "生产批号不能为空")]
    [MaxLength(50)]
    public string ProductionBatchNo { get; set; } = string.Empty;

    /// <summary>
    /// 生产模式ID（可为空，服务端自动根据生产批号+生产模式名称解析）
    /// </summary>
    public int? ProcessGroupId { get; set; }

    [Required(ErrorMessage = "生产模式名称不能为空")]
    [MaxLength(50)]
    public string ProcessName { get; set; } = null!;

    [Required(ErrorMessage = "制造规格不能为空")]
    [MaxLength(100)]
    public string ManufacturingSpec { get; set; } = null!;

    [Required(ErrorMessage = "工段名称不能为空")]
    [MaxLength(50)]
    public string SectionName { get; set; } = null!;

    /// <summary>
    /// 执行序号（传0则由服务端自动从ProcessGroup解析）
    /// </summary>
    public int SequenceNumber { get; set; }

    [Required(ErrorMessage = "执行日期不能为空")]
    public DateTime ExecDate { get; set; }

    [MaxLength(100)]
    public string? EquipmentName { get; set; }

    [MaxLength(100)]
    public string? Operator { get; set; }

    public ShiftType? Shift { get; set; }

    public int? Quantity { get; set; }
    public decimal? Weight { get; set; }

    /// <summary>定尺切割明细行（仅「定尺」工段使用，逐长度行判断预成切）</summary>
    public List<SaveProductionRecordCutLineRequest> CutLines { get; set; } = new();

    /// <summary>余料未切量（仅「定尺」工段填写；近似文字说明，不参与任何判定）</summary>
    [MaxLength(200)]
    public string? UncutRemainderRemark { get; set; }

    [MaxLength(50)]
    public string? TagNo { get; set; }

    [Required(ErrorMessage = "工厂牌号不能为空")]
    [MaxLength(50)]
    public string PlantGrade { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Remark { get; set; }

    /// <summary>数据来源：SCAN=扫码登记，MANUAL=手工登记（留空由服务端按 MANUAL 兜底）</summary>
    [MaxLength(10)]
    public string? DataSource { get; set; }
}

/// <summary>
/// 更新生产记录请求（内联编辑用）
/// </summary>
public class UpdateProductionRecordRequest
{
    [Required(ErrorMessage = "执行日期不能为空")]
    public DateTime ExecDate { get; set; }

    [MaxLength(100)]
    public string? EquipmentName { get; set; }

    [MaxLength(100)]
    public string? Operator { get; set; }

    public ShiftType? Shift { get; set; }

    public int? Quantity { get; set; }
    public decimal? Weight { get; set; }

    /// <summary>定尺切割明细行（仅「定尺」工段使用；为 null 表示本次不修改明细，空集合表示清空）</summary>
    public List<SaveProductionRecordCutLineRequest>? CutLines { get; set; }

    /// <summary>余料未切量（仅「定尺」工段填写；null=不修改，空串=清空；不参与任何判定）</summary>
    [MaxLength(200)]
    public string? UncutRemainderRemark { get; set; }

    [MaxLength(50)]
    public string? TagNo { get; set; }

    [Required(ErrorMessage = "工厂牌号不能为空")]
    [MaxLength(50)]
    public string PlantGrade { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Remark { get; set; }
}

/// <summary>
/// 生产记录-定尺切割明细行 DTO
/// </summary>
public class ProductionRecordCutLineDto
{
    public int Id { get; set; }

    /// <summary>成品切割长度(mm)</summary>
    public decimal FinishedCutLength { get; set; }

    /// <summary>切后支数</summary>
    public int? PostCutQuantity { get; set; }

    /// <summary>是否预成切（逐长度行判断）</summary>
    public bool? IsPreCut { get; set; }

    /// <summary>行序（组内录入顺序，从 1 开始）</summary>
    public int SortOrder { get; set; }

    /// <summary>行备注</summary>
    public string? Remark { get; set; }

    /// <summary>生产模式ID（冗余快照，写入时由服务端覆盖）</summary>
    public int ProcessGroupId { get; set; }

    /// <summary>生产模式名称（冗余快照，写入时由服务端覆盖）</summary>
    public string? ProcessName { get; set; }

    /// <summary>制造规格（冗余快照，写入时由服务端覆盖）</summary>
    public string? ManufacturingSpec { get; set; }
}

/// <summary>
/// 保存生产记录-定尺切割明细行请求（整组替换）
/// </summary>
public class SaveProductionRecordCutLineRequest
{
    /// <summary>成品切割长度(mm)</summary>
    public decimal FinishedCutLength { get; set; }

    /// <summary>切后支数</summary>
    public int? PostCutQuantity { get; set; }

    /// <summary>是否预成切（逐长度行判断）</summary>
    public bool? IsPreCut { get; set; }

    /// <summary>行序（组内录入顺序，从 1 开始；传 0 由服务端按列表顺序补齐）</summary>
    public int SortOrder { get; set; }

    /// <summary>行备注</summary>
    [MaxLength(500)]
    public string? Remark { get; set; }
}

/// <summary>
/// 生产记录照片附件 DTO
/// </summary>
public class ProductionRecordAttachmentDto
{
    public int Id { get; set; }

    /// <summary>原始文件名</summary>
    public string FileName { get; set; } = null!;

    /// <summary>内容类型</summary>
    public string ContentType { get; set; } = null!;

    /// <summary>文件大小（字节）</summary>
    public long SizeBytes { get; set; }

    /// <summary>排序序号</summary>
    public int SortOrder { get; set; }

    /// <summary>上传时间</summary>
    public DateTimeOffset CreatedTime { get; set; }
}

/// <summary>
/// 生产记录打印请求（批量）
/// </summary>
public class ProductionRecordPrintBatchRequest
{
    public int[] Ids { get; set; } = Array.Empty<int>();
    public List<PrintColumnDef> Columns { get; set; } = new();
}

/// <summary>
/// 生产记录「加工重量」自动填充取数结果。
/// <para>
/// ⚠️ 2026-11-06 改版：生产过程与检验过程均不称重，真实重量来源只有仓库入库与「轧拉坯称重」。
/// 变形工段（冷轧/冷拔/其他变形）优先取轧拉坯称重记录；无记录时按理论推算；
/// 非变形工段（含定尺）统一取理论重量。原「上一生产模式检验重量合计」「本批次最小检验重量」
/// 两套口径因数据源失真已整体废弃。
/// </para>
/// </summary>
public class ProductionRecordInspectionDefaultsDto
{
    /// <summary>批次现有效原料重量（kg）</summary>
    public int? BatchCurrentValidWeight { get; set; }

    /// <summary>
    /// 本生产模式按加工损耗率递减推算的理论重量（kg，整数值）。
    /// 口径：第 1 道 = 批次现有效原料重量；第 i 道 = W₀ × (1 − (i − 1) × r)；
    /// 「附加成检」及其后道统一取成检理论重量；「在制检」与工段全空的生产模式不计道次。
    /// </summary>
    public int? TheoreticalSectionWeight { get; set; }

    /// <summary>
    /// 本生产模式的理论投入支数（整数值）。
    /// 口径：批次现有效支数 × 本生产模式之前各生产模式的断切倍率累乘（断切倍率空 = 1）。
    /// </summary>
    public int? TheoreticalSectionQuantity { get; set; }

    /// <summary>轧拉坯称重记录 — 坯料支数（该批次该生产模式无称重记录时为 null）</summary>
    public int? WeighingQuantity { get; set; }

    /// <summary>轧拉坯称重记录 — 坯料重量（kg）</summary>
    public decimal? WeighingWeight { get; set; }

    /// <summary>轧拉坯称重记录 — 称重日期</summary>
    public DateTime? WeighingDate { get; set; }

    /// <summary>
    /// 指定工段的自动回填支数（2026-12-13，请求未带工段时为 null）。
    /// <para>
    /// 口径 = 「支数锚点」模型：投料 / 称重 / 断切 / 定尺 4 个点位中取距目标最近且不晚于目标者；
    /// 普通工段取该锚点的支数（断切/定尺下游取其累计值），断切/定尺本行取前序锚点 × 本模式断切倍率。
    /// 无任何实测锚点时才回落理论推算（见 <see cref="IsTheoreticalFallback"/>）。
    /// </para>
    /// </summary>
    public int? SectionAutoQuantity { get; set; }

    /// <summary>
    /// 指定工段的自动回填重量（kg）。
    /// <para>
    /// 普通工段 = 锚点重量（质量守恒）；断切/定尺 = 按「整数倍切分」由
    /// <see cref="SectionAnchorQuantity"/> / <see cref="SectionAnchorWeight"/> 与建议切后支数推算。
    /// </para>
    /// </summary>
    public decimal? SectionAutoWeight { get; set; }

    /// <summary>
    /// 切前锚点支数（断切/定尺本行专用）：即本行前序实测锚点的支数（投料/称重/上游断切累计）。
    /// 前端手改切后支数时据此反算切分段数 N = round(切后支数 ÷ 切前支数)。
    /// </summary>
    public int? SectionAnchorQuantity { get; set; }

    /// <summary>
    /// 切前锚点重量（断切/定尺本行专用，kg）：与 <see cref="SectionAnchorQuantity"/> 同源。
    /// </summary>
    public decimal? SectionAnchorWeight { get; set; }

    /// <summary>锚点单支重 = 锚点重量 ÷ 锚点支数（下游手改支数时按此缩放重量）。</summary>
    public decimal? SectionAutoUnitWeight { get; set; }

    /// <summary>定尺/成品口径单支重（W_unit）：产品单支重 → 理论单支重 → 锚点单支重。</summary>
    public decimal? SuggestedUnitWeight { get; set; }

    /// <summary>锚点来源：投料 / 称重 / 断切 / 定尺 / 理论。</summary>
    public string? SectionAutoSource { get; set; }

    /// <summary>是否无实测锚点、建议值来自理论推算（前端提示「请核对」）。</summary>
    public bool IsTheoreticalFallback { get; set; }

    /// <summary>批次投料支数（领料/投料明细合计），用于断切/定尺下限软提示。</summary>
    public int? BatchInputQuantity { get; set; }

    /// <summary>批次投料重量(kg)。</summary>
    public decimal? BatchInputWeight { get; set; }

    /// <summary>批次制成倍率（&gt;1 时才提示「切后支数 ≤ 投料支数」异常）。</summary>
    public int ProductionRatio { get; set; }
}


