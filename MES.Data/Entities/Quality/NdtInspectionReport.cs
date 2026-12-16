namespace MES.Data.Entities.Quality;

/// <summary>
/// 无损检验报告（2026-11-01）。
/// <para>
/// 无损检测（涡流 <see cref="MES.Core.Constants.SectionKeys.EddyCurrent"/> / 超声波 <see cref="MES.Core.Constants.SectionKeys.Ultrasonic"/>）
/// 分两笔账：
/// 1) 流水账 = <see cref="QualityInspectionRecord"/>（只记检验项目、日期、检验员、支数、重量、合格/不合格去向）；
/// 2) 报告 = 本表（记载 14 项 NDT 技术参数）。
/// 两笔账**松关联**：按检验记录成品检验唯一性同口径（<see cref="ProductionBatchNo"/> + <see cref="InspectionType"/>
/// + <see cref="InspectionDate"/> + <see cref="Inspector"/> + 定尺长度）对应，
/// 不建外键（与「理化检测」9 类记录的建模方式一致）。
/// </para>
/// </summary>
public class NdtInspectionReport : BaseEntity
{
    // ========== 关联 ==========

    /// <summary>生产批号（与检验记录/理化检测同口径，松关联）</summary>
    public string ProductionBatchNo { get; set; } = null!;

    // ========== 执行信息 ==========

    /// <summary>检验日期</summary>
    public DateTime InspectionDate { get; set; }

    /// <summary>检验员</summary>
    public string Inspector { get; set; } = null!;

    /// <summary>
    /// 检验项目（检验工段英文 Key，见 <see cref="MES.Core.Constants.SectionKeys"/>）。
    /// 仅允许 EddyCurrent（涡流）/ Ultrasonic（超声波），服务层校验。
    /// ⚠️ 2026-11-02 起原 <c>InspectionItem</c> 枚举删除，本列直接存工段 Key。
    /// </summary>
    public string InspectionType { get; set; } = null!;

    // ========== 检验记录同口径字段（2026-12-16 新增，对齐检验记录） ==========

    /// <summary>炉号（存储列，允许手工修正；新建留空时服务层按生产批号默认带出）</summary>
    public string? FurnaceNo { get; set; }

    /// <summary>关联工单号（存储列，允许手工修正；新建留空时按生产批号带出）</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>工厂牌号（存储列，允许手工修正；新建留空时按生产批号带出）</summary>
    public string? PlantGrade { get; set; }

    /// <summary>标准牌号（存储列，允许手工修正；新建留空时按关联工单号从 WorkOrder.StandardGrade 带出）</summary>
    public string? StandardGrade { get; set; }

    /// <summary>产品标准（存储列，允许手工修正；新建留空时按生产批号从 ProductionBatch.StandardCode 带出）</summary>
    public string? ProductStandard { get; set; }

    /// <summary>制造规格（生产模式/道次过程规格）</summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>
    /// 产类（荒管/在制/成品，存储英文 Key，见 <see cref="MES.Core.Constants.ProductStatuses"/>）。
    /// 无损报告无生产模式上下文，手工选择。
    /// </summary>
    public string? ProductStatus { get; set; }

    /// <summary>是否定尺（为 true 时 FixedLength 必填；为 false 时 FixedLength 落库为空）</summary>
    public bool IsFixedLength { get; set; }

    /// <summary>定尺长度</summary>
    public string? FixedLength { get; set; }

    /// <summary>检验支数</summary>
    public int? Quantity { get; set; }

    /// <summary>流转支数（合格并继续流转的支数，含让步支数）</summary>
    public int? QualifiedQuantity { get; set; }

    /// <summary>严重次品支数 / 次品总支数</summary>
    public int? DefectTotalQuantity { get; set; }

    /// <summary>次品情况描述</summary>
    public string? DefectDescription { get; set; }

    // ========== 技术参数（2026-11-01 自 QualityInspectionRecord 平移） ==========

    /// <summary>资格等级</summary>
    public string? QualificationLevel { get; set; }

    /// <summary>检验标准</summary>
    public string? InspectionStandard { get; set; }

    /// <summary>检验等级</summary>
    public string? InspectionGrade { get; set; }

    /// <summary>仪器型号</summary>
    public string? InstrumentModel { get; set; }

    /// <summary>检验方式</summary>
    public string? NdtMethod { get; set; }

    /// <summary>标样尺寸</summary>
    public string? StandardSampleSize { get; set; }

    /// <summary>标样缺陷</summary>
    public string? StandardSampleDefect { get; set; }

    /// <summary>探头类型</summary>
    public string? ProbeType { get; set; }

    /// <summary>耦合剂</summary>
    public string? Couplant { get; set; }

    /// <summary>校准频率</summary>
    public string? CalibrationFrequency { get; set; }

    /// <summary>检测频率</summary>
    public string? DetectionFrequency { get; set; }

    /// <summary>检测灵敏度</summary>
    public string? DetectionSensitivity { get; set; }

    /// <summary>检测相位</summary>
    public string? DetectionPhase { get; set; }

    /// <summary>检测速度</summary>
    public string? DetectionSpeed { get; set; }
}
