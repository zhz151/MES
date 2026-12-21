using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPrintLayoutFontAndStyleConfig : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ListDataAlign",
                table: "PrintTitleGlobalConfigs",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ListDataFontSize",
                table: "PrintTitleGlobalConfigs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ListFontFamily",
                table: "PrintTitleGlobalConfigs",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ListHeaderAlign",
                table: "PrintTitleGlobalConfigs",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ListHeaderFontSize",
                table: "PrintTitleGlobalConfigs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ListNullDisplayText",
                table: "PrintTitleGlobalConfigs",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ListPageMargin",
                table: "PrintTitleGlobalConfigs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ListTitleFontSize",
                table: "PrintTitleGlobalConfigs",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ListDataAlign",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "ListDataFontSize",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "ListFontFamily",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "ListHeaderAlign",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "ListHeaderFontSize",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "ListNullDisplayText",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "ListPageMargin",
                table: "PrintTitleGlobalConfigs");

            migrationBuilder.DropColumn(
                name: "ListTitleFontSize",
                table: "PrintTitleGlobalConfigs");
        }
    }
}
