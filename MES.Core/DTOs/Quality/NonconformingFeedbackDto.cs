using System.ComponentModel.DataAnnotations;

namespace MES.Core.DTOs.Quality;

// ========== 自检反馈单 ==========

/// <summary>
/// 自检反馈单 DTO
/// </summary>
public class NonconformingFeedbackDto
{
    public int Id { get; set; }

    // ---------- G1: 反馈信息 ----------

    /// <summary>反馈日期</summary>
    public DateTime ReportDate { get; set; }

    /// <summary>反馈人</summary>
    public string Reporter { get; set; } = null!;

    /// <summary>数据来源（SCAN/MANUAL）</summary>
    public string? DataSource { get; set; }

    // ---------- G2: 位置信息 ----------

    public int ProductionBatchId { get; set; }

    /// <summary>生产批号</summary>
    public string ProductionBatchNo { get; set; } = null!;

    /// <summary>工单号（批次冗余）</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>订单号（服务端按生产批号实时带出，供工单进度树链接；无匹配为空）</summary>
    public string? SalesOrderNo { get; set; }

    public int ProcessGroupId { get; set; }

    /// <summary>生产模式名称（英文 Key）</summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>制造规格</summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>工段名称（英文 Key）</summary>
    public string? SectionName { get; set; }

    /// <summary>执行序号（随工段同空同有）</summary>
    public int? SequenceNumber { get; set; }

    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }

    // ---------- G3: 问题信息 ----------

    /// <summary>问题描述</summary>
    public string? ProblemDescription { get; set; }

    /// <summary>现场处理</summary>
    public string? OnSiteAction { get; set; }

    /// <summary>问题照片附件</summary>
    public List<NonconformingFeedbackAttachmentDto> Attachments { get; set; } = new();

    /// <summary>附件张数（列表页展示，详情页与 Attachments.Count 一致）</summary>
    public int AttachmentCount { get; set; }

    public DateTimeOffset CreatedTime { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }
}

/// <summary>
/// 自检反馈单附件 DTO
/// </summary>
public class NonconformingFeedbackAttachmentDto
{
    public int Id { get; set; }

    /// <summary>原始文件名</summary>
    public string FileName { get; set; } = null!;

    /// <summary>内容类型</summary>
    public string ContentType { get; set; } = null!;

    /// <summary>文件大小（字节）</summary>
    public long SizeBytes { get; set; }

    public int SortOrder { get; set; }

    public DateTimeOffset CreatedTime { get; set; }
}

/// <summary>
/// 创建自检反馈单请求
/// </summary>
public class CreateNonconformingFeedbackRequest
{
    [Required(ErrorMessage = "反馈日期不能为空")]
    public DateTime ReportDate { get; set; }

    /// <summary>
    /// 反馈人。⚠️ 不加 [Required]：扫码链（api/scan-quality）在请求到达服务层前补值，
    /// 加了会在补值之前被 [ApiController] 模型校验拦下并报「反馈人不能为空」；
    /// 取值口径 = 客户端所选优先，仅空白时回退登录账号（2026-12-12 由「无条件覆写」改为「补值」）；
    /// 非空校验在 NonconformingFeedbackService.CreateAsync（手工录入链路语义与文案不变）。
    /// </summary>
    [MaxLength(50)]
    public string Reporter { get; set; } = string.Empty;

    [MaxLength(10)]
    public string? DataSource { get; set; }

    [Required(ErrorMessage = "生产批号不能为空")]
    [MaxLength(50)]
    public string ProductionBatchNo { get; set; } = string.Empty;

    /// <summary>生产批次ID（可由 ProductionBatchNo 自动解析）</summary>
    public int ProductionBatchId { get; set; }

    /// <summary>生产模式ID（传0则由服务端按 生产批号+生产模式名+制造规格 解析）</summary>
    public int? ProcessGroupId { get; set; }

    [Required(ErrorMessage = "生产模式名称不能为空")]
    [MaxLength(50)]
    public string ProcessName { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? ManufacturingSpec { get; set; }

    /// <summary>工段名称（必填）</summary>
    [MaxLength(50)]
    public string? SectionName { get; set; }

    /// <summary>执行序号（传0或留空则由服务端从生产模式解析）</summary>
    public int? SequenceNumber { get; set; }

    /// <summary>问题描述（必填，服务层校验并 Trim）</summary>
    [MaxLength(500)]
    public string? ProblemDescription { get; set; }

    /// <summary>现场处理</summary>
    [MaxLength(500)]
    public string? OnSiteAction { get; set; }
}

/// <summary>
/// 更新自检反馈单请求
/// </summary>
public class UpdateNonconformingFeedbackRequest
{
    [Required(ErrorMessage = "反馈日期不能为空")]
    public DateTime ReportDate { get; set; }

    [MaxLength(50)]
    public string? Reporter { get; set; }

    [Required(ErrorMessage = "生产批号不能为空")]
    [MaxLength(50)]
    public string ProductionBatchNo { get; set; } = string.Empty;

    /// <summary>生产批次ID（可由 ProductionBatchNo 自动解析）</summary>
    public int ProductionBatchId { get; set; }

    public int? ProcessGroupId { get; set; }

    [MaxLength(50)]
    public string? ProcessName { get; set; }

    [MaxLength(100)]
    public string? ManufacturingSpec { get; set; }

    /// <summary>工段名称（必填）</summary>
    [MaxLength(50)]
    public string? SectionName { get; set; }

    public int? SequenceNumber { get; set; }

    /// <summary>问题描述（必填，服务层校验并 Trim）</summary>
    [MaxLength(500)]
    public string? ProblemDescription { get; set; }

    /// <summary>现场处理</summary>
    [MaxLength(500)]
    public string? OnSiteAction { get; set; }
}
