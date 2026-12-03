using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropInventoryBatchOrderMatchColumn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 删除前保留原值快照（OrderMatch 改为 DTO 依据工单号实时推导；快照仅供回溯核对，可随时清理）
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'InventoryBatch_OrderMatch_bak_20261116', N'U') IS NULL
BEGIN
    SELECT Id, OrderMatch INTO InventoryBatch_OrderMatch_bak_20261116 FROM InventoryBatch;
END");

            migrationBuilder.DropColumn(
                name: "OrderMatch",
                table: "InventoryBatch");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OrderMatch",
                table: "InventoryBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);
        }
    }
}
