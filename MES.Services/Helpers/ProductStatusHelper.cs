using MES.Core.Constants;
using MES.Data.Entities.Batch;

namespace MES.Services.Helpers;

/// <summary>
/// 产类计算帮助类，统一"生产记录""去油酸洗""工单委外""过程检验"的 ProductStatus 计算逻辑。
/// 返回值为稳定英文 Key（<see cref="ProductStatuses"/> 常量），显示层经映射转中文。
/// </summary>
public static class ProductStatusHelper
{
    /// <summary>
    /// 计算产类（荒管/在制/成品，返回英文 Key）
    /// </summary>
    /// <param name="processName">当前生产模式名</param>
    /// <param name="manufacturingSpec">制造规格</param>
    /// <param name="batchManufacturingItem">批次制造物品与订单匹配结果</param>
    /// <param name="processGroups">批次生产模式列表</param>
    /// <param name="finishedSpec">成品规格（= 批次 Specification）。成品判定标准：制造规格 == 成品规格。</param>
    public static string Calculate(
        string processName,
        string? manufacturingSpec,
        OrderMatch? batchManufacturingItem,
        List<ProcessGroup> processGroups,
        string? finishedSpec = null)
    {
        // 确定最后一个生产模式名（仅供"在制检→荒管"判定使用）
        var lastProcessName = processGroups
            .OrderByDescending(pg => pg.SequenceNumber)
            .Select(pg => pg.ProcessName)
            .FirstOrDefault();

        // 成品（优先级最高）：制造规格 == 成品规格 且 制造物品含"成品"含义
        // 注意：此检查必须在荒管检查之前。
        // 成品生产模式 = ManufacturingSpec == 成品规格 的生产模式（可能多个，含"附加成检"），不再按 SequenceNumber 最大判定
        if (finishedSpec != null && string.Equals(manufacturingSpec, finishedSpec, StringComparison.OrdinalIgnoreCase)
            && IsFinishedManufacturingItem(batchManufacturingItem))
            return ProductStatuses.Finished;

        // 荒管：生产模式名称为"荒管处理"
        if (ProcessKeys.IsMode(processName, ProcessKeys.RoughTubeProcessing))
            return ProductStatuses.RoughTube;

        // 荒管：生产模式名称为"在制检"，非末道生产模式，且批次有荒管处理生产模式，规格匹配
        // 注意：末道生产模式绝不可能是"荒管"（规则3），所以必须排除 lastProcessName
        if (ProcessKeys.IsMode(processName, ProcessKeys.InProcessRepair)
            && !ProcessKeys.IsSameMode(processName, lastProcessName))
        {
            var hasRoughTube = processGroups.Any(pg => ProcessKeys.IsMode(pg.ProcessName, ProcessKeys.RoughTubeProcessing));
            if (hasRoughTube)
            {
                var roughTubeSpec = processGroups
                    .Where(pg => ProcessKeys.IsMode(pg.ProcessName, ProcessKeys.RoughTubeProcessing))
                    .Select(pg => pg.ManufacturingSpec)
                    .FirstOrDefault();
                if (roughTubeSpec != null && manufacturingSpec == roughTubeSpec)
                    return ProductStatuses.RoughTube;
            }
        }

        // 默认：在制
        return ProductStatuses.InProgress;
    }

    /// <summary>
    /// 判断制造物品是否属于"成品"类别（OrderMatch 三档均为成品：备料 / 订单成品 / 临界成品）。
    /// </summary>
    public static bool IsFinishedManufacturingItem(OrderMatch? manufacturingItem)
        => manufacturingItem is OrderMatch.Stock or OrderMatch.Order or OrderMatch.Critical;
}
