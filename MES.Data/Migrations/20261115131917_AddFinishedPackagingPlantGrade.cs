using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFinishedPackagingPlantGrade : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PlantGrade",
                table: "FinishedPackagingRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // 存量回填：工厂牌号取主生产批次同名字段（幂等）
            migrationBuilder.Sql(@"
UPDATE r SET r.PlantGrade = b.PlantGrade
FROM FinishedPackagingRecord r
INNER JOIN ProductionBatch b ON b.ProductionBatchNo = r.ProductionBatchNo
WHERE r.PlantGrade IS NULL AND b.PlantGrade IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PlantGrade",
                table: "FinishedPackagingRecord");
        }
    }
}
