namespace MES.Core.DTOs.WorkOrder;

/// <summary>
/// 一键生成全部待生成工单的结果（逐单明细）
/// </summary>
public class BatchGeneratePendingResultDto
{
    /// <summary>待生成订单总数</summary>
    public int TotalCount { get; set; }

    /// <summary>生成成功订单数</summary>
    public int SuccessCount { get; set; }

    /// <summary>生成失败订单数</summary>
    public int FailCount { get; set; }

    /// <summary>逐单生成明细</summary>
    public List<BatchGeneratePendingItemDto> Items { get; set; } = new();
}

/// <summary>
/// 单个订单的一键生成结果
/// </summary>
public class BatchGeneratePendingItemDto
{
    /// <summary>源订单号</summary>
    public string SalesOrderNo { get; set; } = string.Empty;

    /// <summary>是否生成成功</summary>
    public bool Success { get; set; }

    /// <summary>本次生成的工单号列表</summary>
    public List<string> WorkOrderNos { get; set; } = new();

    /// <summary>失败原因（成功时为空）</summary>
    public string? ErrorMessage { get; set; }
}
