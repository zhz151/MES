using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddInventoryBatchPackagingNo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PackagingNo",
                table: "InventoryBatch",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_InventoryBatch_PackagingNo",
                table: "InventoryBatch",
                column: "PackagingNo");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InventoryBatch_PackagingNo",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "PackagingNo",
                table: "InventoryBatch");
        }
    }
}
