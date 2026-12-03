namespace MES.Core.Enums;

/// <summary>
/// 批次投料类型
/// </summary>
public enum BatchInputType
{
    /// <summary>
    /// 仓库投料
    /// </summary>
    Warehouse = 0,

    /// <summary>
    /// 编号拆分
    /// </summary>
    SplitFromNumber = 1,

    /// <summary>
    /// 对外加工（来料来源=对外加工台账原料区，出库为对外加工原料生产出库）
    /// </summary>
    EntrustedProcessing = 2
}
