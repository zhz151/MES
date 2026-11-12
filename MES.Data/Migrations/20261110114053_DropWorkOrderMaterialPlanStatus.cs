using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropWorkOrderMaterialPlanStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaterialPlanRate",
                table: "WorkOrder");

            migrationBuilder.DropColumn(
                name: "MaterialPlanStatus",
                table: "WorkOrder");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "MaterialPlanRate",
                table: "WorkOrder",
                type: "decimal(5,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MaterialPlanStatus",
                table: "WorkOrder",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }
    }
}
