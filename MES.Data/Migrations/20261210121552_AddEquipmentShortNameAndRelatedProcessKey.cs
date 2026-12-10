using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEquipmentShortNameAndRelatedProcessKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EquipmentShortName",
                table: "Equipment",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RelatedProcessKey",
                table: "Equipment",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Equipment_RelatedProcessKey",
                table: "Equipment",
                column: "RelatedProcessKey");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Equipment_RelatedProcessKey",
                table: "Equipment");

            migrationBuilder.DropColumn(
                name: "EquipmentShortName",
                table: "Equipment");

            migrationBuilder.DropColumn(
                name: "RelatedProcessKey",
                table: "Equipment");
        }
    }
}
