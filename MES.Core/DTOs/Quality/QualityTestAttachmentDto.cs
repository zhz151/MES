namespace MES.Core.DTOs.Quality;

/// <summary>
/// 理化检验 / 炉号登记记录照片附件 DTO（通用表 QualityTestAttachment）。
/// </summary>
public class QualityTestAttachmentDto
{
    public int Id { get; set; }

    /// <summary>原始文件名</summary>
    public string FileName { get; set; } = null!;

    /// <summary>内容类型</summary>
    public string ContentType { get; set; } = null!;

    /// <summary>文件大小（字节）</summary>
    public long SizeBytes { get; set; }

    public int SortOrder { get; set; }

    public DateTimeOffset CreatedTime { get; set; }
}
