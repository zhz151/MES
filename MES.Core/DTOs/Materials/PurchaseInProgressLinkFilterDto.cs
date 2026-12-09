namespace MES.Core.DTOs.Materials;

/// <summary>
/// 采购订单页「荒管在购 / 成品在购」卡片点击联动筛选条件（2026-12-09）。
/// 与在购单元格同源：命中的采购单 = 该（isFinished 物料分类）下、状态「已下单+部分到货」、
/// 逐单在购量(采购重量+退货量-已到货量) &gt; 0，且供应商（归一后）与工单紧急性同时匹配的采购单。
/// 故点击某格后主表筛选出的行集与格值逐单对齐。
/// </summary>
public class PurchaseInProgressLinkFilterDto
{
    /// <summary>true = 成品在购 / false = 荒管在购</summary>
    public bool IsFinished { get; set; }

    /// <summary>供应商（null/空 = 不限；"未填写供应商" = 匹配供应商为空的采购单）</summary>
    public string? SupplierName { get; set; }

    /// <summary>工单紧急性 Key（null = 不限；空字符串 = 未分级）。取值见 <see cref="MES.Core.Constants.UrgencyLevelKeys"/></summary>
    public string? UrgencyKey { get; set; }
}
