namespace MES.Data.Entities.Batch;

/// <summary>
/// 生产记录照片附件 — 文件本体存磁盘，数据库仅存元数据
/// </summary>
public class ProductionRecordAttachment : BaseEntity
{
    /// <summary>
    /// 关联生产记录ID
    /// </summary>
    public int ProductionRecordId { get; set; }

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
    /// 所属生产记录
    /// </summary>
    public ProductionRecord ProductionRecord { get; set; } = null!;
}
