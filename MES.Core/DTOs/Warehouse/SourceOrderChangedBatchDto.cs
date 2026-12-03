using MES.Core.Enums;

namespace MES.Core.DTOs.Warehouse;

/// <summary>
/// 来源单号关联工单号已变更的入库批次信息（实时扫描）
/// </summary>
public class SourceOrderChangedBatchDto
{
    /// <summary>批次ID</summary>
    public int BatchId { get; set; }

    /// <summary>仓库批次号</summary>
    public string InventoryBatchNo { get; set; } = null!;

    /// <summary>来源单号（采购单号/委外单号）</summary>
    public string SourceOrderNo { get; set; } = null!;

    /// <summary>委外序号（委外来源时为明细序号，采购来源为空）</summary>
    public int? SourceOrderSequence { get; set; }

    /// <summary>来源单当前关联的工单号（期望值：已变更时为来源单当前工单号；已取消时为批次上残留的旧工单号，供提示展示）</summary>
    public string ExpectedWorkOrderNo { get; set; } = null!;

    /// <summary>是否为「工单已取消」（来源单已清空工单号且该工单已被删除）；false=「工单已变更」</summary>
    public bool IsCancelled { get; set; }

    /// <summary>来源单当前未关联工单（工单号为空），但入库批仍填写了工单号（且该工单在工单管理中仍存在）</summary>
    public bool IsWorkOrderNotLinkedInSource { get; set; }

    /// <summary>来源单号（采购单/委外单）在物料管理中已不存在（孤儿入库批）</summary>
    public bool IsSourceOrderMissing { get; set; }

    /// <summary>是否为「物料类别与来源单不一致」（比较前经 <c>NormalizeCategory</c> 归一大类）</summary>
    public bool IsMaterialCategoryMismatch { get; set; }

    /// <summary>
    /// 来源单的物料类别（<c>MaterialForm</c> 枚举名，不一致时用于提示）。
    /// 取自采购单 / 委外明细的 <c>MaterialCategory</c>。
    /// </summary>
    public MaterialForm? ExpectedMaterialCategory { get; set; }

    /// <summary>
    /// 入库批当前的物料类别（<c>MaterialForm</c> 枚举名，不一致时用于提示）。
    /// 2026-11-16 阶段 6 起库存批次不再存该列，此值由三维（形态/质量等级/产生方式）的形态一维给出。
    /// </summary>
    public MaterialForm? ActualMaterialCategory { get; set; }
}
