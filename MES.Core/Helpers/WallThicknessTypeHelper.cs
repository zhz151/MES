using MES.Core.Enums;

namespace MES.Core.Helpers;

/// <summary>
/// 「壁厚类型」推导共享 helper。
/// 供 OrderService（订单项次新建/编辑）与 DataImportService（数据工具导入）共用，
/// 保证两条写入路径口径完全一致（派生字段单源，杜绝漂移）。
/// 规则：下偏差为 0 且上偏差非 0 → 正；上偏差为 0 且下偏差非 0 → 负；
/// 其余（含两者均为 0、两者均非 0）→ 均。
/// </summary>
public static class WallThicknessTypeHelper
{
    public static WallThicknessType Compute(decimal wallThicknessNegative, decimal wallThicknessPositive)
    {
        if (wallThicknessNegative == 0m && wallThicknessPositive != 0m)
            return WallThicknessType.Positive;

        if (wallThicknessPositive == 0m && wallThicknessNegative != 0m)
            return WallThicknessType.Negative;

        return WallThicknessType.Bilateral;
    }
}
