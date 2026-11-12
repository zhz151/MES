using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class SimplifyWorkOrderExecutionDefectGroup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FinalInspectionDefectWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "FinalInspectionInProcessWarehouseWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "FinalInspectionReturnWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "FinalInspectionReworkWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "FinalInspectionScrapWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "FinalInspectionWarehouseWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ProcessInspectionDefectWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ProcessInspectionReturnWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ProcessInspectionReworkWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ProcessInspectionScrapWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ProcessInspectionWarehouseWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.AddColumn<int>(
                name: "ProcessInspectionDefectQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ConvertedFinishedDefectQty",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ConvertedFinishedDefectWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProcessInspectionDefectQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ConvertedFinishedDefectQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ConvertedFinishedDefectWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.AddColumn<int>(
                name: "FinalInspectionDefectWeight",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FinalInspectionInProcessWarehouseWeight",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FinalInspectionReturnWeight",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FinalInspectionReworkWeight",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FinalInspectionScrapWeight",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FinalInspectionWarehouseWeight",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProcessInspectionDefectWeight",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProcessInspectionReturnWeight",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProcessInspectionReworkWeight",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProcessInspectionScrapWeight",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProcessInspectionWarehouseWeight",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);
        }
    }
}
