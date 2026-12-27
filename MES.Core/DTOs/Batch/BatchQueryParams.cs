using MES.Core.Models;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 批次查询参数
/// </summary>
public class BatchQueryParams : QueryParams
{
    /// <summary>
    /// 工单号筛选
    /// </summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>
    /// 状态筛选
    /// </summary>
    public string? Status { get; set; }

    /// <summary>
    /// 挂牌号筛选
    /// </summary>
    public string? TagNo { get; set; }

    /// <summary>
    /// 生产批号筛选
    /// </summary>
    public string? ProductionBatchNo { get; set; }

    /// <summary>
    /// 订单号筛选
    /// </summary>
    public string? SalesOrderNo { get; set; }

    /// <summary>
    /// 开卡日期范围起始（参数名沿用 StartDateFrom，2026-12-27 起语义为 OpeningDate）
    /// </summary>
    public DateTime? StartDateFrom { get; set; }

    /// <summary>
    /// 开卡日期范围结束（参数名沿用 StartDateTo，2026-12-27 起语义为 OpeningDate）
    /// </summary>
    public DateTime? StartDateTo { get; set; }
}
