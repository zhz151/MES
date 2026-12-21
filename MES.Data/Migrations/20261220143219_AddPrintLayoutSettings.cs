using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPrintLayoutSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "FooterShowOperator",
                table: "PrintTitleGlobalConfigs",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FooterShowPageNumber",
                table: "PrintTitleGlobalConfigs",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FooterShowPrintTime",
                table: "PrintTitleGlobalConfigs",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ListMinFontSize",
                table: "PrintTitleGlobalConfigs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ListPageOrientation",
                table: "PrintTitleGlobalConfigs",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ListShowSequenceColumn",
                table: "PrintTitleGlobalConfigs",
                type: "bit",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FooterShowOperator",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "FooterShowPageNumber",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "FooterShowPrintTime",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "ListMinFontSize",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "ListPageOrientation",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "ListShowSequenceColumn",
                table: "PrintTitleGlobalConfigs");
        }
    }
}
