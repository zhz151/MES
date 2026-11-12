namespace MES.Core.Enums;

/// <summary>
/// 数量均衡 =（实时理论次成支 + 实时理论成品支）÷ 投料理论成品支 的范围判定。
/// Normal = 正常（比值在配置的上下限内，默认 92%~108%）
/// Doubt  = 疑问（比值超出上下限）
/// </summary>
public enum BatchQuantityBalanceStatus
{
    Normal,
    Doubt
}
