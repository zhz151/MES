using MES.Core.Enums;

namespace MES.Core.Constants;

/// <summary>
/// 各仓库允许的物料维度规则（形态 / 质量等级 / 入库来源）。
/// <para>
/// 2026-11-19 起按「形态 × 质量 × 入库来源」互斥划分；2026-11-23 荒管库按物料层拆出半成品库，共 8 库：
/// 圆棒库 / 荒管库 / 半成品库 / 余料库 / 外来成品待检区 / 订单成品区 / 备料成品区 / 成品不合格区。
/// </para>
/// <para>
/// 2026-11-19：**新增「入库来源」维度** —— 外来成品（外购/委外）与订单成品区/备料成品区
/// （检验）形态与质量完全相同，只能靠来源区分。
/// 2026-11-24：「<see cref="InboundSourceKeys.Other"/>」不再无条件放行 —— 需要收「其它」的仓库
/// 必须把它显式写进 <c>Sources</c> 白名单（订单成品区已禁用「其它」，只收检验入库）。
/// </para>
/// <para>
/// 2026-11-18：删除「工单号有无」维度。
/// </para>
/// </summary>
public static class WarehouseMaterialDimensions
{
    /// <summary>
    /// 仓库允许的物料维度规则。null 表示该维度不限。
    /// </summary>
    public sealed record MaterialDimensionRule(
        IReadOnlyCollection<MaterialForm>? Forms,
        IReadOnlyCollection<QualityStatus>? Qualities,
        IReadOnlyCollection<string>? Sources = null);

    /// <summary>
    /// 各仓库允许的物料维度。
    /// <para>
    /// ROUNDBAR：圆棒 + 外购/委外穿孔/委外制成品/其它；RAW：荒管 + 来源不限；SEMI：半成品 + 外购/委外制成品/生产/检验/其它；
    /// EXTERNAL_FG：成品管 + 合格 + 外购/委外制成品/其它；FG：成品管 + 合格 + 检验/其它（2026-11-27 启用「其它」）；FG_STOCK：成品管 + 合格 + 检验/其它；
    /// WIP：余料 + 生产/检验/委外制成品/其它；DEFECT：成品管 + 次品/报废 + 检验/生产/委外制成品/其它。
    /// </para>
    /// <para>
    /// 2026-11-27：委外穿孔收窄（半成品库、外来成品待检区禁用）；委外制成品放开（圆棒库、成品不合格区启用）；订单成品区启用「其它」。
    /// 2026-12-07：委外穿孔放开圆棒库 —— 委外穿孔单的「圆棒未加工退回」（无委外序号、形态=发出形态）入圆棒库。
    /// </para>
    /// </summary>
    public static readonly Dictionary<string, MaterialDimensionRule> WarehouseAllowedDimensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [WarehouseCodes.RoundBar] = new(
            Forms: [MaterialForm.RoundBar],
            Qualities: null,
            Sources: [InboundSourceKeys.Purchase, InboundSourceKeys.Subcontract, InboundSourceKeys.SubcontractManufacturing, InboundSourceKeys.Other]),
        [WarehouseCodes.Raw] = new(
            Forms: [MaterialForm.RoughTube],
            Qualities: null),
        [WarehouseCodes.SemiFinished] = new(
            Forms: [MaterialForm.SemiFinished],
            Qualities: null,
            Sources: [InboundSourceKeys.Purchase, InboundSourceKeys.SubcontractManufacturing, InboundSourceKeys.ProductionInbound, InboundSourceKeys.InspectionInbound, InboundSourceKeys.Other]),
        [WarehouseCodes.ExternalFinished] = new(
            Forms: [MaterialForm.Finished],
            Qualities: [QualityStatus.Qualified],
            Sources: [InboundSourceKeys.Purchase, InboundSourceKeys.SubcontractManufacturing, InboundSourceKeys.Other]),
        [WarehouseCodes.FinishedGoods] = new(
            Forms: [MaterialForm.Finished],
            Qualities: [QualityStatus.Qualified],
            Sources: [InboundSourceKeys.InspectionInbound, InboundSourceKeys.Other, InboundSourceKeys.ExemptTransferIn]),
        [WarehouseCodes.FinishedStock] = new(
            Forms: [MaterialForm.Finished],
            Qualities: [QualityStatus.Qualified],
            Sources: [InboundSourceKeys.InspectionInbound, InboundSourceKeys.Other, InboundSourceKeys.ExemptTransferIn]),
        [WarehouseCodes.WorkInProgress] = new(
            Forms: [MaterialForm.Surplus],
            Qualities: null,
            Sources: [InboundSourceKeys.ProductionInbound, InboundSourceKeys.InspectionInbound, InboundSourceKeys.SubcontractManufacturing, InboundSourceKeys.Other]),
        [WarehouseCodes.Defect] = new(
            Forms: [MaterialForm.Finished],
            Qualities: [QualityStatus.Defect, QualityStatus.Scrap],
            Sources: [InboundSourceKeys.InspectionInbound, InboundSourceKeys.ProductionInbound, InboundSourceKeys.SubcontractManufacturing, InboundSourceKeys.Other]),
    };

    /// <summary>
    /// 判断物料维度是否属于指定仓库允许的规则。未知仓库代码返回 true（不校验）。
    /// <para>
    /// 来源为空时跳过来源校验（行尚未选择来源）；非空时一律按 <c>Sources</c> 白名单判定，
    /// 「其它」不再特殊放行 —— 需要收「其它」的仓库必须在白名单里显式列出（2026-11-24）。
    /// </para>
    /// </summary>
    public static bool IsAllowedDimension(
        string warehouseCode, MaterialForm? form, QualityStatus? quality, string? inboundSource = null)
    {
        if (!WarehouseAllowedDimensions.TryGetValue(warehouseCode, out var rule)) return true;

        if (rule.Forms != null && (form == null || !rule.Forms.Contains(form.Value))) return false;
        if (rule.Qualities != null && (quality == null || !rule.Qualities.Contains(quality.Value))) return false;
        if (rule.Sources != null
            && !string.IsNullOrEmpty(inboundSource)
            && !rule.Sources.Contains(inboundSource, StringComparer.OrdinalIgnoreCase))
            return false;
        return true;
    }
}
