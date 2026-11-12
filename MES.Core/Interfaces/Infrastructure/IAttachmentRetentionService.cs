using MES.Core.Models;

namespace MES.Core.Interfaces.Infrastructure;

/// <summary>
/// 附件保留期清理服务 —— 按配置的保留年限删除过期附件（数据库记录 + 磁盘文件）。
/// </summary>
public interface IAttachmentRetentionService
{
    /// <summary>
    /// 清理过期附件。
    /// 保留期来自「系统-附件保留期」单行配置表 <c>AttachmentRetentionConfigs</c>：
    /// <c>Enabled</c> / <c>ProductionRecordYears</c> / <c>QualityInspectionYears</c> /
    /// <c>NonconformingFeedbackYears</c> / <c>InspectionPatrolYears</c> / <c>BatchSize</c>。
    /// 年限 ≤ 0 视为「不清理该表」（防止配置写 0 导致全表删除）。
    /// </summary>
    Task<AttachmentCleanupResult> CleanupExpiredAsync(CancellationToken cancellationToken = default);
}
