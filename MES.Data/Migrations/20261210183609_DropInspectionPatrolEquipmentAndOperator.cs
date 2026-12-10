using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropInspectionPatrolEquipmentAndOperator : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EquipmentName",
                table: "InspectionPatrol");

            migrationBuilder.DropColumn(
                name: "ProductionOperator",
                table: "InspectionPatrol");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EquipmentName",
                table: "InspectionPatrol",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductionOperator",
                table: "InspectionPatrol",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }
    }
}
