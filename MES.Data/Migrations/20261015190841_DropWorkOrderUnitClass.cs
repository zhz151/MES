using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropWorkOrderUnitClass : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UnitClass",
                table: "WorkOrderListSummary");

            migrationBuilder.DropColumn(
                name: "UnitClass",
                table: "WorkOrder");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UnitClass",
                table: "WorkOrderListSummary",
                type: "nvarchar(4)",
                maxLength: 4,
                nullable: false,
                defaultValue: "Y");

            migrationBuilder.AddColumn<string>(
                name: "UnitClass",
                table: "WorkOrder",
                type: "nvarchar(4)",
                maxLength: 4,
                nullable: false,
                defaultValue: "Y");
        }
    }
}
