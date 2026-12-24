using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropUnusedConfigFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "KeySectionOrder",
                table: "SectionParagraphConfigs");

            migrationBuilder.DropColumn(
                name: "BufferDays",
                table: "ProcessCycleDefaults");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "KeySectionOrder",
                table: "SectionParagraphConfigs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BufferDays",
                table: "ProcessCycleDefaults",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }
    }
}
