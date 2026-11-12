using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionBatchNoToProductionRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProductionBatchNo",
                table: "ProductionRecord",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            // 存量回填：按外键 ProductionBatchId JOIN 生产批次取批号（不按文本匹配）
            migrationBuilder.Sql(@"
UPDATE pr
SET pr.ProductionBatchNo = pb.ProductionBatchNo
FROM [ProductionRecord] pr
INNER JOIN [ProductionBatch] pb ON pb.[Id] = pr.[ProductionBatchId]
WHERE pr.ProductionBatchNo IS NULL;");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionRecord_ProductionBatchNo",
                table: "ProductionRecord",
                column: "ProductionBatchNo");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProductionRecord_ProductionBatchNo",
                table: "ProductionRecord");

            migrationBuilder.DropColumn(
                name: "ProductionBatchNo",
                table: "ProductionRecord");
        }
    }
}
