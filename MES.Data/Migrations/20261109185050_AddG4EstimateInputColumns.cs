using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddG4EstimateInputColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "InputMultiple",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "InventoryOutSelfUsedQuantity",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "InventoryOutUnopenedQuantity",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SplitInputQuantity",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "InputMultiple",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "InventoryOutSelfUsedQuantity",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "InventoryOutUnopenedQuantity",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SplitInputQuantity",
                table: "WorkOrderExecutionSummary");
        }
    }
}
