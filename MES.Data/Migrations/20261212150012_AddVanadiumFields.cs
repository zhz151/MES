using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddVanadiumFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Vanadium",
                table: "GradeChemicalComposition",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VMax",
                table: "ChemicalValidationRule",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VMin",
                table: "ChemicalValidationRule",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Vanadium",
                table: "ChemicalComposition",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ChemV",
                table: "CertificateItem",
                type: "decimal(10,4)",
                precision: 10,
                scale: 4,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Vanadium",
                table: "GradeChemicalComposition");

            migrationBuilder.DropColumn(
                name: "VMax",
                table: "ChemicalValidationRule");

            migrationBuilder.DropColumn(
                name: "VMin",
                table: "ChemicalValidationRule");

            migrationBuilder.DropColumn(
                name: "Vanadium",
                table: "ChemicalComposition");

            migrationBuilder.DropColumn(
                name: "ChemV",
                table: "CertificateItem");
        }
    }
}
