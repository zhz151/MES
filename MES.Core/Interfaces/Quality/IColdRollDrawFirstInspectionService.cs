using MES.Core.DTOs.Quality;
using MES.Core.DTOs.Shared;
using MES.Core.Models;

namespace MES.Core.Interfaces.Quality;

/// <summary>
/// 轧拉首检服务 — 冷轧/冷拔操作开始时操作人自检记录（含首检照片）。
/// 仿自检（NonconformingFeedback），但<b>不联动不合格报告（NCR）</b>。
/// </summary>
public interface IColdRollDrawFirstInspectionService
{
    Task<PagedResult<ColdRollDrawFirstInspectionDto>> GetAllAsync(QueryParams query);

    Task<ColdRollDrawFirstInspectionDto?> GetByIdAsync(int id);

    Task<ColdRollDrawFirstInspectionDto> CreateAsync(CreateColdRollDrawFirstInspectionRequest request);

    Task<ColdRollDrawFirstInspectionDto> UpdateAsync(int id, UpdateColdRollDrawFirstInspectionRequest request);

    Task DeleteAsync(int id);

    /// <summary>各列去重值，用于 ExcelFilter 下拉</summary>
    Task<Dictionary<string, List<string>>> GetFilterContextsAsync();

    /// <summary>按生产批号查询批次信息（前端自动带出工单号/牌号/规格/生产模式）</summary>
    Task<ColdRollDrawFirstInspectionLookupResultDto?> LookupBatchAsync(string batchNo);

    // ---------- 附件 ----------

    /// <summary>查询某条首检记录的附件列表</summary>
    Task<List<ColdRollDrawFirstInspectionAttachmentDto>> GetAttachmentsAsync(int firstInspectionId);

    /// <summary>上传附件</summary>
    Task<ColdRollDrawFirstInspectionAttachmentDto> AddAttachmentAsync(
        int firstInspectionId, Stream content, string fileName, string contentType);

    /// <summary>读取附件内容（返回 null 表示记录或文件不存在）</summary>
    Task<AttachmentContent?> GetAttachmentContentAsync(int firstInspectionId, int attachmentId);

    /// <summary>删除附件（同时删除磁盘文件）</summary>
    Task DeleteAttachmentAsync(int firstInspectionId, int attachmentId);

    /// <summary>生成单条轧拉首检打印 PDF（含首检照片原图，生产模式/工段名称转中文）</summary>
    Task<byte[]> GetPrintPdfAsync(int firstInspectionId);

    /// <summary>按轧拉首检 Id 批量打印列表（生成 PDF 字节流）</summary>
    Task<byte[]> PrintBatchAsync(int[] ids, List<PrintColumnDef>? columns = null);

    /// <summary>
    /// 设备轧拉看板（2026-12-23，仅需登录）：设备台账关联工段含「冷轧 / 冷拔」的设备，
    /// 仅取扫码登记（SCAN）的轧拉首检与冷轧/冷拔报工记录，取两时间最大值；
    /// 窗口小时数取配置 EquipmentThreshold/ScanActiveWindowHours（默认 12），超窗或无记录 → 设备空置；
    /// 按区域车间 → 设备名称排序。
    /// </summary>
    /// <param name="now">当前时间（单测可传入固定时间；null = 服务器当前时间）</param>
    Task<List<ColdRollDrawEquipmentBoardDto>> GetEquipmentBoardAsync(DateTime? now = null);

    /// <summary>附件张数上限（前端预校验用）</summary>
    int MaxAttachmentCount { get; }

    /// <summary>单文件大小上限（字节，前端预校验用）</summary>
    long MaxAttachmentSizeBytes { get; }
}

/// <summary>
/// 轧拉首检 — 生产批号带出结果
/// </summary>
public class ColdRollDrawFirstInspectionLookupResultDto
{
    public int ProductionBatchId { get; set; }
    public string ProductionBatchNo { get; set; } = null!;
    public string? WorkOrderNo { get; set; }
    public string? PlantGrade { get; set; }

    /// <summary>该批次全部生产模式（供前端选 生产模式名称/制造规格）</summary>
    public List<ColdRollDrawFirstInspectionProcessGroupOption> ProcessGroups { get; set; } = new();

    /// <summary>批次当前位置建议生产模式ID（解析不到为空）</summary>
    public int? SuggestedProcessGroupId { get; set; }

    /// <summary>建议工段（英文 Key），与 <see cref="SuggestedProcessGroupId"/> 成对</summary>
    public string? SuggestedSectionKey { get; set; }

    /// <summary>建议定位是否为「待产」</summary>
    public bool SuggestedIsPending { get; set; }
}

/// <summary>
/// 生产批号带出 — 生产模式选项
/// </summary>
public class ColdRollDrawFirstInspectionProcessGroupOption
{
    public int ProcessGroupId { get; set; }

    /// <summary>生产模式名称（英文 Key）</summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>制造规格</summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>该生产模式下的工段（英文 Key，按执行顺序）</summary>
    public List<string> Sections { get; set; } = new();
}
