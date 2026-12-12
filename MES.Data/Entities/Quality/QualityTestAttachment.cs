using MES.Core.Enums;

namespace MES.Data.Entities.Quality;

/// <summary>
/// 理化检验 / 炉号登记记录照片附件 —— 一张通用表覆盖 10 类记录。
/// 以 <see cref="TestType"/> + <see cref="RecordId"/> 归属（无外键：记录分散在 10 张表），
/// 记录删除时由对应服务调用附件服务清理行与磁盘文件。
/// </summary>
public class QualityTestAttachment : BaseEntity
{
    /// <summary>记录类型（化学检验/硬度检验/…/炉号登记）</summary>
    public QualityTestType TestType { get; set; }

    /// <summary>所属记录主键（对应 TestType 所指表的 Id）</summary>
    public int RecordId { get; set; }

    /// <summary>原始文件名（仅展示用）</summary>
    public string FileName { get; set; } = null!;

    /// <summary>存储文件名（GUID + 扩展名）</summary>
    public string StoredName { get; set; } = null!;

    /// <summary>内容类型（image/jpeg、image/png 等）</summary>
    public string ContentType { get; set; } = null!;

    /// <summary>文件大小（字节）</summary>
    public long SizeBytes { get; set; }

    /// <summary>排序</summary>
    public int SortOrder { get; set; }
}
