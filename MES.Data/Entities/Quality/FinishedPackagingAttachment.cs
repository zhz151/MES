namespace MES.Data.Entities.Quality;

/// <summary>
/// 成品包装记录照片附件（每条记录上限 4 张，与生产记录照片同款）
/// </summary>
public class FinishedPackagingAttachment : BaseEntity
{
    public int FinishedPackagingRecordId { get; set; }

    public string FileName { get; set; } = null!;

    public string StoredName { get; set; } = null!;

    public string ContentType { get; set; } = null!;

    public long SizeBytes { get; set; }

    public int SortOrder { get; set; }

    public FinishedPackagingRecord FinishedPackagingRecord { get; set; } = null!;
}
