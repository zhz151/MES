using MES.Core.Enums;

namespace MES.Core.DTOs.WorkOrder;

/// <summary>
/// 在途明细来源类型（卡片「采购/委外单号」列的判别标识，前端据此选择状态/物料分类显示出口）
/// </summary>
public enum InTransitSourceType
{
    /// <summary>采购单</summary>
    Purchase,

    /// <summary>委外加工单（圆棒穿孔）</summary>
    Subcontract,
}

/// <summary>
/// 「在途量」下钻明细行（2026-09-17 用户指定 12 列）。
/// 工单用料列表点击「在途量」单元格弹出，列出该工单**仍有未到货 / 未回收余量**的单据：
/// · 采购单 —— <c>PurchaseOrder.SourceWorkOrderNo</c> 关联，取 <c>Weight &gt; ReceivedWeight</c>；
/// · 委外单（圆棒穿孔）—— <c>SubcontractReturnItem.SourceWorkOrderNo</c> 关联 + 产出物料分类 = 荒管，
///   取 <c>RequiredWeight &gt; ReturnedWeight</c>。
/// ⚠️ 退货量不在实体上，由「退货出库（ReturnOut）→ ReturnSourceInventoryBatchNo → 库存批 SourceOrderNo」
///    反查归集（采购按单号聚合、委外按序号聚合），与采购/委外模块列表页同口径。
/// ⚠️ 枚举/字典类字段一律只送英文 Key（物料分类 = MaterialForm 名、执行状态 = 各自状态枚举名），
///    中文由页面侧 DisplayHelper 解析（后端/DB 英文、前端中文）。
/// </summary>
public class InTransitDetailDto
{
    /// <summary>来源类型（Purchase / Subcontract），前端据此选用状态与物料分类显示出口</summary>
    public InTransitSourceType SourceType { get; set; }

    /// <summary>采购/委外单号</summary>
    public string OrderNo { get; set; } = null!;

    /// <summary>供应商</summary>
    public string? SupplierName { get; set; }

    /// <summary>下单日期</summary>
    public DateTime OrderDate { get; set; }

    /// <summary>物料分类（MaterialForm 枚举名）</summary>
    public MaterialForm MaterialCategory { get; set; }

    /// <summary>厂内钢种</summary>
    public string? PlantGrade { get; set; }

    /// <summary>规格</summary>
    public string? Specification { get; set; }

    /// <summary>需求支数</summary>
    public int? RequiredQuantity { get; set; }

    /// <summary>需求重量(kg)</summary>
    public decimal RequiredWeight { get; set; }

    /// <summary>执行状态（采购 = PurchaseOrderStatus 名，委外 = SubcontractOrderStatus 名）</summary>
    public string StatusKey { get; set; } = null!;

    /// <summary>到货截止日（采购 = 要求到货日期 / 委外 = 收回截止日期）</summary>
    public DateTime? DeadlineDate { get; set; }

    /// <summary>已到货支数（采购 = 已到货支数 / 委外 = 已回收支数）</summary>
    public int ReceivedQuantity { get; set; }

    /// <summary>已到货量(kg)（采购 = 已到货重量 / 委外 = 已回收重量）</summary>
    public decimal ReceivedWeight { get; set; }

    /// <summary>退货支数（退货出库反查归集；委外按序号级归集）</summary>
    public int ReturnQuantity { get; set; }

    /// <summary>退货量(kg)（退货出库反查归集；委外按序号级归集）</summary>
    public decimal ReturnWeight { get; set; }
}
