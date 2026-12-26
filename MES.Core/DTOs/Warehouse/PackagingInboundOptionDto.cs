namespace MES.Core.DTOs.Warehouse;

/// <summary>
/// 成品包装记录候选（订单成品区入库页「包装编号」下拉选项 + 自动填充数据源）。
/// <para>
/// 仓库上下文只读引用质量上下文的 <c>FinishedPackagingRecord</c>：成品包装接口全部要求质量角色，
/// 仓库用户无法调用，故由本 DTO 经 <c>api/inventory/packaging-options</c>（仅仓库角色）提供。
/// </para>
/// </summary>
public class PackagingInboundOptionDto
{
    /// <summary>包装编号（P + yyMMdd + "-" + 3 位流水）</summary>
    public string PackagingNo { get; set; } = string.Empty;

    /// <summary>包装日期</summary>
    public DateTime PackagingDate { get; set; }

    /// <summary>主生产批号</summary>
    public string ProductionBatchNo { get; set; } = string.Empty;

    /// <summary>附加批次（含主批号，「；」分隔）</summary>
    public string? AdditionalBatchNos { get; set; }

    /// <summary>支数</summary>
    public int? Quantity { get; set; }

    /// <summary>重量(kg)</summary>
    public decimal Weight { get; set; }

    /// <summary>米数</summary>
    public decimal? Meters { get; set; }

    /// <summary>理算重量(kg)</summary>
    public decimal? TheoreticalWeight { get; set; }

    // ===== 填充组（包装记录落库快照，直接回带到入库行；2026-11-24 起含工厂牌号/规格/制造状态/制态附录） =====

    public string? HeatNo { get; set; }
    public string? PlantGrade { get; set; }
    /// <summary>名义规格（读包装记录快照）</summary>
    public string? Specification { get; set; }
    /// <summary>实际规格（读包装记录快照）</summary>
    public string? ActualSpecification { get; set; }
    public string? ManufacturingStatus { get; set; }
    public string? ManufacturingStatusAppendix { get; set; }
    public string? LengthStatus { get; set; }
    /// <summary>最小长度(mm)（读包装记录快照；范围尺入库校验依据）</summary>
    public decimal? MinLength { get; set; }
    /// <summary>最大长度(mm)（读包装记录快照；范围尺入库校验依据）</summary>
    public decimal? MaxLength { get; set; }

    /// <summary>来料单位（取自主生产批次 SourceName，包装记录本身不存，2026-11-19）</summary>
    public string? SourceName { get; set; }

    /// <summary>生产类型（取自主生产批次 ProductionType 枚举名，包装记录本身不存，2026-11-19）</summary>
    public string? ProductionType { get; set; }

    /// <summary>工单号（读包装记录自身快照，2026-11-19 起落库）</summary>
    public string? WorkOrderNo { get; set; }

    // ===== 已入库汇总（同一包装编号 1:N，供操作员判断是否已入库） =====

    /// <summary>该包装编号已入库支数合计</summary>
    public int InboundQuantity { get; set; }

    /// <summary>该包装编号已入库重量合计(kg)</summary>
    public decimal InboundWeight { get; set; }

    // ===== 剩余量（整包口径：包装量 − 已入库量） =====

    /// <summary>剩余未入库支数（包装支数 − 已入库支数，最小 0）</summary>
    public int RemainingQuantity { get; set; }

    /// <summary>剩余未入库重量(kg)（包装重量 − 已入库重量，最小 0）</summary>
    public decimal RemainingWeight { get; set; }

    // ===== 定尺明细（非定尺包装为空列表 → 入库时按 1 行整包处理） =====

    /// <summary>
    /// 该包装的定尺明细（按长度分行），每行带各自已入库量/剩余量。
    /// 入库页按此展开为多行：1 条明细 = 1 行入库。
    /// </summary>
    public List<PackagingInboundLineDto> CutLines { get; set; } = new();
}

/// <summary>
/// 包装定尺明细行（长度维度）：入库页展开行 + 按「包装编号+长度」累计校验的数据源。
/// </summary>
public class PackagingInboundLineDto
{
    /// <summary>定尺长度(mm)</summary>
    public decimal Length { get; set; }

    /// <summary>该长度支数</summary>
    public int Quantity { get; set; }

    /// <summary>该长度重量(kg)</summary>
    public decimal Weight { get; set; }

    /// <summary>该长度已入库支数</summary>
    public int InboundQuantity { get; set; }

    /// <summary>该长度已入库重量(kg)</summary>
    public decimal InboundWeight { get; set; }

    /// <summary>该长度剩余未入库支数（最小 0）</summary>
    public int RemainingQuantity { get; set; }

    /// <summary>该长度剩余未入库重量(kg)（最小 0）</summary>
    public decimal RemainingWeight { get; set; }
}
