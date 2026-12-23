namespace MES.Core.DTOs.Configuration;

/// <summary>
/// 附件保留期配置（「系统-附件保留期」页，单行配置）。
/// 2026-11-04 自全局参数 AttachmentRetention 类目拆出。
/// </summary>
public class AttachmentRetentionConfigDto
{
    public int Id { get; set; }

    /// <summary>是否启用过期附件自动清理</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>每批删除行数（避免长事务）</summary>
    public int BatchSize { get; set; } = 200;

    /// <summary>生产记录照片保留年数（≤0 = 不清理）</summary>
    public int ProductionRecordYears { get; set; } = 1;

    /// <summary>检验记录照片保留年数（≤0 = 不清理）</summary>
    public int QualityInspectionYears { get; set; } = 1;

    /// <summary>巡检 / 整改验证照片保留年数（≤0 = 不清理）</summary>
    public int InspectionPatrolYears { get; set; } = 1;

    /// <summary>自检反馈照片保留年数（≤0 = 不清理）</summary>
    public int NonconformingFeedbackYears { get; set; } = 5;

    /// <summary>轧拉坯称重照片保留年数（≤0 = 不清理）</summary>
    public int BatchWeighingYears { get; set; } = 1;

    /// <summary>维修记录照片保留年数（≤0 = 不清理）</summary>
    public int RepairOrderYears { get; set; } = 1;

    /// <summary>理化检验 / 炉号登记照片保留年数（≤0 = 不清理）</summary>
    public int QualityTestYears { get; set; } = 1;

    /// <summary>轧拉首检照片保留年数（≤0 = 不清理）</summary>
    public int ColdRollDrawFirstInspectionYears { get; set; } = 1;

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    public DateTime? UpdatedTime { get; set; }
}
