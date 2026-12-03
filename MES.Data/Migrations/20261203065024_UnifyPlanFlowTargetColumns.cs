using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class UnifyPlanFlowTargetColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FlowTarget",
                table: "BatchPlanSchedules");

            migrationBuilder.AddColumn<string>(
                name: "FlowSection",
                table: "BatchPlanSchedules",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FlowSection",
                table: "BatchPlanSchedules");

            migrationBuilder.AddColumn<string>(
                name: "FlowTarget",
                table: "BatchPlanSchedules",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);
        }
    }
}
