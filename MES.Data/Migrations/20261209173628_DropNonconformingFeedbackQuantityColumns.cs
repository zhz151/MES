using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropNonconformingFeedbackQuantityColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DefectQuantity",
                table: "NonconformingFeedback");

            migrationBuilder.DropColumn(
                name: "DefectWeight",
                table: "NonconformingFeedback");

            migrationBuilder.DropColumn(
                name: "IncomingQuantity",
                table: "NonconformingFeedback");

            migrationBuilder.DropColumn(
                name: "IncomingWeight",
                table: "NonconformingFeedback");

            migrationBuilder.DropColumn(
                name: "InspectionItem",
                table: "NonconformingFeedback");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DefectQuantity",
                table: "NonconformingFeedback",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefectWeight",
                table: "NonconformingFeedback",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IncomingQuantity",
                table: "NonconformingFeedback",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "IncomingWeight",
                table: "NonconformingFeedback",
                type: "decimal(18,3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InspectionItem",
                table: "NonconformingFeedback",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);
        }
    }
}
