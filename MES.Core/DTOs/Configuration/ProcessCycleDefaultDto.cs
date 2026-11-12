namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 默认工艺周期（「周期-默认天数」页，单行配置）。
/// 2026-11-04 自全局参数 DefaultValue 类目拆出。
/// </summary>
public class ProcessCycleDefaultDto
{
    public int Id { get; set; }

    /// <summary>库存使用默认工艺周期（天）</summary>
    public int StandardCycle { get; set; } = 3;

    /// <summary>库料改制 / 无标准工时时兜底的默认工艺周期（天）</summary>
    public int DefaultProcessCycle { get; set; } = 22;

    /// <summary>原料锁定节点的缓冲天数（原全局参数 WorkOrderDays.BufferDays）</summary>
    public int BufferDays { get; set; } = 1;

    /// <summary>成品检验节点的固定天数（原全局参数 WorkOrderDays.InspectionFixedDays）</summary>
    public int InspectionFixedDays { get; set; } = 1;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    public DateTime? UpdatedTime { get; set; }
}
