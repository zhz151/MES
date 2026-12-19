using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.Models;

namespace MES.Core.Interfaces.Quality;

/// <summary>
/// 自检反馈单服务 — 只登记问题（含问题照片）。<b>不带处理状态</b>：
/// 处置由质量负责人在「不合格报告（Ncr）」中完成，本单「已处理」= 已由该单生成 Ncr
/// （见 <c>Ncr.NonconformingFeedbackId</c>，待处理列表按此过滤）。
/// </summary>
public interface INonconformingFeedbackService
{
    Task<PagedResult<NonconformingFeedbackDto>> GetAllAsync(QueryParams query);

    Task<NonconformingFeedbackDto?> GetByIdAsync(int id);

    Task<NonconformingFeedbackDto> CreateAsync(CreateNonconformingFeedbackRequest request);

    Task<NonconformingFeedbackDto> UpdateAsync(int id, UpdateNonconformingFeedbackRequest request);

    Task DeleteAsync(int id);

    /// <summary>各列去重值，用于 ExcelFilter 下拉</summary>
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>按生产批号查询批次信息（前端自动带出工单号/牌号/规格/生产模式）</summary>
    Task<NonconformingFeedbackLookupResultDto?> LookupBatchAsync(string batchNo);

    // ---------- 附件 ----------

    /// <summary>查询某条反馈单的附件列表</summary>
    Task<List<NonconformingFeedbackAttachmentDto>> GetAttachmentsAsync(int feedbackId);

    /// <summary>上传附件（登记方与处置方均可）</summary>
    Task<NonconformingFeedbackAttachmentDto> AddAttachmentAsync(
        int feedbackId, Stream content, string fileName, string contentType);

    /// <summary>读取附件内容（返回 null 表示记录或文件不存在）</summary>
    Task<AttachmentContent?> GetAttachmentContentAsync(int feedbackId, int attachmentId);

    /// <summary>删除附件（同时删除磁盘文件）</summary>
    Task DeleteAttachmentAsync(int feedbackId, int attachmentId);

    /// <summary>生成单条自检反馈单打印 PDF（含问题照片原图，生产模式/工段名称转中文）</summary>
    Task<byte[]> GetPrintPdfAsync(int feedbackId);

    /// <summary>按自检反馈单 Id 批量打印列表（生成 PDF 字节流）</summary>
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null);

    /// <summary>附件张数上限（前端预校验用）</summary>
    int MaxAttachmentCount { get; }

    /// <summary>单文件大小上限（字节，前端预校验用）</summary>
    long MaxAttachmentSizeBytes { get; }
}

/// <summary>
/// 附件内容（供 Controller 直接回写响应流）
/// </summary>
public class AttachmentContent
{
    public byte[] Content { get; set; } = Array.Empty<byte>();
    public string ContentType { get; set; } = "application/octet-stream";
    public string FileName { get; set; } = "attachment";
}

/// <summary>
/// 自检反馈单 — 生产批号带出结果
/// </summary>
public class NonconformingFeedbackLookupResultDto
{
    public int ProductionBatchId { get; set; }
    public string ProductionBatchNo { get; set; } = null!;
    public string? WorkOrderNo { get; set; }
    public string? PlantGrade { get; set; }

    /// <summary>
    /// 该批次是否存在「附加成检」生产模式 —— 成品检验档据此推导成检类型显示：
    /// 有附加成检 → 附加成检生产模式=成检、其余生产模式无成检类型（显示 "-"）；无附加成检 → 全部=成检。
    /// </summary>
    public bool HasAdditionalFinalInspection { get; set; }

    /// <summary>该批次全部生产模式（供前端选 生产模式名称/制造规格/工段名称）</summary>
    public List<NonconformingFeedbackProcessGroupOption> ProcessGroups { get; set; } = new();

    /// <summary>
    /// 批次当前位置建议（与「巡检」「生产执行计划」同口径）：<br/>
    /// 当前工段未完工 → 当前工段（在产）；已完工/尚未开工 → 下一工段（待产）。<br/>
    /// 仅作录入默认值与置顶顺序建议，前端仍须保留全部生产模式/工段供用户改选；
    /// 解析不到时三个字段均为空/false。
    /// </summary>
    public int? SuggestedProcessGroupId { get; set; }

    /// <summary>建议工段（英文 Key），与 <see cref="SuggestedProcessGroupId"/> 成对</summary>
    public string? SuggestedSectionKey { get; set; }

    /// <summary>建议定位是否为「待产」（true=待产下一工段，false=在产当前工段）</summary>
    public bool SuggestedIsPending { get; set; }
}

/// <summary>
/// 生产批号带出 — 生产模式选项
/// </summary>
public class NonconformingFeedbackProcessGroupOption
{
    public int ProcessGroupId { get; set; }

    /// <summary>生产模式名称（英文 Key）</summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>制造规格</summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>该生产模式下的工段（英文 Key，按执行顺序）</summary>
    public List<string> Sections { get; set; } = new();
}
