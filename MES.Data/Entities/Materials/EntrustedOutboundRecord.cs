using MES.Core.Enums;

namespace MES.Data.Entities.Materials;

/// <summary>
/// 对外加工出库记录（独立实体，与内部 <c>OutboundRecord</c> 隔离）。
/// <para>
/// 两类：<c>RawIssue</c>=对外原料生产出库（来料区来料领出投入生产）、
/// <c>FinishedDeliver</c>=对外成品交付出库（成品区产出交付客户）。
/// 一条出库记录由生产批次投料明细（<c>ProductionBatchInventory.EntrustedOutboundRecordId</c>）反向引用，
/// 实现出库记录 → 投料明细的一对一消耗跟踪（镜像内部出库模型）。
/// </para>
/// </summary>
public class EntrustedOutboundRecord : BaseEntity
{
    /// <summary>
    /// 关联对外加工库台账批次ID（来料区记录为来料出库、成品区记录为成品交付）
    /// </summary>
    public int EntrustedInventoryBatchId { get; set; }

    /// <summary>
    /// 出库类型
    /// </summary>
    public EntrustedOutboundType OutboundType { get; set; }

    /// <summary>
    /// JG 加工单号（对账冗余快照）
    /// </summary>
    public string OrderNo { get; set; } = null!;

    /// <summary>
    /// 出库支数
    /// </summary>
    public int OutboundQuantity { get; set; }

    /// <summary>
    /// 出库重量(kg)
    /// </summary>
    public decimal OutboundWeight { get; set; }

    /// <summary>
    /// 出库日期
    /// </summary>
    public DateTime OutboundDate { get; set; }

    /// <summary>
    /// 操作人
    /// </summary>
    public string? OperatorName { get; set; }

    /// <summary>
    /// 备注
    /// </summary>
    public string? Remark { get; set; }

    // ========== 导航属性 ==========

    /// <summary>
    /// 关联台账批次
    /// </summary>
    public EntrustedInventoryBatch EntrustedInventoryBatch { get; set; } = null!;
}
