using MES.Core.Enums;

namespace MES.Data.Entities.Quality;

/// <summary>
/// NCR 不合格品报告 — 不合格品反馈、处置、分析、追责、纠正预防闭环
/// </summary>
public class Ncr : BaseEntity
{
    // ========== G1: 问题反馈 ==========

    /// <summary>
    /// 来源类型（<see cref="NcrPendingSourceType"/> 枚举名）：
    /// ProcessInspection / FinalInspection / NonconformingFeedback / InspectionPatrol；空 = 人工直接录入。
    /// </summary>
    public string? SourceType { get; set; }

    /// <summary>反馈日期</summary>
    public DateTime ReportDate { get; set; }

    /// <summary>工段（存英文 Key，展示走 SectionDisplayHelper）</summary>
    public string? SectionName { get; set; }

    /// <summary>反馈人</summary>
    public string? Reporter { get; set; }

    /// <summary>生产批号（用户输入）</summary>
    public string ProductionBatchNo { get; set; } = null!;

    // 工单号 / 厂内牌号 / 规格：建单时从生产批次固化快照（存档记录不随后续批次修改而变）。
    // 历史/导入数据快照为空时，查询层回退按 ProductionBatchNo 实时带出。

    /// <summary>工单号快照</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>厂内牌号快照</summary>
    public string? PlantGrade { get; set; }

    /// <summary>规格快照</summary>
    public string? Specification { get; set; }

    /// <summary>次品支数</summary>
    public int? DefectiveQuantity { get; set; }

    /// <summary>次品重量(kg，整数)</summary>
    public int? DefectiveWeight { get; set; }

    /// <summary>问题描述</summary>
    public string? ProblemDescription { get; set; }

    /// <summary>现场处理（自检反馈/巡检带出，可修改；其余来源为空）</summary>
    public string? OnSiteAction { get; set; }

    /// <summary>
    /// 来源自检反馈单ID（可空）。空 = 人工录入或由检验数据阈值触发创建；
    /// 有值 = 由该自检反馈单生成，该反馈单随即视为「已处理」（不再出现在待处理列表）。
    /// </summary>
    public int? NonconformingFeedbackId { get; set; }

    /// <summary>
    /// 来源巡检单ID（可空）。空 = 非巡检来源；
    /// 有值 = 由该巡检单「上报」生成，该巡检单随即视为「已上报」（不再出现在待处理列表）。
    /// </summary>
    public int? InspectionPatrolId { get; set; }

    /// <summary>
    /// 来源「待处理组」定位键（仅被动来源：过程检验/成品检验超阈值建单时写入）。
    /// 格式 = <c>{来源类型}|{生产批次Id}|{生产模式}|{成检类型}|{检验项目}|{检验记录Id}</c>，不适用段留空。
    /// 用于「待处理批次（超阈值遗漏）」去重：同组已建单则不再重复列出；人工上报来源为空。
    /// </summary>
    public string? SourceGroupKey { get; set; }

    // ========== G2: 不合格品处置 ==========

    /// <summary>处置方式（字典 NcrDisposalKey 英文 Key，多选逗号分隔：让步放行/返工/返整(新卡流转)/入在制库(可改制)/可入备库(尺寸偏差)/入次品库(修正改制)/入次品库(报废)/退货）</summary>
    public string? DisposalMethod { get; set; }

    /// <summary>处置备注</summary>
    public string? DisposalRemark { get; set; }

    /// <summary>处置完结日期</summary>
    public DateTime? DisposalCompleteDate { get; set; }

    /// <summary>确认人</summary>
    public string? DisposalConfirmer { get; set; }

    // ========== G3: 原因分析 ==========

    /// <summary>原因分析</summary>
    public string? RootCauseAnalysis { get; set; }

    /// <summary>事故严重程度</summary>
    public SeverityLevel? Severity { get; set; }

    /// <summary>分析确认人</summary>
    public string? AnalysisConfirmer { get; set; }

    /// <summary>确认日期</summary>
    public DateTime? AnalysisConfirmDate { get; set; }

    // ========== G4: 责任人及处理 ==========

    /// <summary>责任类别（字典 NcrResponsibilityKey 英文 Key）</summary>
    public string? ResponsibilityCategory { get; set; }

    /// <summary>责任单位/工段</summary>
    public string? ResponsibleDept { get; set; }

    /// <summary>生产责任人</summary>
    public string? ResponsiblePerson { get; set; }

    /// <summary>对责任人的处理</summary>
    public string? PersonDisposition { get; set; }

    /// <summary>确认人</summary>
    public string? PersonConfirmer { get; set; }

    /// <summary>责任人处理完结日期</summary>
    public DateTime? PersonCompleteDate { get; set; }

    // ========== G5: 纠正预防措施及结果验证 ==========

    /// <summary>纠正预防措施</summary>
    public string? CorrectiveAction { get; set; }

    /// <summary>计划人</summary>
    public string? ActionPlanner { get; set; }

    /// <summary>计划日期</summary>
    public DateTime? ActionPlanDate { get; set; }

    /// <summary>验证人</summary>
    public string? ActionVerifier { get; set; }

    /// <summary>验证日期</summary>
    public DateTime? ActionVerifyDate { get; set; }

    /// <summary>验证结论（通过/需整改/不适用）</summary>
    public VerifyResult? VerifyResult { get; set; }

    // ========== 状态 ==========

    /// <summary>
    /// NCR 状态（处理中/已关闭），登记即处理中
    /// </summary>
    public NcrStatus Status { get; set; } = NcrStatus.Processing;
}
