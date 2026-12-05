using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveNonRegularOutboundFromWorkOrderExecutionSummary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NonRegularOutEndDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "NonRegularOutQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "NonRegularOutRatio",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "NonRegularOutWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "StockOutRatio",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "StockOutWeight",
                table: "WorkOrderExecutionSummary");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "NonRegularOutEndDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NonRegularOutQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "NonRegularOutRatio",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "NonRegularOutWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "StockOutRatio",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "StockOutWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
        }
    }
}
