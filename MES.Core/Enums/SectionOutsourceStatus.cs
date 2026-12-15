namespace MES.Core.Enums;

/// <summary>
/// 工段委外状态
/// </summary>
public enum SectionOutsourceStatus
{
    /// <summary>
    /// 待回收
    /// </summary>
    PendingRecovery = 0,

    /// <summary>
    /// 已回收
    /// </summary>
    Recovered = 1,

    /// <summary>
    /// 部分回收（已登记回收但累计重量未达回收阈值；含厂内委外）
    /// </summary>
    PartialRecovery = 2,

    /// <summary>
    /// 厂内委外（厂内虚拟发外状态，允许登记回收，未回收时显示此状态）
    /// </summary>
    Virtual = 3
}
