using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddActualOrderToWorkOrderExecutionSummary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ActualMaterialPlanRate",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FinishActualMaterialPlanRate",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FinishActualOrderWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PiercingActualMaterialPlanRate",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PiercingActualOrderWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SemiActualMaterialPlanRate",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SemiActualOrderWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ActualMaterialPlanRate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "FinishActualMaterialPlanRate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "FinishActualOrderWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "PiercingActualMaterialPlanRate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "PiercingActualOrderWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SemiActualMaterialPlanRate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SemiActualOrderWeight",
                table: "WorkOrderExecutionSummary");
        }
    }
}
