using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.Models;

namespace MES.Core.Interfaces.Quality;

/// <summary>
/// 成品包装记录服务（一条记录 = 一包）
/// </summary>
public interface IFinishedPackagingService
{
    Task<PagedResult<FinishedPackagingDto>> GetAllAsync(QueryParams query);
    Task<FinishedPackagingDto?> GetByIdAsync(int id);
    Task<FinishedPackagingDto> CreateAsync(CreateFinishedPackagingRequest request);
    Task<List<FinishedPackagingDto>> BatchCreateAsync(List<CreateFinishedPackagingRequest> requests);
    Task<FinishedPackagingDto> UpdateAsync(int id, UpdateFinishedPackagingRequest request);
    Task DeleteAsync(int id);

    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>按生产批号带出填充组字段 + 定尺长度→项次候选。</summary>
    Task<FinishedPackagingBatchFillDto?> GetBatchFillAsync(string productionBatchNo);

    /// <summary>
    /// 附加批次候选：同一工单号下的其它生产批次（排除指定批号），带批次状态供选项显示。
    /// </summary>
    Task<List<FinishedPackagingBatchOptionDto>> GetBatchOptionsAsync(string workOrderNo, string? excludeBatchNo);

    /// <summary>全库定尺明细汇总（页面级只读入口，按包装日期倒序）。</summary>
    Task<List<FinishedPackagingCutLineSummaryDto>> GetAllCutLinesAsync();

    /// <summary>
    /// 炉号校验（批量）：炉号必须存在于「炉号登记」，且登记的关联工厂牌号 = 本记录工厂牌号。
    /// 返回全部问题行（无问题返回空集合）。
    /// </summary>
    Task<List<FinishedPackagingHeatNoIssueDto>> ValidateHeatNosAsync(FinishedPackagingHeatNoCheckRequest request);

    /// <summary>按选中记录批量打印 PDF（列取前端当前可见列）。</summary>
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns);

    // ========== 照片附件 ==========

    /// <summary>附件张数上限（前端预校验用）</summary>
    int MaxAttachmentCount { get; }

    /// <summary>单文件大小上限（字节，前端预校验用）</summary>
    long MaxAttachmentSizeBytes { get; }

    /// <summary>获取成品包装记录的照片附件列表</summary>
    Task<List<FinishedPackagingAttachmentDto>> GetAttachmentsAsync(int id);

    /// <summary>上传照片附件</summary>
    Task<FinishedPackagingAttachmentDto> AddAttachmentAsync(int id, Stream content, string fileName, string contentType);

    /// <summary>读取附件内容；附件或文件不存在返回 null</summary>
    Task<AttachmentContent?> GetAttachmentContentAsync(int id, int attachmentId);

    /// <summary>删除照片附件（同时删除磁盘文件）</summary>
    Task DeleteAttachmentAsync(int id, int attachmentId);
}
