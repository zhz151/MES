using MES.Core.Enums;

namespace MES.Core.DTOs.Materials;

/// <summary>
/// 委外制成品单 DTO（扁平单行，无子表）。
/// 实发支数/重量由出库记录现算，不落库。
/// </summary>
public class SubcontractFinishedOrderDto
{
    public int Id { get; set; }

    /// <summary>委外制成品单号（WZ+yyMMdd+3位流水）</summary>
    public string OrderNo { get; set; } = null!;

    public int SupplierId { get; set; }

    /// <summary>委外单位名称（简称快照）</summary>
    public string SupplierName { get; set; } = "";

    public DateTime OrderDate { get; set; }

    /// <summary>关联工单号（可选，纯字符串快照）</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>关联工单所属订单号（按工单号反查 WorkOrder.SalesOrderNo，供「工单进度树」弹窗取数，不落库）</summary>
    public string? SalesOrderNo { get; set; }

    /// <summary>
    /// 工单紧急性 Key（按工单号关联工单执行状况读模型 WorkOrderExecutionSummary.UrgencyLevel，不落库；仅展示用）。
    /// 无工单/非工单/无执行记录 → null（前端显示「-」）。取值见 <see cref="MES.Core.Constants.UrgencyLevelKeys"/>
    /// </summary>
    public string? UrgencyLevel { get; set; }

    /// <summary>发出形态（MaterialForm 枚举）</summary>
    public MaterialForm OutMaterialForm { get; set; }

    /// <summary>标准牌号（只读计算字段，不落库）</summary>
    public string? StandardGrade { get; set; }

    /// <summary>发出钢种（工厂牌号）</summary>
    public string? OutPlantGrade { get; set; }

    /// <summary>发出规格</summary>
    public string OutSpecification { get; set; } = null!;

    /// <summary>计划发出支数</summary>
    public int OutQuantity { get; set; }

    /// <summary>计划发出重量(kg)</summary>
    public decimal OutWeight { get; set; }

    /// <summary>发出制造状态（DeliveryState 枚举，可空）</summary>
    public DeliveryState? OutManufacturingStatus { get; set; }

    /// <summary>发出制态附录</summary>
    public string? OutManufacturingStatusAppendix { get; set; }

    /// <summary>实发支数（仓库实际出库汇总，不入库）</summary>
    public int? ActualOutQuantity { get; set; }

    /// <summary>实发重量(kg)（仓库实际出库汇总，不入库）</summary>
    public decimal? ActualOutWeight { get; set; }

    /// <summary>加工内容</summary>
    public string? ProcessContent { get; set; }

    /// <summary>回收目标规格（仅参考）</summary>
    public string? TargetSpecification { get; set; }

    /// <summary>回收制造状态（仅参考）</summary>
    public DeliveryState? TargetManufacturingStatus { get; set; }

    /// <summary>回收制态附录（仅参考）</summary>
    public string? TargetManufacturingStatusAppendix { get; set; }

    /// <summary>回收目标支数（必填）</summary>
    public int TargetQuantity { get; set; }

    /// <summary>回收目标重量(kg)（必填）</summary>
    public decimal TargetWeight { get; set; }

    /// <summary>要求回收率（百分比，1 位小数，如 96.5 表示 96.5%）</summary>
    public decimal RequiredRecoveryRate { get; set; }

    /// <summary>要求回收日期</summary>
    public DateTime? RequireRecoveryDate { get; set; }

    /// <summary>状态（服务端维护）</summary>
    public SubcontractOrderStatus Status { get; set; }

    /// <summary>计价单位（可空）</summary>
    public PricingUnit? PricingUnit { get; set; }

    /// <summary>单价（可空）</summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>估算总价（纯计算：单价 × 实发量；元/米因无米数恒为空）</summary>
    public decimal? TotalAmount
    {
        get
        {
            if (!PricingUnit.HasValue || !UnitPrice.HasValue) return null;
            decimal? basis = PricingUnit.Value switch
            {
                MES.Core.Enums.PricingUnit.PerKg => ActualOutWeight,
                MES.Core.Enums.PricingUnit.PerPiece => ActualOutQuantity,
                _ => null
            };
            if (basis is not decimal b) return null;
            return decimal.Round(UnitPrice.Value * b, 2, MidpointRounding.AwayFromZero);
        }
    }

    /// <summary>回收支数合计（两档之和，查询时由入库批汇总，不落库）</summary>
    public int? InQuantity { get; set; }

    /// <summary>回收重量(kg)合计（两档之和，查询时由入库批汇总，不落库）</summary>
    public decimal? InWeight { get; set; }

    /// <summary>已回收目标品支数（入库批仓库 = 外来成品待检区 EXTERNAL_FG 的汇总，不落库）</summary>
    public int? TargetInQuantity { get; set; }

    /// <summary>已回收目标品重量(kg)（入库批仓库 = 外来成品待检区 EXTERNAL_FG 的汇总，不落库）</summary>
    public decimal? TargetInWeight { get; set; }

    /// <summary>已回收非目标品支数（入库批仓库 ≠ 外来成品待检区的汇总，不落库）</summary>
    public int? NonTargetInQuantity { get; set; }

    /// <summary>已回收非目标品重量(kg)（入库批仓库 ≠ 外来成品待检区的汇总，不落库）</summary>
    public decimal? NonTargetInWeight { get; set; }

    /// <summary>强制完成（人工置完成）</summary>
    public bool IsForceCompleted { get; set; }

    public string? Remark { get; set; }

    /// <summary>
    /// 目标形态（纯计算，不落库）：委外工单为空/「非工单」/查不到工单/工单规格为空 → "-"；
    /// 目标规格 == 工单规格 → "成品"；≠ → "半成品"。
    /// </summary>
    public string? TargetForm { get; set; }

    /// <summary>
    /// 委外制成类（纯计算，不落库）：目标规格 == 本单发出规格 → "检验侧"；≠ → "生产侧"；无法判定 → "-"。
    /// </summary>
    public string? MadeCategory { get; set; }

    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedTime { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedTime { get; set; }
}

public class CreateSubcontractFinishedOrderRequest
{
    public int SupplierId { get; set; }
    public DateTime OrderDate { get; set; }
    public string? WorkOrderNo { get; set; }
    public MaterialForm OutMaterialForm { get; set; }
    public string? OutPlantGrade { get; set; }
    public string OutSpecification { get; set; } = null!;
    public int OutQuantity { get; set; }
    public decimal OutWeight { get; set; }
    public DeliveryState? OutManufacturingStatus { get; set; }
    public string? OutManufacturingStatusAppendix { get; set; }
    public string? ProcessContent { get; set; }
    public string? TargetSpecification { get; set; }
    public DeliveryState? TargetManufacturingStatus { get; set; }
    public string? TargetManufacturingStatusAppendix { get; set; }

    /// <summary>回收目标支数（必填）</summary>
    public int TargetQuantity { get; set; }

    /// <summary>回收目标重量(kg)（必填）</summary>
    public decimal TargetWeight { get; set; }

    /// <summary>计价单位（选填）</summary>
    public PricingUnit? PricingUnit { get; set; }

    /// <summary>单价（选填；总价 = 单价 × 实发量）</summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>要求回收率（百分比，1 位小数；不做全局默认值，必填）</summary>
    public decimal RequiredRecoveryRate { get; set; }

    public DateTime? RequireRecoveryDate { get; set; }
    public string? Remark { get; set; }
}

public class UpdateSubcontractFinishedOrderRequest
{
    public int SupplierId { get; set; }
    public string? WorkOrderNo { get; set; }
    public MaterialForm OutMaterialForm { get; set; }
    public string? OutPlantGrade { get; set; }
    public string OutSpecification { get; set; } = null!;
    public int OutQuantity { get; set; }
    public decimal OutWeight { get; set; }
    public DeliveryState? OutManufacturingStatus { get; set; }
    public string? OutManufacturingStatusAppendix { get; set; }
    public string? ProcessContent { get; set; }
    public string? TargetSpecification { get; set; }
    public DeliveryState? TargetManufacturingStatus { get; set; }
    public string? TargetManufacturingStatusAppendix { get; set; }

    /// <summary>回收目标支数（必填）</summary>
    public int TargetQuantity { get; set; }

    /// <summary>回收目标重量(kg)（必填）</summary>
    public decimal TargetWeight { get; set; }

    /// <summary>计价单位（选填）</summary>
    public PricingUnit? PricingUnit { get; set; }

    /// <summary>单价（选填；总价 = 单价 × 实发量）</summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>强制完成（人工置完成）</summary>
    public bool IsForceCompleted { get; set; }

    /// <summary>要求回收率（百分比，1 位小数；不做全局默认值，必填）</summary>
    public decimal RequiredRecoveryRate { get; set; }

    public DateTime? RequireRecoveryDate { get; set; }
    public string? Remark { get; set; }
}
