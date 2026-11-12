using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveMainNoAggregateFieldsFromWorkOrderListSummary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MainNoAttentionProcess",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "MainNoCutoffArrivalDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "MainNoFlowOutputRatio",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "MainNoFlowStatus",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "MainNoInputOutputRatio",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "MainNoInputStatus",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "MainNoWarehousingStatus",
                table: "WorkOrderExecutionSummary");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MainNoAttentionProcess",
                table: "WorkOrderExecutionSummary",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "MainNoCutoffArrivalDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MainNoFlowOutputRatio",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MainNoFlowStatus",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "MainNoInputOutputRatio",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MainNoInputStatus",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MainNoWarehousingStatus",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }
    }
}
