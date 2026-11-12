using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveInventoryAndReworkPlanWeightColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "InventoryPlanTotalPieces",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "InventoryPlanTotalWeight",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "ReworkPlanTotalPieces",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "ReworkPlanTotalWeight",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "InventoryOutWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "InventoryPlanWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ReworkPlanInputWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ReworkPlanWeight",
                table: "WorkOrderExecutionSummary");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InventoryPlanTotalPieces",
                table: "WorkOrderListSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InventoryPlanTotalWeight",
                table: "WorkOrderListSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReworkPlanTotalPieces",
                table: "WorkOrderListSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReworkPlanTotalWeight",
                table: "WorkOrderListSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InventoryOutWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "InventoryPlanWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReworkPlanInputWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReworkPlanWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
        }
    }
}
