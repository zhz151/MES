namespace MES.Core.Models;

/// <summary>
/// 附件过期清理结果（按表统计）。
/// </summary>
public class AttachmentCleanupResult
{
    /// <summary>本次是否启用清理（配置 <c>AttachmentRetention.Enabled</c> 为 0 时为 false）</summary>
    public bool Enabled { get; set; }

    /// <summary>生产记录照片删除条数</summary>
    public int ProductionRecordDeleted { get; set; }

    /// <summary>生产记录照片释放字节数</summary>
    public long ProductionRecordBytes { get; set; }

    /// <summary>检验记录照片删除条数</summary>
    public int QualityInspectionDeleted { get; set; }

    /// <summary>检验记录照片释放字节数</summary>
    public long QualityInspectionBytes { get; set; }

    /// <summary>自检反馈照片删除条数</summary>
    public int NonconformingFeedbackDeleted { get; set; }

    /// <summary>自检反馈照片释放字节数</summary>
    public long NonconformingFeedbackBytes { get; set; }

    /// <summary>巡检（含整改验证）照片删除条数</summary>
    public int InspectionPatrolDeleted { get; set; }

    /// <summary>巡检（含整改验证）照片释放字节数</summary>
    public long InspectionPatrolBytes { get; set; }

    /// <summary>轧拉坯称重照片删除条数</summary>
    public int BatchWeighingDeleted { get; set; }

    /// <summary>轧拉坯称重照片释放字节数</summary>
    public long BatchWeighingBytes { get; set; }

    /// <summary>维修记录照片删除条数</summary>
    public int RepairOrderDeleted { get; set; }

    /// <summary>维修记录照片释放字节数</summary>
    public long RepairOrderBytes { get; set; }

    /// <summary>理化检验 / 炉号登记照片删除条数</summary>
    public int QualityTestDeleted { get; set; }

    /// <summary>理化检验 / 炉号登记照片释放字节数</summary>
    public long QualityTestBytes { get; set; }

    /// <summary>轧拉首检照片删除条数</summary>
    public int ColdRollDrawFirstInspectionDeleted { get; set; }

    /// <summary>轧拉首检照片释放字节数</summary>
    public long ColdRollDrawFirstInspectionBytes { get; set; }

    /// <summary>文件删除失败次数（文件删除失败不阻断，只记日志）</summary>
    public int FileDeleteFailures { get; set; }

    /// <summary>合计删除条数</summary>
    public int TotalDeleted =>
        ProductionRecordDeleted + QualityInspectionDeleted
        + NonconformingFeedbackDeleted + InspectionPatrolDeleted
        + BatchWeighingDeleted + RepairOrderDeleted + QualityTestDeleted
        + ColdRollDrawFirstInspectionDeleted;

    /// <summary>合计释放字节数</summary>
    public long TotalBytes =>
        ProductionRecordBytes + QualityInspectionBytes
        + NonconformingFeedbackBytes + InspectionPatrolBytes
        + BatchWeighingBytes + RepairOrderBytes + QualityTestBytes
        + ColdRollDrawFirstInspectionBytes;
}
