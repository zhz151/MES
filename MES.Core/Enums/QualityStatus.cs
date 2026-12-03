namespace MES.Core.Enums;

/// <summary>
/// 物料质量等级：库存批次/生产批次上记录的物料本身质量状态。
/// <para>
/// ⚠️ 本枚举只描述物料的质量等级，**与检验流程状态无关**：
/// NcrStatus 是不合格报告的处理状态、InspectionStage 是检验阶段，均属另一维度。
/// </para>
/// <para>
/// 用于替代原 MaterialType 中的 Defect* 前缀值（次品半成品/次品成品/次品圆棒/次品荒管）
/// 与 Scrap（报废品）——这些值本质都是「形态 + 质量」的组合，拆分后质量维度收敛为 3 档。
/// </para>
/// </summary>
public enum QualityStatus
{
    /// <summary>合格</summary>
    Qualified,

    /// <summary>次品（可改制/降级使用）</summary>
    Defect,

    /// <summary>报废（不可使用）</summary>
    Scrap
}
