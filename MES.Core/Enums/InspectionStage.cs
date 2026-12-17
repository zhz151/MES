using System.ComponentModel.DataAnnotations;

namespace MES.Core.Enums;

/// <summary>
/// 成检类型（InspectionStage）
/// 仅表达「成检」类型：成检判定一律看生产模式名称（ProcessKeys.AdditionalFinalInspection），
/// 不落库，仅用于 DTO 计算属性与显示；非「成检」生产模式下的检验记录统一为 null（界面显示「-」）。
/// </summary>
public enum InspectionStage
{
    [Display(Name = "成检")]
    FormalInspection,
}
