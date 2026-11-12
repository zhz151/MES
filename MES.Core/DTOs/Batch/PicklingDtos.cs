using System.ComponentModel.DataAnnotations;

using MES.Core.DTOs.Shared;
using MES.Core.Enums;
using MES.Core.Helpers;
namespace MES.Core.DTOs.Batch;

// ========== 入缸记录（PicklingInRecord）==========

/// <summary>
/// 去油/酸洗入缸记录DTO（用于列表展示）
/// </summary>
public class PicklingInRecordDto
{
    public int Id { get; set; }
    public int ProductionBatchId { get; set; }
    public int ProcessGroupId { get; set; }

    /// <summary>批次号（冗余自 ProductionBatch）</summary>
    public string ProductionBatchNo { get; set; } = null!;
    /// <summary>工单号（从批次导航属性投影）</summary>
    public string? WorkOrderNo { get; set; }
    /// <summary>订单号（从批次导航属性投影）</summary>
    public string? SalesOrderNo { get; set; }
    /// <summary>生产模式名称</summary>
    public string ProcessName { get; set; } = null!;
    /// <summary>制造规格</summary>
    public string? ManufacturingSpec { get; set; }
    /// <summary>工段名称（去油/酸洗）</summary>
    public string SectionName { get; set; } = null!;
    /// <summary>执行序号</summary>
    public int SequenceNumber { get; set; }

    /// <summary>入缸日期</summary>
    public DateTime InDate { get; set; }
    /// <summary>状态（Soaking=浸泡中, Completed=已完工）</summary>
    public PicklingStatus Status { get; set; }

    /// <summary>设备名称</summary>
    public string? EquipmentName { get; set; }
    /// <summary>操作人</summary>
    public string? Operator { get; set; }
    /// <summary>班次</summary>
    public ShiftType? Shift { get; set; }
    /// <summary>加工数量（支数）</summary>
    public int? Quantity { get; set; }
    /// <summary>加工重量(kg)</summary>
    public decimal? Weight { get; set; }
    /// <summary>产类（荒管/在制/成品）</summary>
    public string? ProductStatus { get; set; }

    public string? TagNo { get; set; }
    public string? PlantGrade { get; set; }
    public string? Remark { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }

    // ========== 完工汇总 ==========
    /// <summary>完工日期</summary>
    public DateTime? CompleteDate { get; set; }
    /// <summary>完工班次（出缸时登记的，区别于入缸班次）</summary>
    public ShiftType? CompleteShift { get; set; }
    /// <summary>完工操作人（出缸时登记的，区别于入缸操作人）</summary>
    public string? CompleteOperator { get; set; }

    /// <summary>数据来源（记录创建/入缸环节）：SCAN=扫码登记，MANUAL=手工登记</summary>
    public string? DataSource { get; set; }
    /// <summary>完工（出缸）数据来源：SCAN=扫码登记，MANUAL=手工登记，未完工为 null</summary>
    public string? CompletedDataSource { get; set; }
}

/// <summary>
/// 创建入缸记录请求（使用 ProductionBatchNo 替代 ProductionBatchId）
/// </summary>
public class CreatePicklingInRecordRequest
{
    [Required(ErrorMessage = "生产批号不能为空")]
    [MaxLength(50)]
    public string ProductionBatchNo { get; set; } = string.Empty;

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

    /// <summary>执行序号（0=由系统自动从生产模式解析）</summary>
    public int SequenceNumber { get; set; }

    [Required(ErrorMessage = "入缸日期不能为空")]
    public DateTime InDate { get; set; }

    /// <summary>设备名称</summary>
    [MaxLength(100)]
    public string? EquipmentName { get; set; }
    /// <summary>操作人</summary>
    [MaxLength(100)]
    public string? Operator { get; set; }
    /// <summary>班次</summary>
    public ShiftType? Shift { get; set; }
    /// <summary>加工数量（支数）</summary>
    public int? Quantity { get; set; }
    /// <summary>加工重量(kg)</summary>
    public decimal? Weight { get; set; }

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
/// 更新入缸记录请求（内联编辑）
/// </summary>
public class UpdatePicklingInRecordRequest
{
    public DateTime? InDate { get; set; }
    [MaxLength(100)]
    public string? EquipmentName { get; set; }
    [MaxLength(100)]
    public string? Operator { get; set; }
    public ShiftType? Shift { get; set; }
    public int? Quantity { get; set; }
    public decimal? Weight { get; set; }

    [MaxLength(500)]
    public string? Remark { get; set; }
}

// ========== 完工记录（PicklingOutRecord）==========

/// <summary>
/// 去油/酸洗完工记录DTO
/// </summary>
public class PicklingOutRecordDto
{
    public int Id { get; set; }
    public int PicklingInRecordId { get; set; }
    public DateTime CompleteDate { get; set; }
    public string? Remark { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }

    // ========== 冗余字段（与实体字段对齐）==========
    public int ProductionBatchId { get; set; }
    public string? ProductionBatchNo { get; set; }
    public string? ProcessName { get; set; }
    public string? ManufacturingSpec { get; set; }
    public string SectionName { get; set; } = null!;
    public string? TagNo { get; set; }
    public string? PlantGrade { get; set; }
    public string? EquipmentName { get; set; }
    public string? Operator { get; set; }
    public ShiftType? Shift { get; set; }
    public int? Quantity { get; set; }
    public decimal? Weight { get; set; }
    public string? ProductStatus { get; set; }

    /// <summary>完工（出缸）数据来源：SCAN=扫码登记，MANUAL=手工登记</summary>
    public string? CompletedDataSource { get; set; }
}

/// <summary>
/// 创建完工记录请求
/// </summary>
public class CreatePicklingOutRecordRequest
{
    [Required(ErrorMessage = "关联入缸记录ID不能为空")]
    public int PicklingInRecordId { get; set; }

    [Required(ErrorMessage = "完工日期不能为空")]
    public DateTime CompleteDate { get; set; }

    [MaxLength(500)]
    public string? Remark { get; set; }

    /// <summary>完工班次（出缸时登记，区别于入缸班次）</summary>
    public ShiftType? Shift { get; set; }

    /// <summary>完工操作人（出缸时登记，区别于入缸操作人）</summary>
    [MaxLength(100)]
    public string? Operator { get; set; }

    /// <summary>出缸数据来源：SCAN=扫码登记，MANUAL=手工登记（留空由服务端按 MANUAL 兜底）</summary>
    [MaxLength(10)]
    public string? DataSource { get; set; }
}

/// <summary>
/// 更新完工记录请求
/// </summary>
public class UpdatePicklingOutRecordRequest
{
    public DateTime? CompleteDate { get; set; }

    [MaxLength(500)]
    public string? Remark { get; set; }

    /// <summary>完工班次</summary>
    public ShiftType? Shift { get; set; }

    /// <summary>完工操作人</summary>
    [MaxLength(100)]
    public string? Operator { get; set; }
}

// ========== 打印相关 ==========

// ========== 入缸记录打印 ==========

/// <summary>
/// 入缸记录打印已选请求
/// </summary>
public class PicklingInRecordPrintBatchRequest
{
    [Required(ErrorMessage = "请选择要打印的记录")]
    public int[] Ids { get; set; } = Array.Empty<int>();
    public List<PrintColumnDef> Columns { get; set; } = new();
}

// ========== 完工记录打印 ==========

/// <summary>
/// 完工记录打印已选请求
/// </summary>
public class PicklingOutRecordPrintBatchRequest
{
    [Required(ErrorMessage = "请选择要打印的记录")]
    public int[] Ids { get; set; } = Array.Empty<int>();
    public List<PrintColumnDef> Columns { get; set; } = new();
}
