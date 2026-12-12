namespace MES.Data.Entities.Equipment;

/// <summary>
/// 维修记录照片附件（每条记录最多 4 张，与生产记录 / 成品包装同口径）。
/// 2026-12-12 新增：报修现场照片留证。
/// </summary>
public class RepairOrderAttachment : BaseEntity
{
    public int RepairOrderId { get; set; }

    public string FileName { get; set; } = null!;

    public string StoredName { get; set; } = null!;

    public string ContentType { get; set; } = null!;

    public long SizeBytes { get; set; }

    public int SortOrder { get; set; }

    public RepairOrder RepairOrder { get; set; } = null!;
}
