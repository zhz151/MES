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
    /// 对外加工（来料来源=受托加工库台账来料区，出库为「对外料投产」）
    /// </summary>
    EntrustedProcessing = 2
}
