using MES.Core.Enums;

namespace MES.Data.Entities.Materials;

/// <summary>
/// 委外制成品单（扁平单行，无子表）。
/// <para>
/// 单号 <c>WZ{yyMMdd}{3位流水}</c>，出库/回收入库均以 <c>SourceOrderNo</c> 关联到本单号。
/// 实发支数/重量由出库记录现算，回收支数/重量由入库批汇总现算，均不入库。
/// 回收分两档：回收批所在仓库 = 外来成品待检区（<c>EXTERNAL_FG</c>）为「目标品」，其余仓库为「非目标品」。
/// 完成判定：两档合计回收重量 ≥ 实发重量 × <see cref="RequiredRecoveryRate"/>；
/// 人工勾选 <see cref="IsForceCompleted"/> 时直接判为完成。
/// </para>
/// </summary>
public class SubcontractFinishedOrder : BaseEntity
{
    /// <summary>委外制成品单号（WZ+yyMMdd+3位流水）</summary>
    public string OrderNo { get; set; } = null!;

    /// <summary>委外单位ID（→ SupplierProfile）</summary>
    public int SupplierId { get; set; }

    /// <summary>委外单位名称（简称快照）</summary>
    public string? SupplierName { get; set; }

    /// <summary>下单日期</summary>
    public DateTime OrderDate { get; set; }

    /// <summary>关联工单号（可选，用于追溯；纯字符串快照，无外键）</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>发出形态（MaterialForm 枚举名，必填单值）</summary>
    public MaterialForm OutMaterialForm { get; set; }

    /// <summary>发出钢种（工厂牌号）</summary>
    public string? OutPlantGrade { get; set; }

    /// <summary>发出规格</summary>
    public string OutSpecification { get; set; } = null!;

    /// <summary>计划发出支数</summary>
    public int OutQuantity { get; set; }

    /// <summary>计划发出重量(kg)</summary>
    public decimal OutWeight { get; set; }

    /// <summary>发出制造状态（DeliveryState 枚举名，可空；语义类比批次制造状态）</summary>
    public DeliveryState? OutManufacturingStatus { get; set; }

    /// <summary>发出制态附录（自由文本，语义类比「交态/制态附录」字典）</summary>
    public string? OutManufacturingStatusAppendix { get; set; }

    /// <summary>加工内容（自由文本）</summary>
    public string? ProcessContent { get; set; }

    /// <summary>回收目标规格（仅参考，不参与完成判定）</summary>
    public string? TargetSpecification { get; set; }

    /// <summary>回收制造状态（仅参考，不参与完成判定）</summary>
    public DeliveryState? TargetManufacturingStatus { get; set; }

    /// <summary>回收制态附录（仅参考，不参与完成判定）</summary>
    public string? TargetManufacturingStatusAppendix { get; set; }

    /// <summary>回收目标支数（必填）</summary>
    public int TargetQuantity { get; set; }

    /// <summary>回收目标重量(kg)（必填）</summary>
    public decimal TargetWeight { get; set; }

    /// <summary>
    /// 要求回收率（百分比，1 位小数；如 96.5 表示 96.5%）。
    /// 完成判定：净回收重量 ≥ 实发重量 × 要求回收率。
    /// </summary>
    public decimal RequiredRecoveryRate { get; set; }

    /// <summary>要求回收日期</summary>
    public DateTime? RequireRecoveryDate { get; set; }

    /// <summary>状态（Service 维护）</summary>
    public SubcontractOrderStatus Status { get; set; } = SubcontractOrderStatus.Sent;

    /// <summary>计价单位（可空；元/Kg·元/米·元/支）</summary>
    public PricingUnit? PricingUnit { get; set; }

    /// <summary>单价（可空；总价 = 单价 × 实发量，按计价单位取量，不落库）</summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>强制完成（人工置完成；完成判定优先于「净回收重量 ≥ 实发 × 要求回收率」）</summary>
    public bool IsForceCompleted { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
