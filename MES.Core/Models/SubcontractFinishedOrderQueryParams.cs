namespace MES.Core.Models;

/// <summary>
/// 委外制成品单分页查询参数
/// </summary>
public class SubcontractFinishedOrderQueryParams : QueryParams
{
    /// <summary>状态筛选（Sent/PartialReturned/Completed/OverReceived）</summary>
    public string? Status { get; set; }

    /// <summary>下单日期起</summary>
    public DateTime? DateFrom { get; set; }

    /// <summary>下单日期止</summary>
    public DateTime? DateTo { get; set; }
}
