using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveSubProdOpenedMadeRatio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SubProdOpenedMadeRatio",
                table: "WorkOrderExecutionSummary");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "SubProdOpenedMadeRatio",
                table: "WorkOrderExecutionSummary",
                type: "decimal(8,2)",
                nullable: true);
        }
    }
}
