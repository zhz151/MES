using System.ComponentModel.DataAnnotations;

namespace MES.Core.Enums;

/// <summary>
/// 技术要求检验项阶段（订单技术要求中成品检验项要求的检验阶段）
/// 是=需要（正式成检）；-=不要求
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
