using MES.Core.Models;

using MES.Core.DTOs.Shared;
using MES.Core.DTOs.Quality;
namespace MES.Core.Interfaces.Quality;

/// <summary>
/// 检验记录服务接口（2026-10-18 由过程检验 + 成品检验合并）
/// </summary>
public interface IQualityInspectionRecordService
{
    /// <summary>
    /// 分页查询检验记录（过程检验 + 成品检验统一列表）
    /// </summary>
    Task<PagedResult<QualityInspectionRecordDto>> GetAllAsync(QueryParams query);

    /// <summary>
    /// 获取检验记录详情
    /// </summary>
    Task<QualityInspectionRecordDto?> GetByIdAsync(int id);

    /// <summary>
    /// 创建检验记录（按 SectionName 分派过程检验/成品检验校验链）
    /// </summary>
    Task<QualityInspectionRecordDto> CreateAsync(CreateQualityInspectionRecordRequest request);

    /// <summary>
    /// 更新检验记录
    /// </summary>
    Task<QualityInspectionRecordDto> UpdateAsync(int id, UpdateQualityInspectionRecordRequest request);

    /// <summary>
    /// 删除检验记录
    /// </summary>
    Task DeleteAsync(int id);

    /// <summary>
    /// 批量创建检验记录
    /// </summary>
    Task<List<QualityInspectionRecordDto>> BatchCreateAsync(List<CreateQualityInspectionRecordRequest> requests);

    /// <summary>
    /// 根据生产批号调取批次信息（用于新建页自动填充）
    /// </summary>
    Task<BatchLookupResultDto?> LookupBatchAsync(string batchNo);

    /// <summary>
    /// 获取筛选上下文（各列的 DISTINCT 值，用于 ExcelFilter）
    /// </summary>
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>批量打印选中记录</summary>
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef> columns);

    /// <summary>单据式打印选中记录（A4 竖版每条一页，含检验照片）</summary>
    Task<byte[]> PrintSelectedDocAsync(int[] ids);

    /// <summary>
    /// 实时健康汇总（按当前筛选条件统计成检类型与批次生产模式不符的生产批号）
    /// </summary>
    Task<QualityInspectionRecordHealthSummaryDto> GetHealthSummaryAsync(QueryParams query);

    /// <summary>
    /// 近日检验量汇总（按检验项目统计前6日/前3日/今日检验重量）
    /// </summary>
    Task<List<QualityInspectionRecentSummaryRowDto>> GetRecentSummaryAsync();

    /// <summary>
    /// 月度检验量汇总（按检验项目统计本年 1月~12月各月检验重量）
    /// </summary>
    Task<List<QualityInspectionMonthlySummaryRowDto>> GetMonthlySummaryAsync();

    // ---------- 照片附件 ----------

    /// <summary>单条记录照片上限（张，前端预校验用）</summary>
    int MaxAttachmentCount { get; }

    /// <summary>单张照片大小上限（字节，前端预校验用）</summary>
    long MaxAttachmentSizeBytes { get; }

    /// <summary>查询某条检验记录的照片列表</summary>
    Task<List<QualityInspectionRecordAttachmentDto>> GetAttachmentsAsync(int id);

    /// <summary>上传照片（超上限抛 BusinessException）</summary>
    Task<QualityInspectionRecordAttachmentDto> AddAttachmentAsync(
        int id, Stream content, string fileName, string contentType);

    /// <summary>读取照片内容（返回 null 表示记录或文件不存在）</summary>
    Task<AttachmentContent?> GetAttachmentContentAsync(int id, int attachmentId);

    /// <summary>删除照片（同时删除磁盘文件）</summary>
    Task DeleteAttachmentAsync(int id, int attachmentId);
}
