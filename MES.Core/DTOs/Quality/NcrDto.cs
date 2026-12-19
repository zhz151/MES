using MES.Core.Enums;

namespace MES.Core.DTOs.Quality;

// ========== 不合格品报告 NCR ==========

/// <summary>
/// NCR 不合格品报告 DTO
/// </summary>
public class NcrDto
{
    public int Id { get; set; }

    // G1: 问题反馈
    /// <summary>来源类型（<see cref="NcrPendingSourceType"/> 枚举名；空 = 人工直接录入）</summary>
    public string? SourceType { get; set; }
    public DateTime ReportDate { get; set; }
    /// <summary>工段（英文 Key，展示走 SectionDisplayHelper）</summary>
    public string? SectionName { get; set; }
    public string? Reporter { get; set; }
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>
    /// 生产批次 Id（服务端按 ProductionBatchNo 反查 ProductionBatch 回填；0=未匹配到批次，前端降级为纯文本不渲染链接）
    /// </summary>
    public int ProductionBatchId { get; set; }

    // 工单号/厂内牌号/规格：建单时固化快照（存档不随后续批次修改而变）；
    // 历史/导入数据快照为空时，服务端按 ProductionBatchNo 实时回退带出。
    public string? WorkOrderNo { get; set; }

    /// <summary>订单号（服务端按生产批号实时带出，供工单进度树链接；无匹配为空）</summary>
    public string? SalesOrderNo { get; set; }

    /// <summary>标准牌号（只读计算字段，不落库）</summary>
    public string? StandardGrade { get; set; }

    public string? PlantGrade { get; set; }
    public string? Specification { get; set; }
    public int? DefectiveQuantity { get; set; }
    public int? DefectiveWeight { get; set; }
    public string? ProblemDescription { get; set; }

    /// <summary>现场处理（自检反馈/巡检带出，可修改）</summary>
    public string? OnSiteAction { get; set; }

    /// <summary>来源待处理组定位键（被动来源建单时写入，用于待处理批次去重）</summary>
    public string? SourceGroupKey { get; set; }

    /// <summary>
    /// 来源自检反馈单 Id（可空）。有值 = 本单由该自检反馈单生成，
    /// 该反馈单随即视为「已处理」（不再出现在待处理列表）。
    /// </summary>
    public int? NonconformingFeedbackId { get; set; }

    /// <summary>
    /// 来源巡检单 Id（可空）。有值 = 本单由该巡检单「上报」生成，
    /// 该巡检单随即视为「已上报」（不再出现在待处理列表）。
    /// </summary>
    public int? InspectionPatrolId { get; set; }

    /// <summary>
    /// 来源关联照片张数（服务端列表查询时按来源记录归集填充；0 = 无来源照片或来源无照片）。
    /// 列表「照片」列据此决定是否渲染查看入口。
    /// </summary>
    public int SourcePhotoCount { get; set; }

    // G2: 不合格品处置
    /// <summary>处置方式（字典 NcrDisposalKey 英文 Key，多选逗号分隔）</summary>
    public string? DisposalMethod { get; set; }
    public string? DisposalRemark { get; set; }
    public DateTime? DisposalCompleteDate { get; set; }
    /// <summary>确认人</summary>
    public string? DisposalConfirmer { get; set; }

    // G3: 原因分析
    public string? RootCauseAnalysis { get; set; }
    public SeverityLevel? Severity { get; set; }
    public string? AnalysisConfirmer { get; set; }
    public DateTime? AnalysisConfirmDate { get; set; }

    // G4: 责任人及处理
    public string? ResponsibilityCategory { get; set; }
    public string? ResponsibleDept { get; set; }
    public string? ResponsiblePerson { get; set; }
    public string? PersonDisposition { get; set; }
    /// <summary>确认人</summary>
    public string? PersonConfirmer { get; set; }
    public DateTime? PersonCompleteDate { get; set; }

    // G5: 纠正预防措施及结果验证
    public string? CorrectiveAction { get; set; }
    public string? ActionPlanner { get; set; }
    public DateTime? ActionPlanDate { get; set; }
    public string? ActionVerifier { get; set; }
    public DateTime? ActionVerifyDate { get; set; }
    public VerifyResult? VerifyResult { get; set; }

    // 状态
    public NcrStatus Status { get; set; }

    // 审计
    public DateTimeOffset CreatedTime { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }
}

/// <summary>
/// 创建 NCR 请求
/// </summary>
public class CreateNcrRequest
{
    // G1: 问题反馈
    /// <summary>来源类型（<see cref="NcrPendingSourceType"/> 枚举名；空 = 人工直接录入）</summary>
    public string? SourceType { get; set; }
    public DateTime ReportDate { get; set; }
    /// <summary>工段（英文 Key）</summary>
    public string? SectionName { get; set; }
    public string? Reporter { get; set; }
    public string ProductionBatchNo { get; set; } = string.Empty;
    // 以下三列由服务端按生产批号固化快照；前端传值被忽略，历史快照为空时按批次实时回退
    public string? WorkOrderNo { get; set; }
    public string? PlantGrade { get; set; }
    public string? Specification { get; set; }
    public int? DefectiveQuantity { get; set; }
    public int? DefectiveWeight { get; set; }
    public string? ProblemDescription { get; set; }

    /// <summary>现场处理（由「待处理批次」中的自检反馈/巡检行带出，可修改）</summary>
    public string? OnSiteAction { get; set; }

    /// <summary>来源待处理组定位键（被动来源由「待处理批次」行带出，用于后续去重；人工上报来源留空）</summary>
    public string? SourceGroupKey { get; set; }

    /// <summary>来源自检反馈单 Id（由「待处理批次」中的自检反馈行创建时回传）</summary>
    public int? NonconformingFeedbackId { get; set; }

    /// <summary>来源巡检单 Id（由「待处理批次」中的巡检行创建时回传）</summary>
    public int? InspectionPatrolId { get; set; }

    /// <summary>登记状态（仅允许 Ignored；留空按处理中；用于「忽略」动作登记即忽略）</summary>
    public NcrStatus? Status { get; set; }

    // G2: 不合格品处置
    /// <summary>处置方式（字典 NcrDisposalKey 英文 Key，多选逗号分隔，人工判定）</summary>
    public string? DisposalMethod { get; set; }
    public string? DisposalRemark { get; set; }
    public DateTime? DisposalCompleteDate { get; set; }
    /// <summary>确认人</summary>
    public string? DisposalConfirmer { get; set; }

    // G3: 原因分析
    public string? RootCauseAnalysis { get; set; }
    public SeverityLevel? Severity { get; set; }
    public string? AnalysisConfirmer { get; set; }
    public DateTime? AnalysisConfirmDate { get; set; }

    // G4: 责任人及处理
    public string? ResponsibilityCategory { get; set; }
    public string? ResponsibleDept { get; set; }
    public string? ResponsiblePerson { get; set; }
    public string? PersonDisposition { get; set; }
    /// <summary>确认人</summary>
    public string? PersonConfirmer { get; set; }
    public DateTime? PersonCompleteDate { get; set; }

    // G5: 纠正预防措施及结果验证
    public string? CorrectiveAction { get; set; }
    public string? ActionPlanner { get; set; }
    public DateTime? ActionPlanDate { get; set; }
    public string? ActionVerifier { get; set; }
    public DateTime? ActionVerifyDate { get; set; }
    public VerifyResult? VerifyResult { get; set; }
}

/// <summary>
/// 更新 NCR 请求（编辑页用）
/// </summary>
public class UpdateNcrRequest
{
    // G1: 问题反馈
    /// <summary>来源类型（只读展示，服务端保留原值）</summary>
    public string? SourceType { get; set; }
    public DateTime ReportDate { get; set; }
    /// <summary>工段（英文 Key）</summary>
    public string? SectionName { get; set; }
    public string? Reporter { get; set; }
    // 工单号/厂内牌号/规格：前端只读展示（来源=批次带出），服务端忽略其值、不覆盖已固化快照
    public string? WorkOrderNo { get; set; }
    public string? PlantGrade { get; set; }
    public string? Specification { get; set; }
    public int? DefectiveQuantity { get; set; }
    public int? DefectiveWeight { get; set; }
    public string? ProblemDescription { get; set; }

    /// <summary>现场处理</summary>
    public string? OnSiteAction { get; set; }

    // G2: 不合格品处置
    /// <summary>处置方式（字典 NcrDisposalKey 英文 Key，多选逗号分隔；流向为只读字段，编辑时不可改）</summary>
    public string? DisposalMethod { get; set; }
    public string? DisposalRemark { get; set; }
    public DateTime? DisposalCompleteDate { get; set; }
    /// <summary>确认人</summary>
    public string? DisposalConfirmer { get; set; }

    // G3: 原因分析
    public string? RootCauseAnalysis { get; set; }
    public SeverityLevel? Severity { get; set; }
    public string? AnalysisConfirmer { get; set; }
    public DateTime? AnalysisConfirmDate { get; set; }

    // G4: 责任人及处理
    public string? ResponsibilityCategory { get; set; }
    public string? ResponsibleDept { get; set; }
    public string? ResponsiblePerson { get; set; }
    public string? PersonDisposition { get; set; }
    /// <summary>确认人</summary>
    public string? PersonConfirmer { get; set; }
    public DateTime? PersonCompleteDate { get; set; }

    // G5: 纠正预防措施及结果验证
    public string? CorrectiveAction { get; set; }
    public string? ActionPlanner { get; set; }
    public DateTime? ActionPlanDate { get; set; }
    public string? ActionVerifier { get; set; }
    public DateTime? ActionVerifyDate { get; set; }
    public VerifyResult? VerifyResult { get; set; }
}

/// <summary>
/// 状态变更请求
/// </summary>
public class UpdateNcrStatusRequest
{
    public NcrStatus Status { get; set; }
}

/// <summary>
/// 批次调取结果DTO（用于新建页自动填充）
/// </summary>
public class NcrLookupResultDto
{
    /// <summary>批次主键（建单页「生产批号」尾部图标据此打开「批次执行进度」卡片；未匹配到批次时为 0）</summary>
    public int ProductionBatchId { get; set; }

    public string? WorkOrderNo { get; set; }
    public string? SalesOrderNo { get; set; }
    public string? TagNo { get; set; }
    public string? PlantGrade { get; set; }
    public string? Specification { get; set; }

    /// <summary>该批次检验记录的次品支数合计（手动输入生产批号时自动填入）</summary>
    public int? DefectiveQuantity { get; set; }

    /// <summary>该批次检验记录的次品重量合计（kg；过程检验取理论重量、成品检验取实际重量）</summary>
    public int? DefectiveWeight { get; set; }
}

/// <summary>
/// NCR 来源照片分组：一条检验记录（或一张自检反馈单）为一组。
/// 建单/编辑页「生产批号」旁的照片入口据此弹窗展示（只读）；无照片的记录不产生分组。
/// </summary>
public class NcrSourcePhotoGroupDto
{
    /// <summary>
    /// 来源类型（<see cref="MES.Core.Enums.NcrPendingSourceType"/> 枚举名）：
    /// ProcessInspection / FinalInspection / NonconformingFeedback
    /// </summary>
    public string Kind { get; set; } = null!;

    /// <summary>来源记录主键（检验记录 Id / 自检反馈单 Id；前端据此下载照片字节）</summary>
    public int RecordId { get; set; }

    /// <summary>记录日期（检验日期 / 反馈日期；前端拼分组标题用）</summary>
    public DateTime? RecordDate { get; set; }

    /// <summary>检验员（自检反馈来源为空）</summary>
    public string? Inspector { get; set; }

    /// <summary>该记录的照片（已按排序号排序）</summary>
    public List<NcrSourcePhotoDto> Photos { get; set; } = new();
}

/// <summary>NCR 来源照片（仅元数据；字节由前端按记录 Id + 附件 Id 走各模块既有附件接口下载）</summary>
public class NcrSourcePhotoDto
{
    public int AttachmentId { get; set; }
    public string FileName { get; set; } = null!;
    public string ContentType { get; set; } = null!;
}
