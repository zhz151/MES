namespace MES.Core.Enums;

/// <summary>
/// 客户业务类型（二选一：销售 / 加工）。
/// 若同一单位既有销售又有受托加工业务，应分别建立两条客户档案。
/// 「往来信息」（8 组统计）仅对「销售」档案有效，「加工」档案一律不适用（显示「—」）。
/// </summary>
public enum CustomerBusinessType
{
    /// <summary>
    /// 销售（参与销售订单往来统计）
    /// </summary>
    Sales,

    /// <summary>
    /// 加工（受托加工/来料加工，仅登记，不参与往来统计）
    /// </summary>
    Processing
}
