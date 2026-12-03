using MES.Core.Enums;

namespace MES.Data.Entities.Materials;

/// <summary>
/// 受托加工登记单（扁平单表，单号 + 项次）。
/// <para>
/// 单号 <c>OrderNo = JG{yyMMdd}{2位流水}</c>，同一登记下多行共享同一单号，
/// 以 <see cref="Sequence"/>（项次）区分；对外「加工单号」= <c>{OrderNo}-{Sequence:D2}</c>。
/// 不走工单、直接生产；委托客户取「业务类型=加工」的客户档案。
/// 来料（<c>Incoming*</c>）为客户交来待加工的物料；交付（<c>Delivery*</c>）为本厂加工后的目标产出。
/// 仓库联动与完成判定本期暂缓，<see cref="Status"/> 创建即「已登记」。
/// </para>
/// </summary>
public class EntrustedProcessingOrder : BaseEntity
{
    /// <summary>加工单号（JG+yyMMdd+2位流水；同一登记多行共享）</summary>
    public string OrderNo { get; set; } = null!;

    /// <summary>项次（同一单号下 1 起递增；对外显示为「单号-项次」）</summary>
    public int Sequence { get; set; }

    /// <summary>委托客户ID（→ CustomerProfile，BusinessType=Processing）</summary>
    public int CustomerId { get; set; }

    /// <summary>委托客户名称（客户简称快照）</summary>
    public string? CustomerName { get; set; }

    /// <summary>登记日期</summary>
    public DateTime RegisterDate { get; set; }

    /// <summary>要求交付日期</summary>
    public DateTime? RequireDeliveryDate { get; set; }

    // ========== 来料（客户交来待加工物料） ==========

    /// <summary>来料形态（MaterialForm 枚举名，必填单值）</summary>
    public MaterialForm IncomingMaterialForm { get; set; }

    /// <summary>来料标准牌号（对外口径；工厂牌号由 StandardGradeMapping 冗余带出）</summary>
    public string? IncomingStandardGrade { get; set; }

    /// <summary>来料钢种（工厂牌号，冗余快照）</summary>
    public string? IncomingPlantGrade { get; set; }

    /// <summary>来料规格</summary>
    public string IncomingSpecification { get; set; } = null!;

    /// <summary>来料支数</summary>
    public int IncomingQuantity { get; set; }

    /// <summary>来料重量(kg)</summary>
    public decimal IncomingWeight { get; set; }

    /// <summary>来料制造状态（DeliveryState 枚举名，可空）</summary>
    public DeliveryState? IncomingManufacturingStatus { get; set; }

    /// <summary>来料制态附录（自由文本）</summary>
    public string? IncomingManufacturingStatusAppendix { get; set; }

    /// <summary>加工内容（自由文本）</summary>
    public string? ProcessContent { get; set; }

    // ========== 交付（加工后目标产出） ==========

    /// <summary>交付物料形态（MaterialForm 枚举名，可空）</summary>
    public MaterialForm? DeliveryMaterialForm { get; set; }

    /// <summary>交付目标规格</summary>
    public string? DeliverySpecification { get; set; }

    /// <summary>交付制造状态（DeliveryState 枚举名，可空）</summary>
    public DeliveryState? DeliveryManufacturingStatus { get; set; }

    /// <summary>交付制态附录（自由文本）</summary>
    public string? DeliveryManufacturingStatusAppendix { get; set; }

    /// <summary>交付目标支数</summary>
    public int DeliveryQuantity { get; set; }

    /// <summary>交付目标重量(kg)</summary>
    public decimal DeliveryWeight { get; set; }

    /// <summary>
    /// 要求交付率（百分比，1 位小数；如 98.0 表示 98%）。
    /// 供后续仓库联动完成判定使用；本期仅登记。
    /// </summary>
    public decimal RequiredDeliveryRate { get; set; }

    // ========== 加工费计价 ==========

    /// <summary>计价单位（可空；元/Kg·元/米·元/支）</summary>
    public PricingUnit? PricingUnit { get; set; }

    /// <summary>单价（可空；总价 = 单价 × 来料量，按计价单位取量，不落库）</summary>
    public decimal? UnitPrice { get; set; }

    // ========== 状态 ==========

    /// <summary>强制完成（人工置完成；完成判定优先于自动判定）。状态为派生值，不落库。</summary>
    public bool IsForceCompleted { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
