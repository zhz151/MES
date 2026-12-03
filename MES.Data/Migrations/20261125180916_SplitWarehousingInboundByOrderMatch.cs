using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class SplitWarehousingInboundByOrderMatch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CriticalInboundEndDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CriticalInboundQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "CriticalInboundRatio",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CriticalInboundStartDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CriticalInboundWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EffectiveInboundRatio",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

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

            migrationBuilder.AddColumn<DateTime>(
                name: "OrderInboundEndDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OrderInboundQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "OrderInboundRatio",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "OrderInboundStartDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OrderInboundWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CriticalInboundEndDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "CriticalInboundQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "CriticalInboundRatio",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "CriticalInboundStartDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "CriticalInboundWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "EffectiveInboundRatio",
                table: "WorkOrderExecutionSummary");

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
                name: "OrderInboundEndDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "OrderInboundQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "OrderInboundRatio",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "OrderInboundStartDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "OrderInboundWeight",
                table: "WorkOrderExecutionSummary");
        }
    }
}
