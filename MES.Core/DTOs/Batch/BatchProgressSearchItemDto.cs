namespace MES.Core.DTOs.Batch;

/// <summary>
/// 首页「生产批次进度查询」卡的候选搜索结果（按生产批号归一化后模糊匹配）。
/// 归一化 = 去空格、去连字符、忽略大小写（不猜编号规则）。
/// </summary>
public class BatchProgressSearchItemDto
{
    /// <summary>批次 Id</summary>
    public int Id { get; set; }

    /// <summary>生产批号</summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>工单号</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>创建时间</summary>
    public DateTimeOffset? CreatedTime { get; set; }

    /// <summary>是否精确命中（归一化后与关键字相等；前端据此直接渲染进度卡）</summary>
    public bool IsExactMatch { get; set; }
}
