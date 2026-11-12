using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSourceTypeToProductionBatchInventory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "InventoryBatchId",
                table: "ProductionBatchInventory",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<int>(
                name: "SourceProductionBatchId",
                table: "ProductionBatchInventory",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceType",
                table: "ProductionBatchInventory",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Warehouse");

            migrationBuilder.CreateIndex(
                name: "IX_PBI_SourceProductionBatchId",
                table: "ProductionBatchInventory",
                column: "SourceProductionBatchId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PBI_SourceProductionBatchId",
                table: "ProductionBatchInventory");

            migrationBuilder.DropColumn(
                name: "SourceProductionBatchId",
                table: "ProductionBatchInventory");

            migrationBuilder.DropColumn(
                name: "SourceType",
                table: "ProductionBatchInventory");

            migrationBuilder.AlterColumn<int>(
                name: "InventoryBatchId",
                table: "ProductionBatchInventory",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}
