using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReplaceInventoryReworkBatchUsageWithOutboundTiers : Migration
    {
        /// <inheritdoc />
        // ⚠️ 手工改写：EF 按属性序号把 4 个旧列错配成 RenameColumn（跨组串列），
        // 本表是纯派生读模型（RefreshAllAsync 全量重算），故一律 Drop + Add，不保留旧值。
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "InventoryPendingOutWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "InventoryBatchUsageWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "ReworkPendingOutWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "ReworkBatchUsageWeight", table: "WorkOrderExecutionSummary");

            migrationBuilder.AddColumn<decimal>(
                name: "InventoryOutUnopenedWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "InventoryOutSelfUsedWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "InventoryOutOtherUsedWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ReworkOutUnopenedWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "ReworkOutSelfUsedWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "ReworkOutOtherUsedWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "InventoryOutUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "InventoryOutSelfUsedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "InventoryOutOtherUsedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "ReworkOutUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "ReworkOutSelfUsedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "ReworkOutOtherUsedWeight", table: "WorkOrderExecutionSummary");

            migrationBuilder.AddColumn<decimal>(
                name: "InventoryPendingOutWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "InventoryBatchUsageWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "ReworkPendingOutWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "ReworkBatchUsageWeight",
                table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
        }
    }
}
