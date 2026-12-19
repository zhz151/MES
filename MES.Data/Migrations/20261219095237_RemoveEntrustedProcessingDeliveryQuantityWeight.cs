using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveEntrustedProcessingDeliveryQuantityWeight : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DeliveryQuantity",
                table: "EntrustedProcessingOrder");

            migrationBuilder.DropColumn(
                name: "DeliveryWeight",
                table: "EntrustedProcessingOrder");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DeliveryQuantity",
                table: "EntrustedProcessingOrder",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "DeliveryWeight",
                table: "EntrustedProcessingOrder",
                type: "decimal(18,3)",
                nullable: false,
                defaultValue: 0m);
        }
    }
}
