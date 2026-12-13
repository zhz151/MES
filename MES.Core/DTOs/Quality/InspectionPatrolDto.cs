using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Core.DTOs.Quality;

// ========== 巡检单 ==========

/// <summary>
/// 巡检单 DTO
/// </summary>
public class InspectionPatrolDto
{
    public int Id { get; set; }

    // ---------- G1: 巡检信息 ----------

    /// <summary>巡检日期</summary>
    public DateTime PatrolDate { get; set; }

    /// <summary>巡检人</summary>
    public string Inspector { get; set; } = null!;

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
    public string SectionName { get; set; } = null!;

    public int SequenceNumber { get; set; }

    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }

    /// <summary>在产单位/车间</summary>
    public string? ProductionUnit { get; set; }

    // ---------- G3: 巡检结果 ----------

    /// <summary>巡检内容描述（合并原「巡检项 + 巡检数据」）</summary>
    public string InspectionContent { get; set; } = null!;

    /// <summary>结果判定（合格 / 不合格）</summary>
    public InspectionResultJudgment ResultJudgment { get; set; }

    /// <summary>现场处理（不合格时填写）</summary>
    public string? OnSiteAction { get; set; }

    /// <summary>上报（仅不合格可选：推送为不合格报告）</summary>
    public bool NeedReportToNcr { get; set; }

    // ---------- 附件 ----------

    /// <summary>照片附件</summary>
    public List<InspectionPatrolAttachmentDto> Attachments { get; set; } = new();

    /// <summary>照片总张数（列表页展示）</summary>
    public int AttachmentCount { get; set; }

    public DateTimeOffset CreatedTime { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }
}

/// <summary>
/// 巡检单附件 DTO
/// </summary>
public class InspectionPatrolAttachmentDto
{
    public int Id { get; set; }

    /// <summary>照片类型（Patrol=巡检照片）</summary>
    public string PhotoType { get; set; } = null!;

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
/// 创建巡检单请求
/// </summary>
public class CreateInspectionPatrolRequest
{
    [Required(ErrorMessage = "巡检日期不能为空")]
    public DateTime PatrolDate { get; set; }

    /// <summary>
    /// 巡检人。⚠️ 不加 [Required]：扫码链（api/scan-quality）在请求到达服务层前补值，
    /// 加了会在补值之前被 [ApiController] 模型校验拦下并报「巡检人不能为空」；
    /// 取值口径 = 客户端所选优先，仅空白时回退登录账号（2026-12-12 由「无条件覆写」改为「补值」）；
    /// 非空校验在 InspectionPatrolService.CreateAsync（手工录入链路语义与文案不变）。
    /// </summary>
    [MaxLength(50)]
    public string Inspector { get; set; } = string.Empty;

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

    [Required(ErrorMessage = "工段名称不能为空")]
    [MaxLength(50)]
    public string SectionName { get; set; } = string.Empty;

    /// <summary>执行序号（传0则由服务端从生产模式解析）</summary>
    public int SequenceNumber { get; set; }

    [MaxLength(100)]
    public string? ProductionUnit { get; set; }

    /// <summary>巡检内容描述（必填）</summary>
    [Required(ErrorMessage = "巡检内容描述不能为空")]
    [MaxLength(1000)]
    public string InspectionContent { get; set; } = string.Empty;

    /// <summary>结果判定（合格 / 不合格）</summary>
    public InspectionResultJudgment ResultJudgment { get; set; } = InspectionResultJudgment.Pass;

    /// <summary>现场处理（不合格时必填）</summary>
    [MaxLength(500)]
    public string? OnSiteAction { get; set; }

    /// <summary>上报（仅不合格可选，推送为不合格报告）</summary>
    public bool NeedReportToNcr { get; set; }
}

/// <summary>
/// 更新巡检单请求
/// </summary>
public class UpdateInspectionPatrolRequest
{
    [Required(ErrorMessage = "巡检日期不能为空")]
    public DateTime PatrolDate { get; set; }

    [MaxLength(50)]
    public string? Inspector { get; set; }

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

    [MaxLength(50)]
    public string? SectionName { get; set; }

    public int? SequenceNumber { get; set; }

    [MaxLength(100)]
    public string? ProductionUnit { get; set; }

    /// <summary>巡检内容描述（必填）</summary>
    [Required(ErrorMessage = "巡检内容描述不能为空")]
    [MaxLength(1000)]
    public string InspectionContent { get; set; } = string.Empty;

    /// <summary>结果判定（合格 / 不合格）</summary>
    public InspectionResultJudgment ResultJudgment { get; set; } = InspectionResultJudgment.Pass;

    /// <summary>现场处理（不合格时必填）</summary>
    [MaxLength(500)]
    public string? OnSiteAction { get; set; }

    /// <summary>上报（仅不合格可选）</summary>
    public bool NeedReportToNcr { get; set; }
}
