using System.ComponentModel.DataAnnotations;
using MES.Core.Enums;

namespace MES.Data.Entities.Materials;

/// <summary>
/// 受托加工库台账（独立实体，与公司自有库存 <c>InventoryBatch</c> 完全隔离）。
/// <para>
/// 同一张表按 <see cref="Stage"/> 区分：<c>Raw</c>=来料区（客户交来的来料）、
/// <c>Finished</c>=成品区（本厂加工完成后待交付客户的产品）。
/// 前端按 Stage 拆两个库视图；来料绑 <see cref="OrderNo"/> + <see cref="Sequence"/>（JG 单号）做对账；
/// 成品行额外携带 <see cref="ProcessingBatchNo"/>（生产批号文本快照，无 FK）。
/// </para>
/// </summary>
public class EntrustedInventoryBatch : BaseEntity
{
    /// <summary>
    /// 台账自有编号，唯一（对外加工专用编号体系，不复用生产批号/内部库存批号）
    /// </summary>
    public string EntrustedBatchNo { get; set; } = null!;

    /// <summary>
    /// 台账分区：Raw=来料区（来料）/ Finished=成品区（加工产出）
    /// </summary>
    public EntrustedInventoryStage Stage { get; set; } = EntrustedInventoryStage.Raw;

    /// <summary>
    /// 入库类型：来料区固定 <see cref="EntrustedInboundType.Incoming"/>（客户来料，仅展示不可选）；
    /// 成品区 <see cref="EntrustedInboundType.Production"/>（本厂产检，默认）或 <see cref="EntrustedInboundType.Other"/>（其它，如加工损耗未达标赔补料）。
    /// <para>
    /// 业务场景：同一张加工单会分多次来料/产出，每次入库各自建一条台账行（本表一行 = 一次入库），
    /// 因此入库类型落在行上即可，无需单独的入库记录表。
    /// </para>
    /// </summary>
    public EntrustedInboundType? InboundType { get; set; }

    /// <summary>
    /// 委托客户ID（→ CustomerProfile，BusinessType=Processing）
    /// </summary>
    public int CustomerId { get; set; }

    /// <summary>
    /// 委托客户名称快照（客户简称）
    /// </summary>
    public string? CustomerName { get; set; }

    /// <summary>
    /// JG 加工单号（与 EntrustedProcessingOrder.OrderNo 同口径）
    /// </summary>
    public string OrderNo { get; set; } = null!;

    /// <summary>
    /// JG 单号项次（对外「加工单号」= {OrderNo}-{Sequence:D2}）
    /// </summary>
    public int Sequence { get; set; }

    /// <summary>
    /// 生产批号（成品区行记录其来源生产批次号文本快照；来料区为空）
    /// </summary>
    public string? ProcessingBatchNo { get; set; }

    /// <summary>
    /// 成品包装编号（成品区可选，选填；指向 <c>FinishedPackagingRecord.PackagingNo</c> 文本快照，无 FK）。
    /// 用于成品包装入库时与质量侧包装记录对账；来料区为空。
    /// </summary>
    [MaxLength(20)]
    public string? PackagingNo { get; set; }

    // ========== 物料维度 ==========

    /// <summary>
    /// 物料形态（MaterialForm 枚举名）
    /// </summary>
    public MaterialForm MaterialForm { get; set; }

    /// <summary>
    /// 标准牌号（对外口径；工厂牌号由 StandardGradeMapping 冗余带出）
    /// </summary>
    public string? StandardGrade { get; set; }

    /// <summary>
    /// 厂内钢种（工厂牌号，冗余快照）
    /// </summary>
    public string? PlantGrade { get; set; }

    /// <summary>
    /// 名义规格
    /// </summary>
    public string Specification { get; set; } = null!;

    /// <summary>
    /// 制造状态（DeliveryState 枚举名，可空）
    /// </summary>
    public DeliveryState? ManufacturingStatus { get; set; }

    /// <summary>
    /// 制态附录（自由文本，语义类比库存批次的制造状态附录）
    /// </summary>
    public string? ManufacturingStatusAppendix { get; set; }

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
    /// 当前剩余支数
    /// </summary>
    public int RemainingQuantity { get; set; }

    /// <summary>
    /// 当前剩余重量(kg)
    /// </summary>
    public decimal RemainingWeight { get; set; }

    /// <summary>
    /// 入库日期
    /// </summary>
    public DateTime InboundDate { get; set; }

    /// <summary>
    /// 备注
    /// </summary>
    public string? Remark { get; set; }

    // ========== 导航属性 ==========

    /// <summary>
    /// 该台账批次下的出库记录
    /// </summary>
    public List<EntrustedOutboundRecord> OutboundRecords { get; set; } = new();
}
