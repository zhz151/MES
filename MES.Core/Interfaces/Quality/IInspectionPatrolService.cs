using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.Models;

namespace MES.Core.Interfaces.Quality;

/// <summary>
/// 巡检单服务 — 质量检验的一种类型（过程巡检记录：巡检内容 + 结果判定 + 现场处理 + 上报）
/// </summary>
public interface IInspectionPatrolService
{
    Task<PagedResult<InspectionPatrolDto>> GetAllAsync(QueryParams query);

    Task<InspectionPatrolDto?> GetByIdAsync(int id);

    Task<InspectionPatrolDto> CreateAsync(CreateInspectionPatrolRequest request);

    Task<InspectionPatrolDto> UpdateAsync(int id, UpdateInspectionPatrolRequest request);

    Task DeleteAsync(int id);

    /// <summary>
    /// 按「批次 + 生产模式 + 工段」查询巡检单（扫码定位用），按新→旧。
    /// </summary>
    Task<List<InspectionPatrolDto>> GetByKeyAsync(string batchNo, int processGroupId, string sectionName);

    /// <summary>各列去重值，用于 ExcelFilter 下拉</summary>
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>按生产批号查询批次信息（前端自动带出工单号/牌号/规格/生产模式）</summary>
    Task<InspectionPatrolLookupResultDto?> LookupBatchAsync(string batchNo);

    /// <summary>在产单位·车间候选（区域车间档案 ∪ 委外单位档案，允许手填档案外值）</summary>
    Task<InspectionPatrolPositionOptionsDto> GetPositionOptionsAsync();

    // ---------- 附件 ----------

    /// <summary>查询某条巡检单的附件列表</summary>
    Task<List<InspectionPatrolAttachmentDto>> GetAttachmentsAsync(int patrolId);

    /// <summary>上传附件（按 PhotoType 分类型限张数）</summary>
    Task<InspectionPatrolAttachmentDto> AddAttachmentAsync(
        int patrolId, string photoType, Stream content, string fileName, string contentType);

    /// <summary>读取附件内容（返回 null 表示记录或文件不存在）</summary>
    Task<AttachmentContent?> GetAttachmentContentAsync(int patrolId, int attachmentId);

    /// <summary>删除附件（同时删除磁盘文件）</summary>
    Task DeleteAttachmentAsync(int patrolId, int attachmentId);

    /// <summary>生成单条巡检单打印 PDF（含照片原图，生产模式/工段名称转中文）</summary>
    Task<byte[]> GetPrintPdfAsync(int patrolId);

    /// <summary>按巡检单 Id 批量打印列表（生成 PDF 字节流）</summary>
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null);

    /// <summary>每类照片张数上限（前端预校验用）</summary>
    int MaxAttachmentPerType { get; }

    /// <summary>单文件大小上限（字节，前端预校验用）</summary>
    long MaxAttachmentSizeBytes { get; }
}

/// <summary>
/// 巡检单 — 生产批号带出结果
/// </summary>
public class InspectionPatrolLookupResultDto
{
    public int ProductionBatchId { get; set; }
    public string ProductionBatchNo { get; set; } = null!;
    public string? WorkOrderNo { get; set; }
    public string? PlantGrade { get; set; }

    /// <summary>批次当前委外单位（非空 = 委外在产，前端带出「在产单位/车间」默认值）</summary>
    public string? CurrentOutsource { get; set; }

    // ---------- 当前位置建议（默认定位：在产当前工段 / 待产下一工段） ----------

    /// <summary>建议巡检工段所属生产模式 Id（解析不到为 null）</summary>
    public int? SuggestedProcessGroupId { get; set; }

    /// <summary>建议巡检工段 Key（英文；解析不到为 null）</summary>
    public string? SuggestedSectionKey { get; set; }

    /// <summary>建议工段位置：true=待产（当前工段已完工/批次未开工）、false=在产</summary>
    public bool SuggestedIsPending { get; set; }

    /// <summary>该批次全部生产模式（供前端选 生产模式名称/制造规格/工段名称）</summary>
    public List<InspectionPatrolProcessGroupOption> ProcessGroups { get; set; } = new();
}

/// <summary>
/// 生产批号带出 — 生产模式选项
/// </summary>
public class InspectionPatrolProcessGroupOption
{
    public int ProcessGroupId { get; set; }

    /// <summary>生产模式名称（英文 Key）</summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>制造规格</summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>该生产模式下的工段（英文 Key，按执行顺序）</summary>
    public List<string> Sections { get; set; } = new();
}

/// <summary>
/// 巡检单 — 在产信息候选（前端下拉用，存档仍为文本）
/// </summary>
public class InspectionPatrolPositionOptionsDto
{
    /// <summary>在产单位/车间候选（区域车间档案 ∪ 委外单位档案，去重保序，允许手填档案外值）</summary>
    public List<string> ProductionUnits { get; set; } = new();
}
