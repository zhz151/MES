using System.ComponentModel.DataAnnotations;

namespace MES.Core.Enums;

/// <summary>
/// 技术要求检验项阶段（订单技术要求中成品检验项要求的检验阶段）
/// 是=需要（正式成检）；-=不要求
/// ⚠️ 2026-10-12 收敛为 2 值：删除原「预」（仅预成检）/「预+终」（预成检与正式成检均需）两档 ——
///    技术要求不再能指定「预成检要求项」。
/// ⚠️ 2026-11-01：「预检」概念整体删除，本枚举只表达「是否要求正式成检」。
/// </summary>
public enum InspectionRequirementStage
{
    /// <summary>不要求（-）</summary>
    [Display(Name = "-")]
    None = 0,

    /// <summary>需要·正式成检（是）</summary>
    [Display(Name = "是")]
    FinalOnly = 1,
}
