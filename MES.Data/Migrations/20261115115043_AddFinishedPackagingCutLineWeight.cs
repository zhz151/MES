using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFinishedPackagingCutLineWeight : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "Weight",
                table: "FinishedPackagingCutLine",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);

            // 存量回填：按本行米数占整包总米数比例分摊包重（1 位小数，最后一标行补差）
            migrationBuilder.Sql(@"
;WITH base AS (
    SELECT c.Id, c.FinishedPackagingRecordId, c.SequenceNumber,
           r.Weight AS PackageWeight,
           c.Length * c.Quantity / 1000.0 AS RowMeters
    FROM FinishedPackagingCutLine c
    INNER JOIN FinishedPackagingRecord r ON r.Id = c.FinishedPackagingRecordId
), calc AS (
    SELECT b.*,
           SUM(b.RowMeters) OVER (PARTITION BY b.FinishedPackagingRecordId) AS TotalMeters,
           ROW_NUMBER() OVER (PARTITION BY b.FinishedPackagingRecordId ORDER BY b.SequenceNumber) AS Rn,
           COUNT(*)     OVER (PARTITION BY b.FinishedPackagingRecordId) AS Cnt
    FROM base b
), alloc AS (
    SELECT calc.*,
           CASE WHEN calc.TotalMeters <= 0 OR calc.PackageWeight <= 0 THEN 0
                WHEN calc.Rn = calc.Cnt THEN NULL
                ELSE ROUND(calc.RowMeters / calc.TotalMeters * calc.PackageWeight, 1)
           END AS RowWeight
    FROM calc
), prefix AS (
    SELECT alloc.*,
           ISNULL(SUM(ISNULL(alloc.RowWeight, 0)) OVER (
               PARTITION BY alloc.FinishedPackagingRecordId
               ORDER BY alloc.SequenceNumber
               ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS PrevSum
    FROM alloc
)
UPDATE c
SET Weight = CASE
        WHEN prefix.RowWeight IS NOT NULL THEN prefix.RowWeight
        ELSE ROUND(prefix.PackageWeight - prefix.PrevSum, 1)
    END
FROM FinishedPackagingCutLine c
INNER JOIN prefix ON prefix.Id = c.Id
WHERE c.Weight = 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Weight",
                table: "FinishedPackagingCutLine");
        }
    }
}
