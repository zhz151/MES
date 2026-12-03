using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPricingToSubcontractFinishedOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "InQuantity",
                table: "SubcontractFinishedOrder");

            migrationBuilder.DropColumn(
                name: "InWeight",
                table: "SubcontractFinishedOrder");

            migrationBuilder.AddColumn<string>(
                name: "PricingUnit",
                table: "SubcontractFinishedOrder",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitPrice",
                table: "SubcontractFinishedOrder",
                type: "decimal(18,4)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PricingUnit",
                table: "SubcontractFinishedOrder");

            migrationBuilder.DropColumn(
                name: "UnitPrice",
                table: "SubcontractFinishedOrder");

            migrationBuilder.AddColumn<int>(
                name: "InQuantity",
                table: "SubcontractFinishedOrder",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InWeight",
                table: "SubcontractFinishedOrder",
                type: "decimal(18,3)",
                nullable: true);
        }
    }
}
