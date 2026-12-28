using MES.Core.Enums;
using MES.Data.Entities.Batch;

namespace MES.Data.Entities.Quality;

/// <summary>
/// 轧拉首检 — 冷轧/冷拔刚开始操作时，操作人对生产结果自行做的首检记录。
/// 仿自检（NonconformingFeedback）设计，但字段与口径不同：
/// 工段固定「冷轧 / 冷拔」、操作人/设备号/首检支数/三项检项/符合要求与现场处理，且<b>不联动不合格报告</b>。
/// </summary>
public class ColdRollDrawFirstInspection : BaseEntity
{
    // ========== G1: 首检信息 ==========

    /// <summary>
    /// 首检时间（精确到日期 + 时分）
    /// </summary>
    public DateTime InspectionTime { get; set; }

    /// <summary>
    /// 操作人（员工档案实名）
    /// </summary>
    public string Operator { get; set; } = null!;

    /// <summary>
    /// 设备号（设备台账下拉选择）
    /// </summary>
    public string? EquipmentNo { get; set; }

    /// <summary>
    /// 数据来源（SCAN=扫码报工，MANUAL=手动录入），默认 MANUAL
    /// </summary>
    public string? DataSource { get; set; }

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
    /// 生产模式名称（从生产模式冗余，配置显示名；兼容历史英文 Key 归一）
    /// </summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>
    /// 制造规格（从生产模式冗余）
    /// </summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>
    /// 工段名称（仅冷轧 / 冷拔，存英文 Key）
    /// </summary>
    public string? SectionName { get; set; }

    /// <summary>
    /// 执行序号（来自生产模式中该工段的顺序值）。随 <see cref="SectionName"/> 同空同有。
    /// </summary>
    public int? SequenceNumber { get; set; }

    /// <summary>
    /// 工厂牌号（从批次冗余）
    /// </summary>
    public string? PlantGrade { get; set; }

    // ========== G3: 首检结果 ==========

    /// <summary>
    /// 首检支数
    /// </summary>
    public int InspectionQuantity { get; set; }

    /// <summary>
    /// 检项-外表（光洁 / 点印 / 轧毛）
    /// </summary>
    public FirstInspectionItemResult? AppearanceResult { get; set; }

    /// <summary>
    /// 检项-内孔（光洁 / 点印 / 轧毛）
    /// </summary>
    public FirstInspectionItemResult? InnerHoleResult { get; set; }

    /// <summary>
    /// 检项-外径（自由文本范围，如 60.5~61.0）
    /// </summary>
    public string? OuterDiameterRange { get; set; }

    /// <summary>
    /// 检项-壁厚（自由文本范围）
    /// </summary>
    public string? WallThicknessRange { get; set; }

    /// <summary>
    /// 检项-长度（自由文本范围）
    /// </summary>
    public string? LengthRange { get; set; }

    /// <summary>
    /// 附加问题描述（其它原因造成的不合格）
    /// </summary>
    public string? AdditionalProblemDescription { get; set; }

    /// <summary>
    /// 符合要求（是 / 否）
    /// </summary>
    public bool MeetsRequirement { get; set; }

    /// <summary>
    /// 现场处理（符合要求=否时强制填写；不设默认值）
    /// </summary>
    public string? OnSiteAction { get; set; }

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
    /// 首检照片附件
    /// </summary>
    public List<ColdRollDrawFirstInspectionAttachment> Attachments { get; set; } = new();
}
