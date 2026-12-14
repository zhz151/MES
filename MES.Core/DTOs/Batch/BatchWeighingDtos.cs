using System.ComponentModel.DataAnnotations;

namespace MES.Core.DTOs.Batch;

// ========== 轧拉坯称重（BatchWeighing）==========

/// <summary>
/// 轧拉坯称重DTO（列表展示）
/// <para>
/// 「生产模式 / 规格」= 称重时用户选定的、刚刚完成的生产模式（快照 <c>WeighProcessName</c>/<c>WeighProcessSpec</c>）；
/// 「下生产模式 / 下模式规格」= 所选模式之后第一个含变形工段的生产模式（快照 <c>ProcessName</c>/<c>ManufacturingSpec</c>），
/// 记录仍挂在它上面，生产记录页「加工重量自动填充」链路按此对齐。
/// </para>
/// </summary>
public class BatchWeighingDto
{
    /// <summary>记录ID</summary>
    public int Id { get; set; }
    /// <summary>关联生产批次ID</summary>
    public int ProductionBatchId { get; set; }
    /// <summary>关联生产模式ID（下生产模式，即坯料接下来要进入的变形生产模式）</summary>
    public int ProcessGroupId { get; set; }

    /// <summary>生产批号（从批次导航属性投影）</summary>
    public string ProductionBatchNo { get; set; } = null!;
    /// <summary>工单号（从批次导航属性投影）</summary>
    public string? WorkOrderNo { get; set; }
    /// <summary>订单号（从批次导航属性投影）</summary>
    public string? SalesOrderNo { get; set; }

    /// <summary>生产模式名称（称重时选定的、刚完成的生产模式，快照）</summary>
    public string? WeighProcessName { get; set; }
    /// <summary>生产模式规格（称重时选定生产模式的制造规格，快照）</summary>
    public string? WeighProcessSpec { get; set; }

    /// <summary>下生产模式名称（坯料接下来要进入的变形生产模式，从ProcessGroup冗余）</summary>
    public string ProcessName { get; set; } = null!;
    /// <summary>下生产模式规格（从ProcessGroup冗余）</summary>
    public string? ManufacturingSpec { get; set; }
    /// <summary>下生产模式执行序号</summary>
    public int SequenceNumber { get; set; }
    /// <summary>下生产模式内的变形工段（中文显示名，仅提示用）</summary>
    public List<string> DeformationSections { get; set; } = new();

    /// <summary>坯料支数（人工点支数）</summary>
    public int Quantity { get; set; }
    /// <summary>坯料重量(kg)</summary>
    public decimal Weight { get; set; }
    /// <summary>理论单重(kg) = 本次称重重量 ÷ 本次点支数（均为实测值，派生不落库）</summary>
    public decimal? UnitWeight => Quantity > 0 ? Weight / Quantity : null;
    /// <summary>称重日期</summary>
    public DateTime WeighDate { get; set; }
    /// <summary>称重人</summary>
    public string? WeighMan { get; set; }

    /// <summary>挂牌号</summary>
    public string? TagNo { get; set; }
    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }
    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>附加照片张数</summary>
    public int AttachmentCount { get; set; }

    /// <summary>数据来源（SCAN=扫码登记，MANUAL=手工登记；空值按手工处理）</summary>
    public string? DataSource { get; set; }

    /// <summary>创建时间</summary>
    public DateTimeOffset CreatedTime { get; set; }
    /// <summary>更新时间</summary>
    public DateTimeOffset UpdatedTime { get; set; }
}

/// <summary>
/// 创建轧拉坯称重请求（单条；批量走 <see cref="CreateBatchWeighingsRequest"/>）
/// </summary>
public class CreateBatchWeighingRequest
{
    [Required(ErrorMessage = "生产批号不能为空")]
    [MaxLength(50)]
    public string ProductionBatchNo { get; set; } = string.Empty;

    /// <summary>称重的生产模式ID（下拉选择「刚完成的那个模式」，服务端据此推导下生产模式并回填全部冗余字段）</summary>
    [Range(1, int.MaxValue, ErrorMessage = "请选择生产模式")]
    public int WeighProcessGroupId { get; set; }

    /// <summary>坯料支数（人工点支数）</summary>
    [Range(1, int.MaxValue, ErrorMessage = "坯料支数必须大于 0")]
    public int Quantity { get; set; }

    /// <summary>坯料重量(kg)</summary>
    [Range(typeof(decimal), "0.001", "999999999", ErrorMessage = "坯料重量必须大于 0")]
    public decimal Weight { get; set; }

    /// <summary>称重日期</summary>
    public DateTime WeighDate { get; set; }

    [MaxLength(50)]
    public string? WeighMan { get; set; }

    [MaxLength(50)]
    public string? TagNo { get; set; }

    [MaxLength(50)]
    public string? PlantGrade { get; set; }

    [MaxLength(500)]
    public string? Remark { get; set; }

    /// <summary>数据来源（SCAN=扫码登记，MANUAL=手工登记）</summary>
    public string? DataSource { get; set; }
}

/// <summary>
/// 批量创建轧拉坯称重请求（列表式录入页一次提交多行）
/// </summary>
public class CreateBatchWeighingsRequest
{
    public List<CreateBatchWeighingRequest> Items { get; set; } = new();
}

/// <summary>
/// 更新轧拉坯称重请求（内联编辑）
/// </summary>
public class UpdateBatchWeighingRequest
{
    /// <summary>坯料支数（人工点支数）</summary>
    [Range(1, int.MaxValue, ErrorMessage = "坯料支数必须大于 0")]
    public int Quantity { get; set; }

    /// <summary>坯料重量(kg)</summary>
    [Range(typeof(decimal), "0.001", "999999999", ErrorMessage = "坯料重量必须大于 0")]
    public decimal Weight { get; set; }

    public DateTime? WeighDate { get; set; }

    [MaxLength(50)]
    public string? WeighMan { get; set; }

    [MaxLength(500)]
    public string? Remark { get; set; }

    /// <summary>数据来源（SCAN=扫码登记，MANUAL=手工登记；编辑时留空按手工处理）</summary>
    public string? DataSource { get; set; }
}

/// <summary>
/// 轧拉坯称重「生产模式」下拉选项（新建/编辑页按生产批号联动）
/// </summary>
public class BatchWeighingProcessGroupOptionDto
{
    /// <summary>生产模式ID（= 称重时选定的、刚完成的那个模式）</summary>
    public int ProcessGroupId { get; set; }
    /// <summary>生产模式名称</summary>
    public string ProcessName { get; set; } = null!;
    /// <summary>生产模式制造规格</summary>
    public string? ManufacturingSpec { get; set; }
    /// <summary>执行序号</summary>
    public int SequenceNumber { get; set; }

    /// <summary>下生产模式ID（所选模式之后第一个含变形工段的生产模式；null = 之后无变形工段，不可称重）</summary>
    public int? NextProcessGroupId { get; set; }
    /// <summary>下生产模式名称</summary>
    public string? NextProcessName { get; set; }
    /// <summary>下生产模式规格</summary>
    public string? NextManufacturingSpec { get; set; }

    /// <summary>该生产模式今天是否已有称重记录（新建时置灰提示；跨天可继续录入）</summary>
    public bool HasWeighing { get; set; }
}

/// <summary>
/// 轧拉坯称重新建页「按生产批号联动」的批次信息（B 组填充数据一次取全）
/// </summary>
public class BatchWeighingBatchInfoDto
{
    public int ProductionBatchId { get; set; }
    public string ProductionBatchNo { get; set; } = null!;
    public string? WorkOrderNo { get; set; }
    public string? SalesOrderNo { get; set; }
    public string? PlantGrade { get; set; }
    public string? TagNo { get; set; }
    /// <summary>批次成品规格</summary>
    public string? Specification { get; set; }
    /// <summary>可选生产模式（该批次全部生产模式，按执行序号）</summary>
    public List<BatchWeighingProcessGroupOptionDto> ProcessGroups { get; set; } = new();
}

/// <summary>
/// 轧拉坯称重照片附件
/// </summary>
public class BatchWeighingAttachmentDto
{
    public int Id { get; set; }
    public string FileName { get; set; } = null!;
    public string ContentType { get; set; } = null!;
    public long SizeBytes { get; set; }
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
}
