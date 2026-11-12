using System.ComponentModel.DataAnnotations;

namespace MES.Core.Enums;

/// <summary>
/// 成检类型（InspectionStage）
/// 2026-10-18 由 InspectionType 更名而来：本枚举只表达「成检」类型，
/// 不再是三张业务表的存储列。成检判定一律看生产模式名称（ProcessKeys.AdditionalFinalInspection）。
/// ⚠️ 2026-11-01：`ProductionBatch.InspectionStage` 列已删除（DROP COLUMN），本枚举仅用于
///    DTO 的计算属性与显示，不再有任何落库字段。
/// ⚠️ 2026-11-01：「预检」概念已删除（不存在该业务形态），枚举仅保留「成检」一值；
///    非「成检」生产模式下的检验记录不再归类，统一为 null（不参与成检判定、界面显示「-」）。
/// </summary>
public enum InspectionStage
{
    [Display(Name = "成检")]
    FormalInspection,
}
