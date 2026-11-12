namespace MES.Core.Enums;

/// <summary>
/// 壁厚类型（由壁厚上/下偏差自动推导，不手工录入）
/// </summary>
public enum WallThicknessType
{
    /// <summary>
    /// 均——上、下偏差均非 0，或两者均为 0
    /// </summary>
    Bilateral,

    /// <summary>
    /// 正——下偏差为 0 且上偏差非 0（仅正公差）
    /// </summary>
    Positive,

    /// <summary>
    /// 负——上偏差为 0 且下偏差非 0（仅负公差）
    /// </summary>
    Negative
}
