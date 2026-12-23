using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Core.DTOs.Quality;

// ========== 轧拉首检 ==========

/// <summary>
/// 轧拉首检 DTO
/// </summary>
public class ColdRollDrawFirstInspectionDto
{
    public int Id { get; set; }

    // ---------- G1: 首检信息 ----------

    /// <summary>首检时间（精确到日期 + 时分）</summary>
    public DateTime InspectionTime { get; set; }

    /// <summary>操作人（员工档案实名）</summary>
    public string Operator { get; set; } = null!;

    /// <summary>设备号（设备台账下拉选择）</summary>
    public string? EquipmentNo { get; set; }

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

    /// <summary>工段名称（仅冷轧/冷拔，英文 Key）</summary>
    public string? SectionName { get; set; }

    /// <summary>执行序号（随工段同空同有）</summary>
    public int? SequenceNumber { get; set; }

    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }

    // ---------- G3: 首检结果 ----------

    /// <summary>首检支数</summary>
    public int InspectionQuantity { get; set; }

    /// <summary>检项-外表</summary>
    public FirstInspectionItemResult? AppearanceResult { get; set; }

    /// <summary>检项-内孔</summary>
    public FirstInspectionItemResult? InnerHoleResult { get; set; }

    /// <summary>检项-外径（自由文本范围）</summary>
    public string? OuterDiameterRange { get; set; }

    /// <summary>检项-壁厚（自由文本范围）</summary>
    public string? WallThicknessRange { get; set; }

    /// <summary>检项-长度（自由文本范围）</summary>
    public string? LengthRange { get; set; }

    /// <summary>附加问题描述</summary>
    public string? AdditionalProblemDescription { get; set; }

    /// <summary>符合要求（是/否）</summary>
    public bool MeetsRequirement { get; set; }

    /// <summary>现场处理（符合要求=否时必填）</summary>
    public string? OnSiteAction { get; set; }

    /// <summary>首检照片附件</summary>
    public List<ColdRollDrawFirstInspectionAttachmentDto> Attachments { get; set; } = new();

    /// <summary>附件张数（列表页展示，详情页与 Attachments.Count 一致）</summary>
    public int AttachmentCount { get; set; }

    public DateTimeOffset CreatedTime { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }
}

/// <summary>
/// 轧拉首检附件 DTO
/// </summary>
public class ColdRollDrawFirstInspectionAttachmentDto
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
/// 创建轧拉首检请求
/// </summary>
public class CreateColdRollDrawFirstInspectionRequest
{
    [Required(ErrorMessage = "首检时间不能为空")]
    public DateTime InspectionTime { get; set; }

    /// <summary>
    /// 操作人。⚠️ 不加 [Required]：扫码链（api/scan-quality）在请求到达服务层前补值；
    /// 非空校验在 ColdRollDrawFirstInspectionService.CreateAsync。
    /// </summary>
    [MaxLength(50)]
    public string Operator { get; set; } = string.Empty;

    [MaxLength(50)]
    public string? EquipmentNo { get; set; }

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

    /// <summary>工段名称（仅冷轧/冷拔，默认冷轧）</summary>
    [MaxLength(50)]
    public string? SectionName { get; set; }

    /// <summary>执行序号（留空则由服务端从生产模式解析）</summary>
    public int? SequenceNumber { get; set; }

    /// <summary>首检支数</summary>
    public int InspectionQuantity { get; set; }

    /// <summary>检项-外表（必填）</summary>
    public FirstInspectionItemResult? AppearanceResult { get; set; }

    /// <summary>检项-内孔（必填）</summary>
    public FirstInspectionItemResult? InnerHoleResult { get; set; }

    [MaxLength(100)]
    public string? OuterDiameterRange { get; set; }

    [MaxLength(100)]
    public string? WallThicknessRange { get; set; }

    [MaxLength(100)]
    public string? LengthRange { get; set; }

    /// <summary>附加问题描述</summary>
    [MaxLength(500)]
    public string? AdditionalProblemDescription { get; set; }

    /// <summary>符合要求（是/否），默认是</summary>
    public bool MeetsRequirement { get; set; } = true;

    /// <summary>现场处理（符合要求=否时必填）</summary>
    [MaxLength(500)]
    public string? OnSiteAction { get; set; }
}

/// <summary>
/// 更新轧拉首检请求
/// </summary>
public class UpdateColdRollDrawFirstInspectionRequest
{
    [Required(ErrorMessage = "首检时间不能为空")]
    public DateTime InspectionTime { get; set; }

    [MaxLength(50)]
    public string? Operator { get; set; }

    [MaxLength(50)]
    public string? EquipmentNo { get; set; }

    [Required(ErrorMessage = "生产批号不能为空")]
    [MaxLength(50)]
    public string ProductionBatchNo { get; set; } = string.Empty;

    public int ProductionBatchId { get; set; }

    public int? ProcessGroupId { get; set; }

    [MaxLength(50)]
    public string? ProcessName { get; set; }

    [MaxLength(100)]
    public string? ManufacturingSpec { get; set; }

    [MaxLength(50)]
    public string? SectionName { get; set; }

    public int? SequenceNumber { get; set; }

    public int InspectionQuantity { get; set; }

    public FirstInspectionItemResult? AppearanceResult { get; set; }

    public FirstInspectionItemResult? InnerHoleResult { get; set; }

    [MaxLength(100)]
    public string? OuterDiameterRange { get; set; }

    [MaxLength(100)]
    public string? WallThicknessRange { get; set; }

    [MaxLength(100)]
    public string? LengthRange { get; set; }

    [MaxLength(500)]
    public string? AdditionalProblemDescription { get; set; }

    public bool MeetsRequirement { get; set; } = true;

    [MaxLength(500)]
    public string? OnSiteAction { get; set; }
}

/// <summary>
/// 设备轧拉看板行（2026-12-23）
/// 一行 = 设备台账中关联工段含「冷轧 / 冷拔」的设备 + 窗口内（[Now-Nh, Now]，N 取配置 EquipmentThreshold/ScanActiveWindowHours，默认 12）
/// 该设备最新一条<b>扫码（SCAN）</b>轧拉首检或扫码冷轧/冷拔报工记录（手工登记不取）。
/// 取「扫码首检时」与「扫码报工时」两者最大值判断活跃；超出窗口或无记录时 <see cref="HasRecord"/>=false，
/// 前端把「在产批次」起 9 列合并显示「设备空置」。
/// </summary>
public class ColdRollDrawEquipmentBoardDto
{
    /// <summary>区域车间（设备台账 Location）</summary>
    public string Location { get; set; } = string.Empty;

    /// <summary>设备名称（台账显示名：设备简写优先，空则回退设备全称）</summary>
    public string EquipmentName { get; set; } = string.Empty;

    /// <summary>窗口内是否有有效扫码首检或扫码报工记录</summary>
    public bool HasRecord { get; set; }

    /// <summary>在产批次（扫码首检 / 扫码报工中最新一条所属批次）</summary>
    public string? ProductionBatchNo { get; set; }

    /// <summary>关联工单号（取首检记录自带冗余 WorkOrderNo）</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>紧急等级（产检执行计划 PlanFlowLevel：1 优先急 / 2 顺位急 / 3 待料急 / 4 一般 / 5 略；无计划记录为空）</summary>
    public int? PlanFlowLevel { get; set; }

    /// <summary>在产工段（英文 Key：冷轧 / 冷拔，前端转中文）</summary>
    public string? SectionName { get; set; }

    /// <summary>在产规格（ManufacturingSpec）</summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>操作人</summary>
    public string? Operator { get; set; }

    /// <summary>首检合格（符合要求）</summary>
    public bool? MeetsRequirement { get; set; }

    /// <summary>扫码首检时（仅扫码登记 SCAN 的轧拉首检时点）</summary>
    public DateTime? ScanInspectionTime { get; set; }

    /// <summary>扫码报工时（仅扫码登记 SCAN 的冷轧/冷拔生产记录提交时刻 CreatedTime）</summary>
    public DateTime? ScanReportTime { get; set; }
}
