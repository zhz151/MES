using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropUnusedBatchProcessInspectionFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsSplitExhausted",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "ProcessInspectionNeedAdjust",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "ProcessInspectionQualifiedQty",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "ProcessInspectionQualifiedWeight",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "ProcessInspectionReworkWeight",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "ProcessInspectionScrapWeight",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "ProcessInspectionTheoreticalQty",
                table: "ProductionBatch");

            // 「过程检需调整」判定已随字段删除 → 清掉对应配置参数（生产阈值不再需要该比率）
            migrationBuilder.Sql(@"
DELETE FROM ConfigParameters
WHERE Category = 'ProductionThreshold' AND ParamKey = 'ProcessInspectionNeedAdjustRatio';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsSplitExhausted",
                table: "ProductionBatch",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ProcessInspectionNeedAdjust",
                table: "ProductionBatch",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProcessInspectionQualifiedQty",
                table: "ProductionBatch",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ProcessInspectionQualifiedWeight",
                table: "ProductionBatch",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProcessInspectionReworkWeight",
                table: "ProductionBatch",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProcessInspectionScrapWeight",
                table: "ProductionBatch",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProcessInspectionTheoreticalQty",
                table: "ProductionBatch",
                type: "int",
                nullable: true);

            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM ConfigParameters WHERE Category = 'ProductionThreshold' AND ParamKey = 'ProcessInspectionNeedAdjustRatio')
INSERT INTO ConfigParameters
    (Category, CategoryDisplay, Context, ParamKey, ParamValue, Remark, CreatedTime, CreatedBy, UpdatedTime, UpdatedBy)
VALUES
    ('ProductionThreshold', '批次-生产阈值', '批次', 'ProcessInspectionNeedAdjustRatio', 0.03,
     '过程检需调整判定偏差比率(理论成品支偏差>此比率判定需调整)',
     SYSDATETIMEOFFSET(), 'system', SYSDATETIMEOFFSET(), 'system');");
        }
    }
}
