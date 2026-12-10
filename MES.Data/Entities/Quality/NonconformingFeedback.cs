using MES.Core.Enums;
using MES.Data.Entities.Batch;

namespace MES.Data.Entities.Quality;

/// <summary>
/// 不合格反馈单（自检反馈）— 只登记问题（谁、何时、哪道生产模式工段、什么问题 + 问题照片），
/// <b>不带任何处理状态</b>：处置方式与处置闭环全部由质量负责人在「不合格报告（Ncr）」中完成，
/// 本单是否「已处理」由「是否已生成 Ncr」（<see cref="Ncr.NonconformingFeedbackId"/>）判定。
/// 记录模式对齐生产记录（批次冗余 + 生产模式/工段）。
/// </summary>
public class NonconformingFeedback : BaseEntity
{
    // ========== G1: 反馈信息 ==========

    /// <summary>
    /// 反馈日期
    /// </summary>
    public DateTime ReportDate { get; set; }

    /// <summary>
    /// 反馈人
    /// </summary>
    public string Reporter { get; set; } = null!;

    /// <summary>
    /// 数据来源（SCAN=扫码报工，MANUAL=手动录入），默认 MANUAL
    /// </summary>
    public string? DataSource { get; set; }

    /// <summary>
    /// 来源类型（<see cref="NonconformingFeedbackSourceType"/> 枚举名）。
    /// 2026-12-10 起本模块只做「生产工段自报」，新数据恒为 ProductionSection；
    /// 枚举与字段保留以兼容存量与导入导出。
    /// </summary>
    public string SourceType { get; set; } = null!;

    // ========== G2: 位置信息 ==========

    /// <summary>
    /// 关联生产批次ID
    /// </summary>
    public int ProductionBatchId { get; set; }

    /// <summary>
    /// 生产批号
    /// </summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>
    /// 工单号（从批次冗余）
    /// </summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>
    /// 关联生产模式ID
    /// </summary>
    public int ProcessGroupId { get; set; }

    /// <summary>
    /// 生产模式名称（从生产模式冗余，存英文 Key）
    /// </summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>
    /// 制造规格（从生产模式冗余）
    /// </summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>
    /// 工段名称（如"冷轧拔""矫直"，存英文 Key）。自检反馈必填。
    /// </summary>
    public string? SectionName { get; set; }

    /// <summary>
    /// 执行序号（来自生产模式中该工段的顺序值）。随 <see cref="SectionName"/> 同空同有。
    /// </summary>
    public int? SequenceNumber { get; set; }

    /// <summary>
    /// 产类（荒管/在制/成品，系统自动计算，存英文 Key）
    /// </summary>
    public string? ProductStatus { get; set; }

    /// <summary>
    /// 工厂牌号（从批次冗余）
    /// </summary>
    public string? PlantGrade { get; set; }

    // ========== G3: 问题信息 ==========

    /// <summary>
    /// 问题描述
    /// </summary>
    public string? ProblemDescription { get; set; }

    // ========== 导航属性 ==========

    /// <summary>
    /// 所属生产批次
    /// </summary>
    public ProductionBatch ProductionBatch { get; set; } = null!;

    /// <summary>
    /// 所属生产模式
    /// </summary>
    public ProcessGroup ProcessGroup { get; set; } = null!;

    /// <summary>
    /// 问题照片附件
    /// </summary>
    public List<NonconformingFeedbackAttachment> Attachments { get; set; } = new();
}
