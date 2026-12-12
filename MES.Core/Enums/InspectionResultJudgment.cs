namespace MES.Core.Enums;

/// <summary>
/// 巡检结果判定（2026-12-11 巡检重构：替代原「巡检明细子表 + 整改闭环」）
/// </summary>
public enum InspectionResultJudgment
{
    /// <summary>合格</summary>
    Pass,

    /// <summary>不合格（需填写现场处理；可选上报不合格报告）</summary>
    Fail
}
