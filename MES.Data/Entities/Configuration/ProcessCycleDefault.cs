namespace MES.Data.Entities.Configuration;

/// <summary>
/// 默认工艺周期 —— 「周期」域参数表单行配置（现场可按实际状况配置）。
/// 2026-11-04 自全局参数（ConfigParameters 的 DefaultValue 类目）拆出：
/// 同类的 BatchMaxSequence（生产批号序号上限）属编号规则，仍留在全局参数。
/// </summary>
public class ProcessCycleDefault : BaseEntity
{
    /// <summary>库存使用默认工艺周期（天）—— 原全局参数 StandardCycle</summary>
    public int StandardCycle { get; set; }

    /// <summary>库料改制 / 无标准工时时兜底的默认工艺周期（天）—— 原全局参数 DefaultProcessCycle</summary>
    public int DefaultProcessCycle { get; set; }

    /// <summary>原料锁定节点的缓冲天数 —— 原全局参数 WorkOrderDays.BufferDays（2026-11-04 并入本表）</summary>
    public int BufferDays { get; set; } = 1;

    /// <summary>成品检验节点的固定天数 —— 原全局参数 WorkOrderDays.InspectionFixedDays（2026-11-04 并入本表）</summary>
    public int InspectionFixedDays { get; set; } = 1;

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
