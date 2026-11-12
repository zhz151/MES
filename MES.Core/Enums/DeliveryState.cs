namespace MES.Core.Enums;

/// <summary>
/// 交货状态 / 制造状态（同一取值域，业务标签不同）
/// 形状类（U型管、抛光、盘管等）不在此枚举内，归「交态附录」字典。
/// </summary>
public enum DeliveryState
{
    SolutionAnnealedAndPickled,

    Bright,

    Hard,

    SolidSolutionStraightening
}
