namespace MES.Core.Models;

/// <summary>
/// 对外加工台账查询参数（一张台账表，按库区/客户/受托加工单筛选）。
/// 入库日期范围复用基类 <see cref="QueryParams.InboundDateFrom"/>/<see cref="QueryParams.InboundDateTo"/>。
/// </summary>
public class EntrustedInventoryQueryParams : QueryParams
{
    /// <summary>库区（Raw/Finished；null=不限）</summary>
    public string? Stage { get; set; }

    /// <summary>委托客户Id（null=不限）</summary>
    public int? CustomerId { get; set; }

    /// <summary>受托加工单号（null=不限）</summary>
    public string? OrderNo { get; set; }

    /// <summary>生产批号（null=不限）</summary>
    public string? ProcessingBatchNo { get; set; }

    /// <summary>仅看有结余（剩余支数或重量 &gt; 0）</summary>
    public bool? HasRemaining { get; set; }
}

/// <summary>
/// 对外加工出库记录查询参数（原料生产出库 / 成品交付出库，按库区/类型/加工单号/出库日期筛选）。
/// </summary>
public class EntrustedOutboundQueryParams : QueryParams
{
    /// <summary>库区（Raw/Finished；null=不限）</summary>
    public string? Stage { get; set; }

    /// <summary>出库类型（RawIssue/FinishedDeliver；null=不限）</summary>
    public string? OutboundType { get; set; }

    /// <summary>受托加工单号（null=不限）</summary>
    public string? OrderNo { get; set; }

    /// <summary>出库日期范围-开始</summary>
    public DateTime? OutboundDateFrom { get; set; }

    /// <summary>出库日期范围-结束（闭区间含结束日）</summary>
    public DateTime? OutboundDateTo { get; set; }
}
