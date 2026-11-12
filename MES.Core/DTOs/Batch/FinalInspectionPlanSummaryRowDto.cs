namespace MES.Core.DTOs.Batch;

/// <summary>
/// 成检「待检批支重汇总」行（行=检验项，列=待检验/检验中/汇总数据）。
/// 2026-11-04 由计划排程上下文迁入批次执行上下文：数据源 100% 核心表，
/// 报表总览与成检计划页共用同一查询与端点口径。
/// 口径：某检验项统计「要求该检验项（Req=true）且 本成检类型尚未完成该检验（对应检验日期为空）」的看板批次，
/// 按看板档位（待检验/检验中）分列；已检完该检验项的批次（含「完成检验待入库」档）不计入；
/// 每列三值 = 批次数/生产支数/生产重量(kg)，预+正式合并、按批次去重；汇总数据列 = 两档之和。
/// </summary>
public class FinalInspectionPlanSummaryRowDto
{
    /// <summary>检验项中文名（PMI检验/表检/…/渗透）</summary>
    public string InspectionItemName { get; set; } = string.Empty;

    // ========== 待检验（无检验记录） ==========
    public int WaitingInspectionCount { get; set; }
    public int WaitingInspectionQuantity { get; set; }
    public decimal WaitingInspectionWeight { get; set; }

    // ========== 检验中（有本类型检验记录、要求项未全检；仅该检验项未检者计入） ==========
    public int InspectingCount { get; set; }
    public int InspectingQuantity { get; set; }
    public decimal InspectingWeight { get; set; }

    // ========== 汇总数据（两档之和） ==========
    public int TotalCount { get; set; }
    public int TotalQuantity { get; set; }
    public decimal TotalWeight { get; set; }
}
