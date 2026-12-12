using MES.Core.DTOs.Quality;
using MES.Core.Enums;

namespace MES.Core.Interfaces.Quality;

/// <summary>
/// 理化检验 / 炉号登记记录照片附件服务（通用表 QualityTestAttachment）。
/// </summary>
public interface IQualityTestAttachmentService
{
    /// <summary>附件张数上限（与其它模块同源，前端预校验用）</summary>
    int MaxAttachmentCount { get; }

    /// <summary>单文件大小上限（字节，前端预校验用）</summary>
    long MaxAttachmentSizeBytes { get; }

    /// <summary>查询某条记录的照片列表</summary>
    Task<List<QualityTestAttachmentDto>> GetAttachmentsAsync(QualityTestType testType, int recordId);

    /// <summary>批量查询多张记录的照片张数（列表页「照片(N)」用；无照片的记录不在字典中）</summary>
    Task<Dictionary<int, int>> GetAttachmentCountsAsync(QualityTestType testType, IReadOnlyCollection<int> recordIds);

    /// <summary>上传照片（校验记录存在与张数上限）</summary>
    Task<QualityTestAttachmentDto> AddAttachmentAsync(
        QualityTestType testType, int recordId, Stream content, string fileName, string contentType);

    /// <summary>读取照片内容</summary>
    Task<AttachmentContent?> GetAttachmentContentAsync(QualityTestType testType, int recordId, int attachmentId);

    /// <summary>删除单张照片（同时删除磁盘文件）</summary>
    Task DeleteAttachmentAsync(QualityTestType testType, int recordId, int attachmentId);

    /// <summary>删除某条记录的全部照片与磁盘文件（记录删除时调用）</summary>
    Task DeleteAllForRecordAsync(QualityTestType testType, int recordId);
}
