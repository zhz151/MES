using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RefactorFinishedPackagingAndInspectionSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FinishedPackagingCutLine_RecordId",
                table: "FinishedPackagingCutLine");

            migrationBuilder.DropColumn(
                name: "SalesOrderNo",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "WorkOrderNo",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "PackagingNo",
                table: "FinishedPackagingCutLine");

            migrationBuilder.AddColumn<string>(
                name: "Specification",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // 存量回填：检验记录「规格」改为落库快照，按生产批号取主生产批次的规格
            migrationBuilder.Sql(@"
UPDATE r
SET r.Specification = b.Specification
FROM QualityInspectionRecord r
INNER JOIN ProductionBatch b ON b.ProductionBatchNo = r.ProductionBatchNo
WHERE r.Specification IS NULL
  AND b.Specification IS NOT NULL;");

            migrationBuilder.CreateIndex(
                name: "UK_FinishedPackagingCutLine_Record_Sequence",
                table: "FinishedPackagingCutLine",
                columns: new[] { "FinishedPackagingRecordId", "SequenceNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UK_FinishedPackagingCutLine_Record_Sequence",
                table: "FinishedPackagingCutLine");

            migrationBuilder.DropColumn(
                name: "Specification",
                table: "QualityInspectionRecord");

            migrationBuilder.AddColumn<string>(
                name: "SalesOrderNo",
                table: "FinishedPackagingRecord",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkOrderNo",
                table: "FinishedPackagingRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PackagingNo",
                table: "FinishedPackagingCutLine",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FinishedPackagingCutLine_RecordId",
                table: "FinishedPackagingCutLine",
                column: "FinishedPackagingRecordId");
        }
    }
}
