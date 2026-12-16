using MES.Core.Enums;

namespace MES.Core.DTOs.Batch;

/// <summary>
/// 批量保存生产批次响应
/// </summary>
public class SaveBatchResponse
{
    /// <summary>更新后的 RowVersion（前端需刷新详情页）</summary>
    public byte[] RowVersion { get; set; } = null!;

    /// <summary>更新后的批次状态</summary>
    public BatchStatus Status { get; set; }

    /// <summary>
    /// true = 本次保存未落库：待删除生产模式存在关联记录，前端展示清理影响并二次确认后，
    /// 携 ForceDeleteRelated=true + CleanupToken 重新提交。
    /// </summary>
    public bool RequiresCleanupConfirm { get; set; }

    /// <summary>待清理关联记录统计（RequiresCleanupConfirm=true 时返回）</summary>
    public BatchCleanupImpactDto? CleanupImpact { get; set; }

    /// <summary>清理确认令牌（防确认期间关联记录发生变化）</summary>
    public string? CleanupToken { get; set; }
}

/// <summary>
/// 删除生产模式将一并清理的关联记录统计
/// </summary>
public class BatchCleanupImpactDto
{
    /// <summary>将删除的生产模式名称（中文显示名）</summary>
    public List<string> RemovedProcessNames { get; set; } = new();

    /// <summary>将删除的生产记录数</summary>
    public int ProductionRecordCount { get; set; }

    /// <summary>将删除的委外记录数</summary>
    public int SectionOutsourceCount { get; set; }

    /// <summary>将删除的委外回收记录数（随委外记录一并清理）</summary>
    public int OutsourceRecoveryCount { get; set; }

    /// <summary>将删除的检验记录数</summary>
    public int QualityInspectionCount { get; set; }

    /// <summary>将删除的巡检记录数</summary>
    public int InspectionPatrolCount { get; set; }

    /// <summary>将删除的自检反馈数</summary>
    public int NonconformingFeedbackCount { get; set; }

    /// <summary>将删除的轧拉坯称重记录数</summary>
    public int BatchWeighingCount { get; set; }

    /// <summary>关联记录合计</summary>
    public int TotalCount => ProductionRecordCount + SectionOutsourceCount + OutsourceRecoveryCount
        + QualityInspectionCount + InspectionPatrolCount + NonconformingFeedbackCount + BatchWeighingCount;
}
