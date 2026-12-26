using System.ComponentModel.DataAnnotations;
using MES.Core.DTOs.Shared;
using MES.Core.Enums;

namespace MES.Core.DTOs.Quality;

/// <summary>
/// 成品包装记录 DTO（一条记录 = 一包）
/// </summary>
public class FinishedPackagingDto
{
    public int Id { get; set; }

    // 基础组
    public DateTime PackagingDate { get; set; }
    /// <summary>包装编号（P + yyMMdd + "-" + 3 位当日流水号）</summary>
    public string PackagingNo { get; set; } = null!;
    public ShiftType? Shift { get; set; }
    public string? Operator { get; set; }
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>关联生产批次 Id（服务端按生产批号反查；0=未匹配，列表降级为纯文本不渲染链接）</summary>
    public int ProductionBatchId { get; set; }
    /// <summary>附加批次（含主批号，「；」分隔；列表页展示时排除主批号）</summary>
    public string? AdditionalBatchNos { get; set; }
    /// <summary>入库向（成品库 / 备料库）</summary>
    public PackagingDestination PackagingDestination { get; set; }
    public int? Quantity { get; set; }
    public decimal Weight { get; set; }
    public string? PackageRemark { get; set; }

    // 落库组
    public string? HeatNo { get; set; }

    /// <summary>归属工单号（落库；成品库=生产批次工单，备料库为空；2026-11-24 起禁止借料）</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>订单号（服务端按生产批号实时带出，供工单/订单进度树链接；无匹配为空）</summary>
    public string? SalesOrderNo { get; set; }

    // 以下为落库快照（2026-11-24 起）：成品库由生产批次覆写，备料库可手改
    /// <summary>工厂牌号（落库快照）</summary>
    public string? PlantGrade { get; set; }
    /// <summary>名义规格（落库快照）</summary>
    public string? Specification { get; set; }
    /// <summary>实际规格（落库快照，无批次快照源，默认空，可手填）</summary>
    public string? ActualSpecification { get; set; }
    /// <summary>制造状态（落库快照）</summary>
    public string? ManufacturingStatus { get; set; }
    /// <summary>制态附录（落库快照）</summary>
    public string? ManufacturingStatusAppendix { get; set; }

    public string? LengthStatus { get; set; }
    /// <summary>最小长度(mm)（落库快照，来自主生产批次）</summary>
    public decimal? MinLength { get; set; }
    /// <summary>最大长度(mm)（落库快照，来自主生产批次）</summary>
    public decimal? MaxLength { get; set; }
    public decimal? Meters { get; set; }
    public decimal? TheoreticalWeight { get; set; }

    /// <summary>数据来源（SCAN=扫码登记，MANUAL=手工登记；空值按手工处理）</summary>
    public string? DataSource { get; set; }

    public DateTimeOffset CreatedTime { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }

    /// <summary>定尺明细条数（列表页「明细」列；列表投影只带条数不带明细）</summary>
    public int CutLineCount { get; set; }

    /// <summary>照片张数（列表页「照片」列）</summary>
    public int AttachmentCount { get; set; }

    public List<FinishedPackagingCutLineDto> CutLines { get; set; } = new();
}

/// <summary>
/// 成品包装照片附件 DTO
/// </summary>
public class FinishedPackagingAttachmentDto
{
    public int Id { get; set; }
    public string FileName { get; set; } = null!;
    public string ContentType { get; set; } = null!;
    public long SizeBytes { get; set; }
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
}

/// <summary>
/// 附加批次候选（同一工单号下的其它生产批次，带状态供选项显示）
/// </summary>
public class FinishedPackagingBatchOptionDto
{
    public string ProductionBatchNo { get; set; } = string.Empty;

    /// <summary>批次状态（未产 / 在产 / 完成）</summary>
    public BatchStatus Status { get; set; }
}

/// <summary>
/// 定尺明细汇总行（页面级「明细汇总」入口，全库平铺只读）
/// </summary>
public class FinishedPackagingCutLineSummaryDto
{
    public int RecordId { get; set; }
    public string ProductionBatchNo { get; set; } = null!;
    public DateTime PackagingDate { get; set; }
    public string? PackagingNo { get; set; }
    public int SequenceNumber { get; set; }
    public decimal Length { get; set; }
    public int Quantity { get; set; }
    public decimal Weight { get; set; }
}

/// <summary>
/// 成品包装定尺明细 DTO
/// </summary>
public class FinishedPackagingCutLineDto
{
    public int Id { get; set; }
    public string? PackagingNo { get; set; }
    public int SequenceNumber { get; set; }
    public decimal Length { get; set; }
    public int Quantity { get; set; }
    public decimal Weight { get; set; }
}

/// <summary>
/// 新建成品包装请求
/// </summary>
public class CreateFinishedPackagingRequest
{
    [Required(ErrorMessage = "包装日期不能为空")]
    public DateTime PackagingDate { get; set; }

    public ShiftType? Shift { get; set; }

    [MaxLength(200)]
    public string? Operator { get; set; }

    [Required(ErrorMessage = "生产批号不能为空")]
    [MaxLength(50)]
    public string ProductionBatchNo { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? AdditionalBatchNos { get; set; }

    /// <summary>入库向（成品库 / 备料库）；未传时按生产批次工单推导</summary>
    public PackagingDestination PackagingDestination { get; set; }

    public int? Quantity { get; set; }

    [Required(ErrorMessage = "重量不能为空")]
    public decimal Weight { get; set; }

    /// <summary>米数（定尺族由子表合计，非定尺族手工录入）</summary>
    public decimal? Meters { get; set; }

    /// <summary>理算重量（kg；定尺族按公式自动计算，非定尺族手工录入）</summary>
    public decimal? TheoreticalWeight { get; set; }

    [MaxLength(500)]
    public string? PackageRemark { get; set; }

    // ===== 填充组（成品库由主生产批次强制覆写；备料库允许手改） =====

    /// <summary>炉号（两种入库向均允许手工改，需校验炉号登记 + 关联工厂牌号）</summary>
    [MaxLength(100)]
    public string? HeatNo { get; set; }

    [MaxLength(100)]
    public string? PlantGrade { get; set; }

    [MaxLength(100)]
    public string? Specification { get; set; }

    /// <summary>实际规格（无批次快照源，默认空；两种入库向均允许手工录入）</summary>
    [MaxLength(100)]
    public string? ActualSpecification { get; set; }

    [MaxLength(50)]
    public string? ManufacturingStatus { get; set; }

    [MaxLength(100)]
    public string? ManufacturingStatusAppendix { get; set; }

    [MaxLength(20)]
    public string? LengthStatus { get; set; }

    /// <summary>强制提交（跳过炉号校验）</summary>
    public bool ForceSubmit { get; set; }

    /// <summary>数据来源（SCAN=扫码登记，MANUAL=手工登记；编辑时留空按手工处理）</summary>
    public string? DataSource { get; set; }

    public List<CreateFinishedPackagingCutLineRequest> CutLines { get; set; } = new();
}

/// <summary>
/// 新建成品包装定尺明细请求
/// </summary>
public class CreateFinishedPackagingCutLineRequest
{
    public decimal Length { get; set; }
    public int Quantity { get; set; }
}

/// <summary>
/// 更新成品包装请求
/// </summary>
public class UpdateFinishedPackagingRequest : CreateFinishedPackagingRequest
{
}

/// <summary>
/// 生产批号带出数据（新建页选择批号后自动填充 + 定尺长度→项次候选）
/// </summary>
public class FinishedPackagingBatchFillDto
{
    public string ProductionBatchNo { get; set; } = string.Empty;

    /// <summary>按生产批次工单推导的默认入库向（无正式工单 → 备料库，其余 → 成品库）</summary>
    public PackagingDestination PackagingDestination { get; set; }

    // 填充组
    public string? HeatNo { get; set; }

    /// <summary>归属工单号（成品库=生产批次工单，备料库为空）</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>工厂牌号（取自主生产批次，只读；备料库可手改）</summary>
    public string? PlantGrade { get; set; }

    /// <summary>名义规格（取自主生产批次）</summary>
    public string? Specification { get; set; }
    /// <summary>实际规格（无批次快照源，默认空）</summary>
    public string? ActualSpecification { get; set; }
    public string? ManufacturingStatus { get; set; }
    public string? ManufacturingStatusAppendix { get; set; }
    public string? LengthStatus { get; set; }
    /// <summary>最小长度(mm)（取自主生产批次，只读快照）</summary>
    public decimal? MinLength { get; set; }
    /// <summary>最大长度(mm)（取自主生产批次，只读快照）</summary>
    public decimal? MaxLength { get; set; }

    // 理算重量计算参数（前端按米数自动算理论重量用）
    public decimal? Density { get; set; }
    public decimal? OuterDiameter { get; set; }
    public decimal? WallThickness { get; set; }

    /// <summary>本工单的定尺长度候选（仅定尺族有值）</summary>
    public List<FinishedPackagingLengthOptionDto> LengthOptions { get; set; } = new();
}

/// <summary>
/// 定尺长度选项
/// </summary>
public class FinishedPackagingLengthOptionDto
{
    public decimal Length { get; set; }
}

/// <summary>
/// 炉号校验请求（批量新建时逐行传行号 + 炉号）
/// </summary>
public class FinishedPackagingHeatNoCheckRequest
{
    public List<FinishedPackagingHeatNoCheckItem> Rows { get; set; } = new();
}

/// <summary>
/// 炉号校验单行
/// </summary>
public class FinishedPackagingHeatNoCheckItem
{
    /// <summary>行号（前端录入表格行号，从 1 开始）</summary>
    public int RowNo { get; set; }

    /// <summary>炉号（允许空，空即校验不通过）</summary>
    public string? HeatNo { get; set; }

    /// <summary>本行工厂牌号（服务端按主批号覆写后回带，用于比对「关联工厂牌号」）</summary>
    public string? PlantGrade { get; set; }

    /// <summary>主生产批号（服务端据此确定工厂牌号，前端传值仅作兜底）</summary>
    public string? ProductionBatchNo { get; set; }
}

/// <summary>
/// 炉号校验问题行
/// </summary>
public class FinishedPackagingHeatNoIssueDto
{
    public int RowNo { get; set; }
    public string? HeatNo { get; set; }
    public string? PlantGrade { get; set; }
    /// <summary>问题说明（中文）</summary>
    public string Issue { get; set; } = string.Empty;
}

/// <summary>
/// 成品包装打印请求（列 = 页面当前可见列）
/// </summary>
public class FinishedPackagingPrintBatchRequest
{
    public int[] Ids { get; set; } = Array.Empty<int>();
    public List<PrintColumnDef> Columns { get; set; } = new();
}
