using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSnapshotFieldsToFinishedPackaging : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ActualSpecification",
                table: "FinishedPackagingRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManufacturingStatus",
                table: "FinishedPackagingRecord",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManufacturingStatusAppendix",
                table: "FinishedPackagingRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlantGrade",
                table: "FinishedPackagingRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Specification",
                table: "FinishedPackagingRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // 存量回填：2026-11-24 之前已落库的包装记录，工厂牌号 / 名义规格 / 制造状态 / 制态附录
            // 原先由生产批次实时取数，改落库快照后需一次性写入（实际规格无快照源，保持 NULL）。
            // 制态附录源列 nvarchar(400)、新列 nvarchar(100)，超长截断（现存数据均为空，不受影响）。
            migrationBuilder.Sql(@"
UPDATE r
SET r.PlantGrade = b.PlantGrade,
    r.Specification = b.Specification,
    r.ManufacturingStatus = b.ManufacturingStatus,
    r.ManufacturingStatusAppendix = LEFT(b.ManufacturingStatusAppendix, 100)
FROM FinishedPackagingRecord r
INNER JOIN ProductionBatch b ON b.ProductionBatchNo = r.ProductionBatchNo
WHERE r.PlantGrade IS NULL
  AND r.Specification IS NULL
  AND r.ManufacturingStatus IS NULL
  AND r.ManufacturingStatusAppendix IS NULL;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ActualSpecification",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "ManufacturingStatus",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "ManufacturingStatusAppendix",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "PlantGrade",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "Specification",
                table: "FinishedPackagingRecord");
        }
    }
}
