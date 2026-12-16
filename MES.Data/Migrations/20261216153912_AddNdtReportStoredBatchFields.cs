using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddNdtReportStoredBatchFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FurnaceNo",
                table: "NdtInspectionReport",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlantGrade",
                table: "NdtInspectionReport",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductStandard",
                table: "NdtInspectionReport",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StandardGrade",
                table: "NdtInspectionReport",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkOrderNo",
                table: "NdtInspectionReport",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // 历史数据回填：按生产批号从 ProductionBatch 带出炉号/关联工单号/工厂牌号/产品标准
            migrationBuilder.Sql(@"
UPDATE n
SET n.FurnaceNo = ISNULL(n.FurnaceNo, b.SourceHeatNo),
    n.WorkOrderNo = ISNULL(n.WorkOrderNo, b.WorkOrderNo),
    n.PlantGrade = ISNULL(n.PlantGrade, b.PlantGrade),
    n.ProductStandard = ISNULL(n.ProductStandard, b.StandardCode)
FROM NdtInspectionReport n
INNER JOIN ProductionBatch b ON b.ProductionBatchNo = n.ProductionBatchNo
WHERE n.FurnaceNo IS NULL OR n.WorkOrderNo IS NULL OR n.PlantGrade IS NULL OR n.ProductStandard IS NULL;");

            // 历史数据回填：按工单号从 WorkOrder 带出标准牌号
            migrationBuilder.Sql(@"
UPDATE n
SET n.StandardGrade = ISNULL(n.StandardGrade, w.StandardGrade)
FROM NdtInspectionReport n
INNER JOIN WorkOrder w ON w.WorkOrderNo = n.WorkOrderNo
WHERE n.StandardGrade IS NULL AND n.WorkOrderNo IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FurnaceNo",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "PlantGrade",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "ProductStandard",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "StandardGrade",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "WorkOrderNo",
                table: "NdtInspectionReport");
        }
    }
}
