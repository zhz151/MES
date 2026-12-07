using MES.Core.Enums;

namespace MES.Core.Constants;

/// <summary>
/// 仓库入库页「未完成待入库」卡片的适用性规则（单一真源）。
/// <para>
/// ① 采购 / ② 委外穿孔 / ③ 委外制成品 / ④ 免检转入：按 <see cref="WarehouseMaterialDimensions.WarehouseAllowedDimensions"/>
/// 的「入库来源」白名单判定（<c>Sources == null</c> 表示不限），并叠加物料形态约束
/// （穿孔：荒管库收荒管回收、圆棒库收圆棒未加工退回；免检转入源为成品管）。
/// </para>
/// <para>
/// ⑤ 成品包装：不按来源判定，按「该仓库是否为包装去向落点」判定 ——
/// 与 <c>PackagingFillQueryService.TryResolveDestination</c> 同口径（FG→成品库、FG_STOCK→备料库）。
/// 原因：<c>InspectionInbound</c> 同时存在于半成品库/余料库/不合格区白名单，按来源会把包装卡错配到这些库。
/// </para>
/// </summary>
public static class WarehouseInboundCardRules
{
    /// <summary>卡片标识：物料采购</summary>
    public const string Purchase = "Purchase";

    /// <summary>卡片标识：委外穿孔</summary>
    public const string Piercing = "Piercing";

    /// <summary>卡片标识：委外制成品</summary>
    public const string SubcontractFinished = "SubcontractFinished";

    /// <summary>卡片标识：免检转入</summary>
    public const string ExemptTransferIn = "ExemptTransferIn";

    /// <summary>卡片标识：成品包装</summary>
    public const string Packaging = "Packaging";

    /// <summary>
    /// 返回指定仓库应显示的全部卡片标识（按固定顺序）。
    /// 未知仓库代码返回空集合。
    /// </summary>
    public static IReadOnlyList<string> GetApplicableCards(string? warehouseCode)
    {
        if (string.IsNullOrWhiteSpace(warehouseCode)) return Array.Empty<string>();

        var code = warehouseCode.Trim();
        if (!WarehouseMaterialDimensions.WarehouseAllowedDimensions.TryGetValue(code, out var rule))
            return Array.Empty<string>();

        var cards = new List<string>();

        // ① 物料采购：允许「外购」来源
        if (AllowsSource(rule, InboundSourceKeys.Purchase))
            cards.Add(Purchase);

        // ② 委外穿孔：允许「委外穿孔」来源，且该库允许荒管（加工后回收）或圆棒（未加工退回，2026-12-07）
        if (AllowsSource(rule, InboundSourceKeys.Subcontract)
            && (AllowsForm(rule, MaterialForm.RoughTube) || AllowsForm(rule, MaterialForm.RoundBar)))
            cards.Add(Piercing);

        // ③ 委外制成品：允许「委外制成品」来源
        if (AllowsSource(rule, InboundSourceKeys.SubcontractManufacturing))
            cards.Add(SubcontractFinished);

        // ④ 免检转入：允许「免检转入」来源，且该库允许成品管形态（免检转入源为成品）
        if (AllowsSource(rule, InboundSourceKeys.ExemptTransferIn) && AllowsForm(rule, MaterialForm.Finished))
            cards.Add(ExemptTransferIn);

        // ⑤ 成品包装：该仓库是包装去向落点
        if (TryResolvePackagingDestination(code) != null)
            cards.Add(Packaging);

        return cards;
    }

    /// <summary>
    /// 仓库编码 → 成品包装入库向。与 <c>PackagingFillQueryService</c> 共用，避免两处映射漂移。
    /// </summary>
    public static PackagingDestination? TryResolvePackagingDestination(string? warehouseCode)
        => warehouseCode?.Trim().ToUpperInvariant() switch
        {
            WarehouseCodes.FinishedGoods => PackagingDestination.FinishedGoods,
            WarehouseCodes.FinishedStock => PackagingDestination.FinishedStock,
            _ => null
        };

    private static bool AllowsSource(WarehouseMaterialDimensions.MaterialDimensionRule rule, string source)
        => rule.Sources == null || rule.Sources.Contains(source, StringComparer.OrdinalIgnoreCase);

    private static bool AllowsForm(WarehouseMaterialDimensions.MaterialDimensionRule rule, MaterialForm form)
        => rule.Forms == null || rule.Forms.Contains(form);
}
