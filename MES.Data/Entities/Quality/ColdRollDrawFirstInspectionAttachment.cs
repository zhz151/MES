namespace MES.Data.Entities.Quality;

/// <summary>
/// 轧拉首检附件 — 首检照片。
/// 文件本体存服务器文件系统（路径由 Attachment:RootPath 配置），本表只存元数据。
/// </summary>
public class ColdRollDrawFirstInspectionAttachment : BaseEntity
{
    /// <summary>
    /// 所属首检记录ID
    /// </summary>
    public int FirstInspectionId { get; set; }

    /// <summary>
    /// 原始文件名（仅展示用）
    /// </summary>
    public string FileName { get; set; } = null!;

    /// <summary>
    /// 存储文件名（GUID + 扩展名，防碰撞与目录遍历）
    /// </summary>
    public string StoredName { get; set; } = null!;

    /// <summary>
    /// 内容类型（image/jpeg、image/png 等）
    /// </summary>
    public string ContentType { get; set; } = null!;

    /// <summary>
    /// 文件大小（字节）
    /// </summary>
    public long SizeBytes { get; set; }

    /// <summary>
    /// 排序
    /// </summary>
    public int SortOrder { get; set; }

    // ========== 导航属性 ==========

    /// <summary>
    /// 所属首检记录
    /// </summary>
    public ColdRollDrawFirstInspection FirstInspection { get; set; } = null!;
}
