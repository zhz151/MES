using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFinishedPackagingMinMaxLength : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "MaxLength",
                table: "FinishedPackagingRecord",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MinLength",
                table: "FinishedPackagingRecord",
                type: "decimal(18,2)",
                nullable: true);

            // 存量回填：按主生产批次快照补 MinLength / MaxLength（如范围尺 P2612013 → 7000/9000）
            migrationBuilder.Sql(@"
UPDATE r
SET r.MinLength = b.MinLength,
    r.MaxLength = b.MaxLength
FROM [FinishedPackagingRecord] r
INNER JOIN [ProductionBatch] b ON b.ProductionBatchNo = r.ProductionBatchNo
WHERE r.MinLength IS NULL AND r.MaxLength IS NULL
  AND (b.MinLength IS NOT NULL OR b.MaxLength IS NOT NULL);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaxLength",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "MinLength",
                table: "FinishedPackagingRecord");
        }
    }
}
