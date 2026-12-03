using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRealtimePreLossOutputQty : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "RealtimePreLossOutputQty",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "RealtimePreLossOutputQty",
                table: "ProductionBatch",
                type: "int",
                nullable: true);

            // 一次性回填（与 ProductionRecordService.ComputeRealtimePreLossOutputQty 同口径）：
            //   定尺族（Fixed/MultiFixed）→ floor(投料理论成品支 × 尚未报工道次的累计系数)；
            //   「尚未报工」= 该生产模式在本批次无生产记录且无检验记录；非定尺族 → NULL。
            migrationBuilder.Sql(@"
;WITH cfg AS (
    SELECT
        MAX(CASE WHEN ParamKey = N'ColdRollRatio' THEN ParamValue END) AS ColdRoll,
        MAX(CASE WHEN ParamKey = N'ColdDrawRatio' THEN ParamValue END) AS ColdDraw,
        MAX(CASE WHEN ParamKey = N'FinalInspectionRatio' THEN ParamValue END) AS FinalInspection,
        MAX(CASE WHEN ParamKey = N'FinalInspectionPurchaseRatio' THEN ParamValue END) AS FinalInspectionPurchase
    FROM ConfigParameters WHERE Category = N'BatchPreLossRatio'
),
pending AS (
    SELECT pg.ProductionBatchId,
           SUM(CASE
                 WHEN pg.ProcessName IN (N'ColdRoll60', N'ColdRoll50', N'ColdRoll30', N'ColdRoll20', N'ThreeRollColdRoll',
                                         N'60冷轧', N'50冷轧', N'30冷轧', N'20冷轧', N'三辊冷轧') THEN cfg.ColdRoll
                 WHEN pg.ProcessName IN (N'ColdDraw', N'冷拔') THEN cfg.ColdDraw
                 WHEN pg.ProcessName IN (N'AdditionalFinalInspection', N'成检') THEN
                      CASE WHEN b.ProductionType = N'OutsourcedPurchased' THEN cfg.FinalInspectionPurchase ELSE cfg.FinalInspection END
                 ELSE 0
               END) AS Ratio
    FROM ProcessGroup pg
    CROSS JOIN cfg
    JOIN ProductionBatch b ON b.Id = pg.ProductionBatchId
    WHERE NOT EXISTS (SELECT 1 FROM ProductionRecord pr WHERE pr.ProcessGroupId = pg.Id)
      AND NOT EXISTS (SELECT 1 FROM QualityInspectionRecord qir WHERE qir.ProcessGroupId = pg.Id)
    GROUP BY pg.ProductionBatchId
)
UPDATE b
SET RealtimePreLossOutputQty =
    CASE
      WHEN ISNULL(b.LengthStatus, N'') NOT IN (N'Fixed', N'MultiFixed') THEN NULL
      WHEN b.TheoreticalOutputQty IS NULL THEN 0
      ELSE CAST(FLOOR(b.TheoreticalOutputQty * ISNULL(p.Ratio, 0)) AS int)
    END
FROM ProductionBatch b
LEFT JOIN pending p ON p.ProductionBatchId = b.Id;

-- 工单执行读模型回填 = Σ 目标批次（制造物品=订单成品/关键成品）的同名列
;WITH sums AS (
    SELECT WorkOrderNo,
           SUM(CAST(ISNULL(RealtimePreLossOutputQty, 0) AS decimal(18,3))) AS Total
    FROM ProductionBatch
    WHERE ManufacturingItem IN (N'OrderFinished', N'CriticalFinished')
    GROUP BY WorkOrderNo
)
UPDATE w
SET RealtimePreLossOutputQty = ISNULL(s.Total, 0)
FROM WorkOrderExecutionSummary w
LEFT JOIN sums s ON s.WorkOrderNo = w.WorkOrderNo;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RealtimePreLossOutputQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "RealtimePreLossOutputQty",
                table: "ProductionBatch");
        }
    }
}
