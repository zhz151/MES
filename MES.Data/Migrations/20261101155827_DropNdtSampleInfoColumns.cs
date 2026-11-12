using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropNdtSampleInfoColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Grade",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "Quantity",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "SampleNo",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "Specification",
                table: "NdtInspectionReport");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Grade",
                table: "NdtInspectionReport",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Quantity",
                table: "NdtInspectionReport",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SampleNo",
                table: "NdtInspectionReport",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Specification",
                table: "NdtInspectionReport",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);
        }
    }
}
