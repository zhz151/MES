using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSequenceHalfStep : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "TargetSequence",
                table: "BatchPlanSchedules",
                type: "decimal(18,1)",
                precision: 18,
                scale: 1,
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "ExecutionSequence",
                table: "BatchPlanSchedules",
                type: "decimal(18,1)",
                precision: 18,
                scale: 1,
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            // 存量回填（2026-12-21 半档口径）：
            // 1) 目标序：流转 + 完工目标=生产中（CompletionGoal = 0）且有效目标序（>0，降级行 0 不动）→ 原整数 - 0.5
            migrationBuilder.Sql(@"
UPDATE BatchPlanSchedules
SET TargetSequence = TargetSequence - 0.5
WHERE IsFlow = 1 AND CompletionGoal = 0 AND TargetSequence IS NOT NULL AND TargetSequence > 0;");

            // 2) 执行序：批次当前工段未完工（CurrentSectionCompleted = 0，null/1 均按已完工整档）→ 原整数 - 0.5
            //    （快照与批次实时状态可能有时间差；下次「全量计划」会按实时状态重算精确值）
            migrationBuilder.Sql(@"
UPDATE bps
SET ExecutionSequence = bps.ExecutionSequence - 0.5
FROM BatchPlanSchedules bps
INNER JOIN ProductionBatch pb ON pb.Id = bps.BatchId
WHERE pb.CurrentSectionCompleted = 0
  AND bps.ExecutionSequence IS NOT NULL
  AND bps.ExecutionSequence > 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "TargetSequence",
                table: "BatchPlanSchedules",
                type: "int",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,1)",
                oldPrecision: 18,
                oldScale: 1,
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "ExecutionSequence",
                table: "BatchPlanSchedules",
                type: "int",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,1)",
                oldPrecision: 18,
                oldScale: 1,
                oldNullable: true);
        }
    }
}
