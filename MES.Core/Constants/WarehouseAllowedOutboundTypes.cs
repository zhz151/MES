using MES.Core.Enums;

namespace MES.Core.Constants;

/// <summary>
/// 各仓库允许的出库类型白名单（2026-11-27）。
/// <para>
/// 由「库存放形态 × 来源」推导：出库类型必须与该库可存放的物料相称，
/// 例如成品区不做生产领料、荒管/半成品/余料不做销售出库、成品不合格区不做销售出库等。
/// </para>
/// <para>
/// 前端出库页据此裁剪「出库类型」下拉；后端三条写入路径（单条 / 批量 / 更新）据此兜底校验。
/// 未知仓库代码不校验（返回全部类型），避免新库上线前被卡死。
/// </para>
/// </summary>
public static class WarehouseAllowedOutboundTypes
{
    /// <summary>
    /// 仓库 → 允许的出库类型集合。
    /// <para>圆棒库：退货/委外穿孔/委外制成品/其它；</para>
    /// <para>荒管·半成品·余料库：生产领用/退货/委外制成品/其它；</para>
    /// <para>外来成品待检区：免检转出/生产领用/委外制成品/其它（2026-12-05 移除销售出库；
    /// 2026-12-07 放开委外制成品出库，与该库入库来源含委外制成品对齐）；</para>
    /// <para>订单成品区：销售/委外制成品/其它（销售出库唯一来源）；</para>
    /// <para>备料成品区：免检转出/生产领用/委外制成品/其它（2026-12-05 移除销售出库）；</para>
    /// <para>成品不合格区：生产领用/退货/委外制成品/其它。</para>
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyCollection<OutboundType>> Allowed =
        new Dictionary<string, IReadOnlyCollection<OutboundType>>(StringComparer.OrdinalIgnoreCase)
        {
            [WarehouseCodes.RoundBar] = [OutboundType.ReturnOut, OutboundType.SubcontractOut, OutboundType.SubcontractManufacturingOut, OutboundType.OtherOut],
            [WarehouseCodes.Raw] = [OutboundType.ProductionPick, OutboundType.ReturnOut, OutboundType.SubcontractManufacturingOut, OutboundType.OtherOut],
            [WarehouseCodes.SemiFinished] = [OutboundType.ProductionPick, OutboundType.ReturnOut, OutboundType.SubcontractManufacturingOut, OutboundType.OtherOut],
            [WarehouseCodes.WorkInProgress] = [OutboundType.ProductionPick, OutboundType.ReturnOut, OutboundType.SubcontractManufacturingOut, OutboundType.OtherOut],
            [WarehouseCodes.ExternalFinished] = [OutboundType.ExemptTransferOut, OutboundType.ProductionPick, OutboundType.SubcontractManufacturingOut, OutboundType.OtherOut],
            [WarehouseCodes.FinishedGoods] = [OutboundType.SalesOut, OutboundType.SubcontractManufacturingOut, OutboundType.OtherOut],
            [WarehouseCodes.FinishedStock] = [OutboundType.ExemptTransferOut, OutboundType.ProductionPick, OutboundType.SubcontractManufacturingOut, OutboundType.OtherOut],
            [WarehouseCodes.Defect] = [OutboundType.ProductionPick, OutboundType.ReturnOut, OutboundType.SubcontractManufacturingOut, OutboundType.OtherOut],
        };

    /// <summary>判断仓库是否在白名单中（未知仓库 = 不校验）。</summary>
    public static bool IsKnown(string? warehouseCode)
        => !string.IsNullOrEmpty(warehouseCode) && Allowed.ContainsKey(warehouseCode!);

    /// <summary>
    /// 指定仓库是否允许该出库类型。未知仓库（不在白名单）一律放行。
    /// </summary>
    public static bool IsAllowed(string? warehouseCode, OutboundType outboundType)
    {
        if (string.IsNullOrEmpty(warehouseCode)) return true;
        return !Allowed.TryGetValue(warehouseCode!, out var types) || types.Contains(outboundType);
    }

    /// <summary>
    /// 指定仓库允许的出库类型集合；未知仓库返回全部枚举值。
    /// </summary>
    public static IReadOnlyCollection<OutboundType> GetAllowed(string? warehouseCode)
    {
        if (!string.IsNullOrEmpty(warehouseCode) && Allowed.TryGetValue(warehouseCode!, out var types))
            return types;
        return Enum.GetValues<OutboundType>();
    }
}
