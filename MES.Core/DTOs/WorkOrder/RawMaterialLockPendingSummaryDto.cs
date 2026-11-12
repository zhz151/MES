namespace MES.Core.DTOs.WorkOrder;

/// <summary>
/// 原锁计划「待投料量汇总」DTO（全部数值单位 kg，前端 /1000 转吨 F1）
/// </summary>
public class RawMaterialLockPendingSummaryDto
{
    /// <summary>参与汇总的工单数（ScheduleStage=2 原料锁定；待投料口径排除「单一成品采购」工单）</summary>
    public int TotalOrderCount { get; set; }

    /// <summary>
    /// 矩阵涉及的工单数（**按工单号去重**，2026-09-17 用户决策：卡片顶部「工单总数」展示口径）。
    /// 口径 = 对矩阵任意单元格做出贡献的工单（含执行档「未购 / 在途」两行的量、含成购行），
    /// ⚠️ **排除暂停档**（矩阵列不含「暂停」，该档工单在表中不可见故不计）；
    /// ⚠️ 与 <see cref="TotalOrderCount"/> 天然不等（后者为 ScheduleStage=2 工单级标量、排除「单一成品采购」），
    /// 与 <see cref="MatrixGrandTotals"/> 的 Count 亦不等（后者是各格计数之和，拆行模式下同一工单可被计两次）。
    /// </summary>
    public int MatrixDistinctOrderCount { get; set; }

    /// <summary>计划投料总重（kg，同上排除「单一成品采购」工单）</summary>
    public decimal TotalWeight { get; set; }

    /// <summary>待投原料量（kg，Σ PendingCalc；排除「单一成品采购」工单）</summary>
    public decimal PendingWeight { get; set; }

    /// <summary>成购工单行数（仅 ExecutePlan 执行用料计划工单，FinishPlanWeight &gt; 0）</summary>
    public int PurchaseCount { get; set; }

    /// <summary>成购总重（kg，Σ PurchaseCalc；仅 ExecutePlan 执行用料计划工单）</summary>
    public decimal PurchaseWeight { get; set; }

    /// <summary>
    /// 待投原料矩阵行标签（基础 4 行 = RawMaterialLockRemarkKeys 全备注中文；拆行模式 = RawMaterialLockMatrixRows.SplitRows **7 行**）。
    /// ⚠️ 7 行是全行集，两个矩阵各自按行键子集渲染：待投料矩阵 <c>PendingRows</c>（6 行，无「部分采购」）、成购矩阵 <c>PurchaseRows</c>（4 行）。
    /// </summary>
    public List<string> MatrixRowLabels { get; set; } = new();

    /// <summary>待投原料矩阵列标签（5：UrgencyLevelKeys 排除 EPaused 中文）</summary>
    public List<string> MatrixColumnLabels { get; set; } = new();

    /// <summary>待投原料矩阵行（基础 4 行 / 拆行模式 7 行，与 MatrixRowLabels 同序）</summary>
    public List<PendingMatrixRowDto> MatrixRows { get; set; } = new();

    /// <summary>待投原料矩阵 5 列合计（每列一个，与 MatrixColumnLabels 对齐）</summary>
    public List<PendingMatrixTotalsDto> MatrixColumnTotals { get; set; } = new();

    /// <summary>待投原料矩阵全表合计</summary>
    public PendingMatrixTotalsDto MatrixGrandTotals { get; set; } = new();
}

/// <summary>待投料矩阵行</summary>
public class PendingMatrixRowDto
{
    /// <summary>5 列单元格（列 = UrgencyLevelKeys 排除 EPaused）</summary>
    public List<PendingMatrixCellDto> Cells { get; set; } = new();

    /// <summary>行工单数</summary>
    public int RowCount { get; set; }

    /// <summary>行待投料重（kg）</summary>
    public decimal RowPendingWeight { get; set; }

    /// <summary>行待购工单行数</summary>
    public int RowPurchaseCount { get; set; }

    /// <summary>行待购重（kg）</summary>
    public decimal RowPurchaseWeight { get; set; }
}

/// <summary>待投料矩阵单元格（备注 × 计划性）</summary>
public class PendingMatrixCellDto
{
    public int Count { get; set; }
    public decimal PendingWeight { get; set; }
    public int PurchaseCount { get; set; }
    public decimal PurchaseWeight { get; set; }
}

/// <summary>待投料矩阵列/全表合计</summary>
public class PendingMatrixTotalsDto
{
    public int Count { get; set; }
    public decimal PendingWeight { get; set; }
    public int PurchaseCount { get; set; }
    public decimal PurchaseWeight { get; set; }
}
