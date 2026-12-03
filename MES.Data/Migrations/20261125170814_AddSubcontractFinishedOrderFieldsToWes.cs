using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSubcontractFinishedOrderFieldsToWes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "SubInspMadeRatio",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubInspRawQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SubInspRawWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubInspRecoveredQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SubInspRecoveredWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubInspRecoveryDeadline",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubInspRecoveryStatus",
                table: "WorkOrderExecutionSummary",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubInspRequireRecoveryDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubInspStartDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubInspTargetQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SubInspTargetWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SubProdMadeRatio",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubProdRawQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SubProdRawWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubProdRecoveredQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SubProdRecoveredWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubProdRecoveryDeadline",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubProdRecoveryStatus",
                table: "WorkOrderExecutionSummary",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubProdRequireRecoveryDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubProdStartDate",
                table: "WorkOrderExecutionSummary",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubProdTargetQty",
                table: "WorkOrderExecutionSummary",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SubProdTargetWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SubInspMadeRatio",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubInspRawQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubInspRawWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubInspRecoveredQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubInspRecoveredWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubInspRecoveryDeadline",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubInspRecoveryStatus",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubInspRequireRecoveryDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubInspStartDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubInspTargetQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubInspTargetWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubProdMadeRatio",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubProdRawQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubProdRawWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubProdRecoveredQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubProdRecoveredWeight",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubProdRecoveryDeadline",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubProdRecoveryStatus",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubProdRequireRecoveryDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubProdStartDate",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubProdTargetQty",
                table: "WorkOrderExecutionSummary");

            migrationBuilder.DropColumn(
                name: "SubProdTargetWeight",
                table: "WorkOrderExecutionSummary");
        }
    }
}
