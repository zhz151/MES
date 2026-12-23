using MES.Core.DTOs.Quality;

namespace MES.Core.Interfaces.Quality;

/// <summary>
/// 扫码链质量服务 — 「巡检」「自检反馈」的扫码报工入口（仅需登录，不走质量角色档）。
///
/// 与质量模块正常入口的差异：
/// 1. <b>不扫工位码、不扫员工码</b>：直接扫批次码，再由扫码人选择「生产模式 + 工段」；
/// 2. <b>操作人实名 = 当前登录账号</b>：服务端按登录名反查员工档案（用户名=工号）取真实姓名，
///    写入 巡检人 / 反馈人，客户端传入的同名字段一律被覆盖（防篡改）；
/// 3. 数据来源固定写 "SCAN"。
/// </summary>
public interface IScanQualityService
{
    /// <summary>当前扫码人真实姓名（登录名 → 员工档案姓名，查不到时回退登录名）</summary>
    Task<string> GetCurrentOperatorNameAsync();

    // ---------- 巡检 ----------

    /// <summary>按「批次 + 生产模式 + 工段」定位巡检单，新→旧</summary>
    Task<List<InspectionPatrolDto>> GetPatrolsByKeyAsync(string batchNo, int processGroupId, string sectionName);

    /// <summary>巡检单详情（含附件列表）</summary>
    Task<InspectionPatrolDto?> GetPatrolAsync(int id);

    /// <summary>扫码新建巡检单（巡检人 = 当前登录人，数据来源 = SCAN）</summary>
    Task<InspectionPatrolDto> CreatePatrolAsync(CreateInspectionPatrolRequest request);

    /// <summary>上传巡检照片（photoType 见 InspectionPatrolPhotoTypes）</summary>
    Task<InspectionPatrolAttachmentDto> AddPatrolAttachmentAsync(
        int patrolId, string photoType, Stream content, string fileName, string contentType);

    /// <summary>读取巡检照片字节（返回 null 表示记录或文件不存在）</summary>
    Task<AttachmentContent?> GetPatrolAttachmentContentAsync(int patrolId, int attachmentId);

    /// <summary>删除巡检照片（同时删除磁盘文件）</summary>
    Task DeletePatrolAttachmentAsync(int patrolId, int attachmentId);

    /// <summary>按生产批号查询批次信息（生产模式下拉用）</summary>
    Task<InspectionPatrolLookupResultDto?> LookupPatrolBatchAsync(string batchNo);

    /// <summary>在产单位/车间 候选（委外单位档案）</summary>
    Task<InspectionPatrolPositionOptionsDto> GetPatrolPositionOptionsAsync();

    // ---------- 自检反馈 ----------

    /// <summary>扫码新建自检反馈单（反馈人 = 当前登录人，数据来源 = SCAN）</summary>
    Task<NonconformingFeedbackDto> CreateFeedbackAsync(CreateNonconformingFeedbackRequest request);

    /// <summary>上传问题照片</summary>
    Task<NonconformingFeedbackAttachmentDto> AddFeedbackAttachmentAsync(
        int feedbackId, Stream content, string fileName, string contentType);

    /// <summary>读取问题照片字节（返回 null 表示记录或文件不存在）</summary>
    Task<AttachmentContent?> GetFeedbackAttachmentContentAsync(int feedbackId, int attachmentId);

    /// <summary>删除问题照片（同时删除磁盘文件）</summary>
    Task DeleteFeedbackAttachmentAsync(int feedbackId, int attachmentId);

    /// <summary>按生产批号查询批次信息（生产模式下拉用）</summary>
    Task<NonconformingFeedbackLookupResultDto?> LookupFeedbackBatchAsync(string batchNo);

    // ---------- 轧拉首检 ----------

    /// <summary>按生产批号调取批次信息（工单号/工厂牌号/生产模式）</summary>
    Task<ColdRollDrawFirstInspectionLookupResultDto?> LookupFirstInspectionBatchAsync(string batchNo);

    /// <summary>扫码新建轧拉首检（操作人留空时回退当前登录人，数据来源 = SCAN）</summary>
    Task<ColdRollDrawFirstInspectionDto> CreateFirstInspectionAsync(CreateColdRollDrawFirstInspectionRequest request);

    /// <summary>上传首检照片</summary>
    Task<ColdRollDrawFirstInspectionAttachmentDto> AddFirstInspectionAttachmentAsync(
        int firstInspectionId, Stream content, string fileName, string contentType);

    /// <summary>读取首检照片字节（返回 null 表示记录或文件不存在）</summary>
    Task<AttachmentContent?> GetFirstInspectionAttachmentContentAsync(int firstInspectionId, int attachmentId);

    /// <summary>删除首检照片（同时删除磁盘文件）</summary>
    Task DeleteFirstInspectionAttachmentAsync(int firstInspectionId, int attachmentId);
}
