using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRealtimeTheoreticalOutput : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RealtimeTheoreticalOutputQty",
                table: "ProductionBatch",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RealtimeTheoreticalOutputWeight",
                table: "ProductionBatch",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RealtimeTheoreticalOutputQty",
                table: "ProductionBatch");

            migrationBuilder.DropColumn(
                name: "RealtimeTheoreticalOutputWeight",
                table: "ProductionBatch");
        }
    }
}
