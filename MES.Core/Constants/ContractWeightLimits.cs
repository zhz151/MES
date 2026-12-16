using System.Collections.Generic;

namespace MES.Core.Constants;

/// <summary>
/// 合同重量验证上下限（配置表 ContractWeight：LowerBound / UpperBound，默认 0.94 / 1.06）。
/// 后端 OrderService 直接读配置表；前端 OrderCreate / OrderDetail 由 DisplayMapPreloader 注入静态快照。
/// </summary>
public static class ContractWeightLimits
{
    public const string Category = "ContractWeight";
    public const string LowerBoundKey = "LowerBound";
    public const string UpperBoundKey = "UpperBound";
    public const decimal DefaultLowerBound = 0.94m;
    public const decimal DefaultUpperBound = 1.06m;

    public static decimal LowerBound { get; private set; } = DefaultLowerBound;
    public static decimal UpperBound { get; private set; } = DefaultUpperBound;

    public static void ApplyConfig(IReadOnlyDictionary<string, decimal>? map)
    {
        LowerBound = map != null && map.TryGetValue(LowerBoundKey, out var lo) && lo > 0 ? lo : DefaultLowerBound;
        UpperBound = map != null && map.TryGetValue(UpperBoundKey, out var hi) && hi > 0 ? hi : DefaultUpperBound;
    }
}
