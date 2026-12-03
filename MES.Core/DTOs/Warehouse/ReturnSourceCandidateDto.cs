namespace MES.Core.DTOs.Warehouse;

/// <summary>
/// 退货出库「原采购/委外单」候选（按生产批次投料链自动溯源得出）。
/// </summary>
public class ReturnSourceCandidateDto
{
    /// <summary>原采购单号（外购）/ 委外单号（委外）</summary>
    public string SourceOrderNo { get; set; } = null!;

    /// <summary>入库来源（InboundSourceKeys：外购 / 委外）</summary>
    public string InboundSource { get; set; } = null!;

    /// <summary>供应商简称</summary>
    public string? SupplierName { get; set; }

    /// <summary>原入库号（选中后回填到退货出库的原入库号）</summary>
    public string InventoryBatchNo { get; set; } = null!;

    /// <summary>委外单明细序号（外购为空）</summary>
    public int? SourceOrderSequence { get; set; }

    /// <summary>工厂牌号</summary>
    public string? PlantGrade { get; set; }

    /// <summary>规格</summary>
    public string? Specification { get; set; }
}
