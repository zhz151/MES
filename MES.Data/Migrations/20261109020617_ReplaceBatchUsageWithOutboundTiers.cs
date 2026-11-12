using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReplaceBatchUsageWithOutboundTiers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 旧「批次使用量」→ 新「出库三档」语义完全不同（批次投料使用量 vs 出库量拆分），
            // EF 自动生成的 RenameColumn 按属性序号交叉错配，故手工改为删旧列 + 加新列。
            // 本表为派生的工单执行读模型，RefreshAllAsync 全量重算会立即回填全部新列。
            migrationBuilder.DropColumn(name: "PiercingBatchUsageWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "SemiBatchUsageWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "FinishBatchUsageWeight", table: "WorkOrderExecutionSummary");

            migrationBuilder.AddColumn<decimal>(
                name: "PiercingOutUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "PiercingOutSelfUsedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "PiercingOutOtherUsedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SemiOutUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "SemiOutSelfUsedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "SemiOutOtherUsedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "FinishOutUnopenedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "FinishOutSelfUsedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "FinishOutOtherUsedWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "PiercingOutUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "PiercingOutSelfUsedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "PiercingOutOtherUsedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "SemiOutUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "SemiOutSelfUsedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "SemiOutOtherUsedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "FinishOutUnopenedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "FinishOutSelfUsedWeight", table: "WorkOrderExecutionSummary");
            migrationBuilder.DropColumn(name: "FinishOutOtherUsedWeight", table: "WorkOrderExecutionSummary");

            migrationBuilder.AddColumn<decimal>(
                name: "PiercingBatchUsageWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "SemiBatchUsageWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
            migrationBuilder.AddColumn<decimal>(
                name: "FinishBatchUsageWeight", table: "WorkOrderExecutionSummary",
                type: "decimal(18,3)", nullable: false, defaultValue: 0m);
        }
    }
}
