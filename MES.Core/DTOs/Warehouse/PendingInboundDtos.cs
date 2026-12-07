namespace MES.Core.DTOs.Warehouse;

/// <summary>
/// 待入库采购单（仓库入库页「物料采购」卡片）。
/// <para>口径：采购单状态为「已下单 / 部分到货」，即已下单但尚未到货完毕。</para>
/// </summary>
public class PendingPurchaseInboundDto
{
    /// <summary>采购单号（CG+yyMMdd+3位流水）</summary>
    public string OrderNo { get; set; } = string.Empty;

    /// <summary>供应商名称（简称）</summary>
    public string? SupplierName { get; set; }

    /// <summary>物料分类（MaterialForm 枚举名）</summary>
    public string MaterialCategory { get; set; } = string.Empty;

    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }

    /// <summary>名义规格</summary>
    public string? Specification { get; set; }

    /// <summary>采购支数</summary>
    public int? Quantity { get; set; }

    /// <summary>采购重量(kg)</summary>
    public decimal Weight { get; set; }

    /// <summary>已到货支数</summary>
    public int ReceivedQuantity { get; set; }

    /// <summary>已到货重量(kg)</summary>
    public decimal ReceivedWeight { get; set; }

    /// <summary>余量重量(kg) = 采购重量 − 已到货重量（最小 0）</summary>
    public decimal RemainingWeight { get; set; }

    /// <summary>来源工单号</summary>
    public string? SourceWorkOrderNo { get; set; }

    /// <summary>下单日期</summary>
    public DateTime OrderDate { get; set; }

    /// <summary>要求到货日期</summary>
    public DateTime RequiredDate { get; set; }

    /// <summary>采购状态（PurchaseOrderStatus 枚举名：Open / Partial）</summary>
    public string Status { get; set; } = string.Empty;
}

/// <summary>
/// 待入库委外穿孔（仓库入库页「委外穿孔」卡片）。
/// <para>荒管库：行粒度=委外明细子项（加工后荒管回收）；圆棒库：行粒度=委外单头（圆棒未加工退回，无序号）。</para>
/// <para>口径：已发出且未回收完毕；「未发出」不显示。</para>
/// </summary>
public class PendingPiercingInboundDto
{
    /// <summary>委外单号（WW+yyMMdd+3位流水）</summary>
    public string OrderNo { get; set; } = string.Empty;

    /// <summary>子项序号（行号，从 1 开始）；圆棒未加工退回为单头行，无序号 = null（2026-12-07）</summary>
    public int? Sequence { get; set; }

    /// <summary>供应商名称（简称）</summary>
    public string? SupplierName { get; set; }

    /// <summary>物料分类（MaterialForm 枚举名）：子项行=加工后形态；单头行=发出形态（圆棒）</summary>
    public string MaterialCategory { get; set; } = string.Empty;

    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }

    /// <summary>加工规格（单头行=发出规格）</summary>
    public string ProcessSpecification { get; set; } = string.Empty;

    /// <summary>需求支数（子项行=子项需求；单头行=**实际发出**支数，出库汇总）</summary>
    public int? RequiredQuantity { get; set; }

    /// <summary>需求重量(kg)（子项行=子项需求；单头行=**实际发出**重量，出库汇总）</summary>
    public decimal? RequiredWeight { get; set; }

    /// <summary>已回收支数（单头行=该单全部形态已回收）</summary>
    public int ReturnedQuantity { get; set; }

    /// <summary>已回收重量(kg)</summary>
    public decimal ReturnedWeight { get; set; }

    /// <summary>余量重量(kg) = 需求重量 − 已回收重量（最小 0）</summary>
    public decimal RemainingWeight { get; set; }

    /// <summary>来源工单号</summary>
    public string? SourceWorkOrderNo { get; set; }

    /// <summary>下单日期</summary>
    public DateTime OrderDate { get; set; }

    /// <summary>收回截止日期</summary>
    public DateTime? ReturnDeadline { get; set; }

    /// <summary>子项状态（SubcontractOrderStatus 枚举名：Sent=已发出未回收 / PartialReturned=部分回收）</summary>
    public string Status { get; set; } = string.Empty;
}

/// <summary>
/// 待入库委外制成品（仓库入库页「委外制成品」卡片）。
/// <para>口径：已发出且净回收未达完成线；「未发出」（实发量为 0）不显示。</para>
/// </summary>
public class PendingSubcontractFinishedInboundDto
{
    /// <summary>委外制成品单号（WZ+yyMMdd+3位流水）</summary>
    public string OrderNo { get; set; } = string.Empty;

    /// <summary>供应商名称（简称）</summary>
    public string? SupplierName { get; set; }

    /// <summary>发出物料分类（MaterialForm 枚举名）</summary>
    public string OutMaterialForm { get; set; } = string.Empty;

    /// <summary>发出工厂牌号</summary>
    public string? OutPlantGrade { get; set; }

    /// <summary>发出规格</summary>
    public string OutSpecification { get; set; } = string.Empty;

    /// <summary>目标规格</summary>
    public string? TargetSpecification { get; set; }

    /// <summary>要求回收率（百分比，如 96.5）</summary>
    public decimal RequiredRecoveryRate { get; set; }

    /// <summary>计划发出支数</summary>
    public int? OutQuantity { get; set; }

    /// <summary>计划发出重量(kg)</summary>
    public decimal OutWeight { get; set; }

    /// <summary>实发支数（出库汇总现算）</summary>
    public int ActualOutQuantity { get; set; }

    /// <summary>实发重量(kg)（出库汇总现算）</summary>
    public decimal ActualOutWeight { get; set; }

    /// <summary>已回收支数（入库汇总现算）</summary>
    public int InQuantity { get; set; }

    /// <summary>已回收重量(kg)（入库汇总现算）</summary>
    public decimal InWeight { get; set; }

    /// <summary>完成线重量(kg) = 实发重量 × 要求回收率</summary>
    public decimal CompletionLineWeight { get; set; }

    /// <summary>还差重量(kg) = 完成线重量 − 已回收重量（最小 0）</summary>
    public decimal RemainingWeight { get; set; }

    /// <summary>工单号</summary>
    public string? WorkOrderNo { get; set; }

    /// <summary>下单日期</summary>
    public DateTime OrderDate { get; set; }

    /// <summary>要求回收日期</summary>
    public DateTime? RequireRecoveryDate { get; set; }

    /// <summary>状态（SubcontractOrderStatus 枚举名：Sent=已发出未回收 / PartialReturned=部分回收）</summary>
    public string Status { get; set; } = string.Empty;
}
