using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropFinishedPackagingDerivedColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ManufacturingStatus",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "ManufacturingStatusAppendix",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "PlantGrade",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "SalesOrderNo",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "Specification",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "StandardCode",
                table: "FinishedPackagingRecord");

            migrationBuilder.DropColumn(
                name: "StandardGrade",
                table: "FinishedPackagingRecord");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ManufacturingStatus",
                table: "FinishedPackagingRecord",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManufacturingStatusAppendix",
                table: "FinishedPackagingRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlantGrade",
                table: "FinishedPackagingRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SalesOrderNo",
                table: "FinishedPackagingRecord",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Specification",
                table: "FinishedPackagingRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StandardCode",
                table: "FinishedPackagingRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StandardGrade",
                table: "FinishedPackagingRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);
        }
    }
}
