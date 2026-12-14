namespace MES.Data.Entities.Batch;

/// <summary>
/// 轧拉坯称重照片附件 — 文件本体存磁盘，数据库仅存元数据
/// </summary>
public class BatchWeighingAttachment : BaseEntity
{
    /// <summary>
    /// 关联轧拉坯称重记录ID
    /// </summary>
    public int BatchWeighingId { get; set; }

    /// <summary>
    /// 原始文件名
    /// </summary>
    public string FileName { get; set; } = null!;

    /// <summary>
    /// 磁盘存储文件名（GUID + 扩展名）
    /// </summary>
    public string StoredName { get; set; } = null!;

    /// <summary>
    /// MIME 类型
    /// </summary>
    public string ContentType { get; set; } = null!;

    /// <summary>
    /// 文件大小（字节）
    /// </summary>
    public long SizeBytes { get; set; }

    /// <summary>
    /// 排序序号
    /// </summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// 所属轧拉坯称重记录
    /// </summary>
    public BatchWeighing BatchWeighing { get; set; } = null!;
}
