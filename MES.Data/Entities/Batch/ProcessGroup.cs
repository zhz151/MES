namespace MES.Data.Entities.Batch;

/// <summary>
/// 生产模式 — 对应工艺卡中的一行生产工序
/// </summary>
public class ProcessGroup : BaseEntity
{
    /// <summary>
    /// 关联生产批次ID
    /// </summary>
    public int ProductionBatchId { get; set; }

    /// <summary>
    /// 生产批号（从 ProductionBatch 冗余，用于数据导入覆盖匹配）
    /// </summary>
    public string? ProductionBatchNo { get; set; }

    /// <summary>
    /// 组内序号
    /// </summary>
    public int SequenceNumber { get; set; }

    // ========== 基础信息（文本） ==========

    /// <summary>
    /// 生产模式名称（如"60冷轧"）
    /// </summary>
    public string ProcessName { get; set; } = null!;

    /// <summary>
    /// 制造规格
    /// </summary>
    public string? ManufacturingSpec { get; set; }

    /// <summary>
    /// 外径公差
    /// </summary>
    public string? OuterDiameterTolerance { get; set; }

    /// <summary>
    /// 壁厚公差
    /// </summary>
    public string? WallThicknessTolerance { get; set; }

    /// <summary>
    /// 制造长度
    /// </summary>
    public string? ManufacturingLength { get; set; }

    /// <summary>
    /// 断切倍率（decimal，最多 1 位小数，空 = 1）。逐道累乘：本道产出 = 本道投入 × 本道断切倍率；
    /// 为小数时该生产模式「备注」必填。
    /// </summary>
    public decimal? CuttingTreatment { get; set; }

    /// <summary>
    /// 内模规（可现场调整，不与外径/壁厚公差联动计算）
    /// </summary>
    public string? InnerDieSpec { get; set; }

    /// <summary>
    /// 热处理温度（按道次设置，如"1080"）
    /// </summary>
    public string? HeatTreatmentTemp { get; set; }

    /// <summary>
    /// 热处理保温（按道次设置，如"10"）
    /// </summary>
    public string? HeatTreatmentSoak { get; set; }

    /// <summary>
    /// 备注
    /// </summary>
    public string? Remark { get; set; }

    // ========== 工段执行顺序（数值类型，表示执行顺序，空=本生产模式不涉及） ==========

    /// <summary>
    /// 冷轧
    /// </summary>
    public int? ColdRolling { get; set; }

    /// <summary>
    /// 油管断
    /// </summary>
    public int? OilPipeCut { get; set; }

    /// <summary>
    /// 去油
    /// </summary>
    public int? Degrease { get; set; }

    /// <summary>
    /// 乳液浸洗
    /// </summary>
    public int? EmulsionWash { get; set; }

    /// <summary>
    /// 超声浸洗
    /// </summary>
    public int? UltrasonicWash { get; set; }

    /// <summary>
    /// 打布
    /// </summary>
    public int? ClothPolish { get; set; }

    /// <summary>
    /// 光亮退火
    /// </summary>
    public int? BrightAnnealing { get; set; }

    /// <summary>
    /// 固溶
    /// </summary>
    public int? Solution { get; set; }

    /// <summary>
    /// 矫直
    /// </summary>
    public int? Straighten { get; set; }

    /// <summary>
    /// 定尺
    /// </summary>
    public int? CutToLength { get; set; }

    /// <summary>
    /// 侧壁（测量壁厚）
    /// </summary>
    public int? ThicknessMeasure { get; set; }

    /// <summary>
    /// 酸洗
    /// </summary>
    public int? Pickle { get; set; }

    /// <summary>
    /// 外抛光
    /// </summary>
    public int? OuterPolish { get; set; }

    /// <summary>
    /// 内抛
    /// </summary>
    public int? InnerPolish { get; set; }

    /// <summary>
    /// 内修磨
    /// </summary>
    public int? InnerGrinding { get; set; }

    /// <summary>
    /// 外点磨
    /// </summary>
    public int? OuterSpotGrinding { get; set; }

    /// <summary>
    /// 喷砂
    /// </summary>
    public int? SandBlasting { get; set; }

    /// <summary>
    /// 喷丸
    /// </summary>
    public int? ShotBlasting { get; set; }

    /// <summary>
    /// 检验
    /// </summary>
    public int? Inspection { get; set; }

    /// <summary>
    /// 焊头
    /// </summary>
    public int? WeldingHead { get; set; }

    /// <summary>
    /// 打头
    /// </summary>
    public int? Welding { get; set; }

    /// <summary>
    /// 润滑
    /// </summary>
    public int? Lubrication { get; set; }

    /// <summary>
    /// 包装
    /// </summary>
    public int? Packing { get; set; }

    /// <summary>
    /// 入库
    /// </summary>
    public int? Warehouse { get; set; }

    /// <summary>
    /// 备用1（预留工段槽位）
    /// </summary>
    public int? Extra1 { get; set; }

    /// <summary>
    /// 烘烤（原「备用2」槽位，2026-12-11 转用；物理列名/属性名保持 Extra2）
    /// </summary>
    public int? Extra2 { get; set; }

    // ========== 6 个库内自定义工段（2026-09-27 由配置表 StandardWorkDays 提升为一等工段；空=本生产模式不做该工段） ==========

    /// <summary>
    /// 冷拔
    /// </summary>
    public int? ColdDraw { get; set; }

    /// <summary>
    /// 切头尾
    /// </summary>
    public int? EndCutting { get; set; }

    /// <summary>
    /// 喷印（备用3）
    /// </summary>
    public int? InspectionSpare1 { get; set; }

    /// <summary>
    /// 色标（备用4）
    /// </summary>
    public int? InspectionSpare2 { get; set; }

    /// <summary>
    /// 倒角
    /// </summary>
    public int? Chamfering { get; set; }

    /// <summary>
    /// 其它变形（2026-10-14 新增；原「弯管/打波/打翅」已转为生产模式，不再占工段位）
    /// </summary>
    public int? OtherDeformation { get; set; }

    // ========== 检验项执行顺序（与工段共用同一序号空间，空=本生产模式不做该项） ==========
    // 说明：「表检」由上方 Inspection 字段承载（显示名即「表检」，成检模式填成品表检、
    //       非成检模式填过程表检），此处只列其余 7 项。

    /// <summary>
    /// PMI检验
    /// </summary>
    public int? PMIInspection { get; set; }

    /// <summary>
    /// 内窥
    /// </summary>
    public int? Endoscopy { get; set; }

    /// <summary>
    /// 水压
    /// </summary>
    public int? HydrostaticPressure { get; set; }

    /// <summary>
    /// 水下气压
    /// </summary>
    public int? UnderwaterPneumatic { get; set; }

    /// <summary>
    /// 涡流
    /// </summary>
    public int? EddyCurrent { get; set; }

    /// <summary>
    /// 超声波
    /// </summary>
    public int? Ultrasonic { get; set; }

    /// <summary>
    /// 渗透
    /// </summary>
    public int? PortColoring { get; set; }

    // ========== 导航属性 ==========

    /// <summary>
    /// 所属生产批次
    /// </summary>
    public ProductionBatch ProductionBatch { get; set; } = null!;
}
