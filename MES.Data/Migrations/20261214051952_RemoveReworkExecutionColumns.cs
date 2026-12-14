using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveReworkExecutionColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PendingReworkOutputQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "PendingReworkOutputWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ReworkInputConsistency",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ReworkStatus",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ReworkTheoreticalOutputQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ReworkTheoreticalOutputWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ReworkTheoreticalProduceQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "ReworkTheoreticalProduceWeight",
                table: "WorkOrderExecutionSummary");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "PendingReworkOutputQty",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PendingReworkOutputWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReworkInputConsistency",
                table: "WorkOrderExecutionSummary",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReworkStatus",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "ReworkTheoreticalOutputQty",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReworkTheoreticalOutputWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "ReworkTheoreticalProduceQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReworkTheoreticalProduceWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);
        }
    }
}
