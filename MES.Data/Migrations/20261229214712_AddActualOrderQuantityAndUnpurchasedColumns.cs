using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddActualOrderQuantityAndUnpurchasedColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FinishActualOrderQuantity",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PiercingActualOrderQuantity",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PurchasedPendingMaterialPlanRate",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "SemiActualOrderQuantity",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnpurchasedMaterialPlanRate",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "UnpurchasedWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FinishActualOrderQuantity",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "PiercingActualOrderQuantity",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "PurchasedPendingMaterialPlanRate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SemiActualOrderQuantity",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "UnpurchasedMaterialPlanRate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "UnpurchasedWeight",
                table: "WorkOrderExecutionSummary");
        }
    }
}
