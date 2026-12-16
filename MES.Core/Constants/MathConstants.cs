namespace MES.Core.Constants;

/// <summary>
/// 数学常量统一出口（避免各处各自写 3.1416 / Math.PI 导致口径分叉）。
/// 钢管理算重量行业口径统一取 π ≈ 3.1416。
/// </summary>
public static class MathConstants
{
    /// <summary>圆周率（行业理算口径 3.1416）</summary>
    public const decimal Pi = 3.1416m;
}
