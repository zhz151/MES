using MES.Core.Enums;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 生产记录-定尺明细「跨生产批号」列表 DTO。
/// <para>
/// 一行 = 一条定尺切割明细（<c>ProductionRecordCutLine</c>）+ 其父记录上下文（执行日期/工段/操作人等）。
/// 供独立只读页面按批号/工单/订单/生产模式/长度等维度跨批次查看与筛选。
/// </para>
/// </summary>
public class ProductionRecordCutLineListDto
{
    /// <summary>定尺明细行ID</summary>
    public int Id { get; set; }

    /// <summary>所属生产记录ID</summary>
    public int ProductionRecordId { get; set; }

    /// <summary>所属生产批次ID</summary>
    public int ProductionBatchId { get; set; }

    // ========== 生产信息（子表冗余快照 / 父表） ==========

    /// <summary>生产批号</summary>
    public string? ProductionBatchNo { get; set; }

    /// <summary>工单号</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>订单号</summary>
    public string? SalesOrderNo { get; set; }

    /// <summary>生产模式ID</summary>
    public int ProcessGroupId { get; set; }

    /// <summary>生产模式名称</summary>
    public string? ProcessName { get; set; }

    /// <summary>制造规格</summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }

    /// <summary>挂牌号</summary>
    public string? TagNo { get; set; }

    /// <summary>产类（荒管/在制/成品）</summary>
    public string? ProductStatus { get; set; }

    // ========== 执行信息（父记录） ==========

    /// <summary>工段名称</summary>
    public string? SectionName { get; set; }

    /// <summary>执行序号</summary>
    public int SequenceNumber { get; set; }

    /// <summary>执行日期</summary>
    public DateTime ExecDate { get; set; }

    /// <summary>班次</summary>
    public ShiftType? Shift { get; set; }

    /// <summary>设备名称</summary>
    public string? EquipmentName { get; set; }

    /// <summary>操作人</summary>
    public string? Operator { get; set; }

    /// <summary>加工支数（父记录）</summary>
    public int? Quantity { get; set; }

    /// <summary>加工重量(kg)（父记录）</summary>
    public decimal? Weight { get; set; }

    // ========== 定尺明细（子表） ==========

    /// <summary>成品切割长度(mm)</summary>
    public decimal FinishedCutLength { get; set; }

    /// <summary>切后支数</summary>
    public int? PostCutQuantity { get; set; }

    /// <summary>是否预成切</summary>
    public bool? IsPreCut { get; set; }

    /// <summary>行序（组内录入顺序，从 1 开始）</summary>
    public int SortOrder { get; set; }

    /// <summary>行备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    public DateTimeOffset CreatedTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTimeOffset UpdatedTime { get; set; }
}
