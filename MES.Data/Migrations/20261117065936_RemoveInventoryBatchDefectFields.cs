using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveInventoryBatchDefectFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DefectReason",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "DefectRemark",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "LiabilityType",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "OriginalSupplier",
                table: "InventoryBatch");

            migrationBuilder.DropColumn(
                name: "TagNo",
                table: "InventoryBatch");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DefectReason",
                table: "InventoryBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DefectRemark",
                table: "InventoryBatch",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LiabilityType",
                table: "InventoryBatch",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalSupplier",
                table: "InventoryBatch",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TagNo",
                table: "InventoryBatch",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);
        }
    }
}
