using MES.Core.Enums;
using MES.Data.Entities.Batch;

namespace MES.Data.Entities.Warehouse;

/// <summary>
/// 库存批次（核心实体）
/// </summary>
public class InventoryBatch : BaseEntity
{
    // ========== 基础标识 ==========

    /// <summary>
    /// 库存批号，唯一（仓库侧标识，与生产批号 ProductionBatch.ProductionBatchNo 分属两套编号体系）
    /// 格式：CK + yyMMdd + 3位流水号
    /// </summary>
    public string InventoryBatchNo { get; set; } = null!;

    // ========== 仓库与物料标识 ==========

    /// <summary>
    /// 关联仓库
    /// </summary>
    public int WarehouseId { get; set; }

    /// <summary>
    /// 仓库导航属性
    /// </summary>
    public Warehouse Warehouse { get; set; } = null!;

    /// <summary>
    /// 厂内钢种
    /// </summary>
    public string PlantGrade { get; set; } = null!;

    /// <summary>
    /// 名义规格
    /// </summary>
    public string Specification { get; set; } = null!;

    // ========== 来源信息 ==========

    /// <summary>
    /// 入库来源（字典 InboundSourceKey：Purchase/Subcontract/ProductionInbound/InspectionInbound/Other）
    /// </summary>
    public string InboundSource { get; set; } = null!;

    /// <summary>
    /// 来料单位或部门
    /// </summary>
    public string SourceName { get; set; } = null!;

    /// <summary>
    /// 来源备注（自由文本，2026-11-19 新增）
    /// </summary>
    public string? SourceRemark { get; set; }

    /// <summary>
    /// 生产类型（ProductionType 枚举名，与 ProductionBatch.ProductionType 同枚举体系）。
    /// 新建时若填写生产批号可由批次自动带出；用于区分外来/内部批次（配合来源单位）。
    /// </summary>
    public string? ProductionType { get; set; }

    /// <summary>
    /// 入库日期
    /// </summary>
    public DateTime InboundDate { get; set; }

    // ========== 钢种与规格 ==========

    /// <summary>
    /// 炉号
    /// </summary>
    public string? HeatNo { get; set; }

    /// <summary>
    /// 生产批号（关联生产批次 ProductionBatch.ProductionBatchNo，无FK）
    /// </summary>
    public string? ProductionBatchNo { get; set; }

    /// <summary>
    /// 附加生产批号明细（逗号分隔，格式 ,批号:支数,批号:支数, ）
    /// 用于「多个生产批号合并入库」场景：本库存包的支数按各生产批号拆分记录，
    /// 主生产批号仍存 ProductionBatchNo，其余批号存此处；仅成品库使用。
    /// </summary>
    public string? AdditionalBatchEntries { get; set; }

    /// <summary>
    /// 包装编号（成品包装记录 FinishedPackagingRecord.PackagingNo 的文本快照，无 FK）。
    /// 一个包装编号可对应多条入库记录（1:N），故不建唯一索引；仅订单成品区（FG）使用。
    /// </summary>
    public string? PackagingNo { get; set; }

    /// <summary>
    /// 长度状态
    /// </summary>
    public string? LengthStatus { get; set; }

    /// <summary>
    /// 最小长度(mm)
    /// </summary>
    public decimal? MinLength { get; set; }

    /// <summary>
    /// 最大长度(mm)
    /// </summary>
    public decimal? MaxLength { get; set; }

    /// <summary>
    /// 定尺切割长度匹配标识（CutLengthMatchType 枚举名 "FullMatch"，null=不适用）
    /// </summary>
    public string? CutLengthMatchType { get; set; }

    // ========== 数量与重量 ==========

    /// <summary>
    /// 入库支数
    /// </summary>
    public int InitialQuantity { get; set; }

    /// <summary>
    /// 入库重量(kg)
    /// </summary>
    public decimal InitialWeight { get; set; }

    /// <summary>
    /// 理论单支重(kg)
    /// </summary>
    public decimal? UnitWeight { get; set; }

    /// <summary>
    /// 米数
    /// </summary>
    public decimal? Meters { get; set; }

    /// <summary>
    /// 当前剩余米数（仅成品库使用）
    /// </summary>
    public decimal? RemainingMeters { get; set; }

    /// <summary>
    /// 当前剩余支数
    /// </summary>
    public int RemainingQuantity { get; set; }

    /// <summary>
    /// 当前剩余重量(kg)
    /// </summary>
    public decimal RemainingWeight { get; set; }

    // ========== 实际规格 ==========

    /// <summary>
    /// 实际规格
    /// </summary>
    public string? ActualSpecification { get; set; }

    // ========== 位置与状态 ==========

    /// <summary>
    /// 制造状态（DeliveryState 枚举名，与 ProductionBatch.ManufacturingStatus 同枚举体系）
    /// </summary>
    public string? ManufacturingStatus { get; set; }

    /// <summary>
    /// 制态附录（制造状态的补充说明，自由文本，语义类比工单/批次的「交态附录」）
    /// </summary>
    public string? ManufacturingStatusAppendix { get; set; }

    // ========== 物料维度（2026-11-16 新模型，逐步替代 MaterialType 混合枚举）==========

    /// <summary>
    /// 物料形态（粗粒度外形分类：RoughTube/SemiFinished/Finished/RoundBar）。
    /// 形状细目（U型管/外抛光/盘管/方管等）归 <see cref="ManufacturingStatusAppendix"/>。
    /// ⚠️ 2026-11-25 起非空（入库写入侧本就强制必填），退货出库按「形态与来料一致」判定是否为正常退货。
    /// </summary>
    public MaterialForm MaterialForm { get; set; }

    /// <summary>
    /// 物料质量等级（Qualified/Defect/Scrap）。与不合格报告状态、检验阶段无关。
    /// </summary>
    public QualityStatus? QualityStatus { get; set; }

    /// <summary>
    /// 放置区域
    /// </summary>
    public string? LocationArea { get; set; }

    /// <summary>
    /// 放置架号
    /// </summary>
    public string? LocationRack { get; set; }

    /// <summary>
    /// 物料备注
    /// </summary>
    public string? Remark { get; set; }

    // ========== 跨上下文关联（松耦合，仅存单号文本） ==========

    /// <summary>
    /// 工单号（无FK，文本关联）
    /// </summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>
    /// 来源单号（采购单号/委外单号，无FK，追溯采购或委外执行）
    /// 前缀 CG=采购，WW=委外；具体类型由 InboundSource 区分
    /// </summary>
    public string? SourceOrderNo { get; set; }

    /// <summary>
    /// 来源序号（委外时对应 SubcontractReturnItem.Sequence，采购时为空）
    /// </summary>
    public int? SourceOrderSequence { get; set; }

    // ========== 乐观并发控制 ==========

    /// <summary>
    /// 乐观并发令牌（行版本，由数据库自动生成）
    /// </summary>
    public byte[] RowVersion { get; set; } = null!;

    /// <summary>
    /// 关联的生产批次（合并投料）
    /// </summary>
    public List<ProductionBatchInventory> ProductionBatchInventories { get; set; } = new();
}
