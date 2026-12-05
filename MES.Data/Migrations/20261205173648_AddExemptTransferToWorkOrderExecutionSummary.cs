using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddExemptTransferToWorkOrderExecutionSummary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CriticalExemptTransferEndDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CriticalExemptTransferQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "CriticalExemptTransferRatio",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CriticalExemptTransferStartDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CriticalExemptTransferWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTime>(
                name: "OrderExemptTransferEndDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OrderExemptTransferQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "OrderExemptTransferRatio",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "OrderExemptTransferStartDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OrderExemptTransferWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CriticalExemptTransferEndDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "CriticalExemptTransferQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "CriticalExemptTransferRatio",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "CriticalExemptTransferStartDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "CriticalExemptTransferWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "OrderExemptTransferEndDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "OrderExemptTransferQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "OrderExemptTransferRatio",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "OrderExemptTransferStartDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "OrderExemptTransferWeight",
                table: "WorkOrderExecutionSummary");
        }
    }
}
