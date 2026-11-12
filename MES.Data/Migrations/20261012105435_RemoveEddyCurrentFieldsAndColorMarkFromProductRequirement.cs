using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveEddyCurrentFieldsAndColorMarkFromProductRequirement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ColorMark",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "ET",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "ETPrinting",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "ETPrintingColorMark",
                table: "ProductRequirement");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ColorMark",
                table: "ProductRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ET",
                table: "ProductRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ETPrinting",
                table: "ProductRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ETPrintingColorMark",
                table: "ProductRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }
    }
}
