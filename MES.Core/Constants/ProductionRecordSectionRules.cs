namespace MES.Core.Constants;

/// <summary>
/// 生产记录唯一性档位。凡「1生产 / 2生产备用」类工段必须落且仅落其中一档，
/// 由 <see cref="ProductionRecordSectionRules.GetUniqueness"/> 统一出口判定，
/// 避免生产记录创建/更新多处各自维护白名单导致口径漂移。
/// </summary>
public enum ProductionSectionUniqueness
{
    /// <summary>简单唯一：同批次 + 同生产模式 + 同工段仅一条。</summary>
    Simple = 0,

    /// <summary>变形三工段：在简单唯一基础上再叠加「执行日期 + 设备 + 操作人」，允许同生产模式多条。</summary>
    Deformation = 1,

    /// <summary>定尺：唯一性下沉切长明细（同批次 + 同生产模式 + 同工段，多条长度并存）。</summary>
    CutToLength = 2
}

/// <summary>
/// 生产记录工段唯一性规则（2026-12-14）。
/// 27 个「1生产 / 2生产备用」类工段 = 简单唯一 23 + 变形三工段 3 + 定尺 1。
/// ⚠️ 检验项（3检验/4检验备用）与包装入库（5包装入库）不属于生产记录范围，
/// 不在此分档内（由 <see cref="SectionCategoryHelper.IsProductionSection"/> 入口拦截）。
/// </summary>
public static class ProductionRecordSectionRules
{
    /// <summary>变形三工段：允许同生产模式多条，按「日期+设备+操作人」去重。</summary>
    public static readonly HashSet<string> DeformationSections = new(StringComparer.OrdinalIgnoreCase)
    {
        SectionKeys.ColdRolling,
        SectionKeys.ColdDraw,
        SectionKeys.OtherDeformation
    };

    /// <summary>简单唯一工段：同批次 + 同生产模式 + 同工段仅一条。</summary>
    public static readonly HashSet<string> SimpleUniqueSections = new(StringComparer.OrdinalIgnoreCase)
    {
        SectionKeys.OilPipeCut, SectionKeys.Degrease, SectionKeys.EmulsionWash,
        SectionKeys.UltrasonicWash, SectionKeys.ClothPolish, SectionKeys.BrightAnnealing,
        SectionKeys.Solution, SectionKeys.Straighten, SectionKeys.ThicknessMeasure,
        SectionKeys.Pickle, SectionKeys.OuterPolish, SectionKeys.InnerPolish,
        SectionKeys.InnerGrinding, SectionKeys.OuterSpotGrinding, SectionKeys.SandBlasting,
        SectionKeys.ShotBlasting, SectionKeys.WeldingHead, SectionKeys.Welding,
        SectionKeys.Lubrication, SectionKeys.Extra1, SectionKeys.Extra2,
        SectionKeys.EndCutting, SectionKeys.Chamfering
    };

    /// <summary>
    /// 判定工段所属唯一性档位。入参可为稳定 Key 或中文名（内部统一归一为 Key）。
    /// 非上述两类（如定尺）一律视为 <see cref="ProductionSectionUniqueness.CutToLength"/>。
    /// </summary>
    public static ProductionSectionUniqueness GetUniqueness(string? sectionKeyOrName)
    {
        var key = SectionKeys.ToKey(sectionKeyOrName) ?? sectionKeyOrName;
        if (key != null && DeformationSections.Contains(key))
            return ProductionSectionUniqueness.Deformation;
        if (string.Equals(key, SectionKeys.CutToLength, StringComparison.OrdinalIgnoreCase))
            return ProductionSectionUniqueness.CutToLength;
        return ProductionSectionUniqueness.Simple;
    }
}
