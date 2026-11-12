using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRequirementInspectionFieldsRemoveDimension : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Dimension",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "Dimension",
                table: "FactoryInspectionRequirement");

            migrationBuilder.AddColumn<string>(
                name: "ColorMark",
                table: "ProductRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ColorMarkRequirement",
                table: "ProductRequirement",
                type: "nvarchar(500)",
                maxLength: 500,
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

            migrationBuilder.AddColumn<string>(
                name: "LengthDeviation",
                table: "ProductRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OuterDiameterNegative",
                table: "ProductRequirement",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "OuterDiameterPositive",
                table: "ProductRequirement",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Ovality",
                table: "ProductRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PipeCap",
                table: "ProductRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrintingContent",
                table: "ProductRequirement",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Roughness",
                table: "ProductRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Straightness",
                table: "ProductRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SurfaceQuality",
                table: "ProductRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "WallThicknessNegative",
                table: "ProductRequirement",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "WallThicknessPositive",
                table: "ProductRequirement",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "ColorMark",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ColorMarkRequirement",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ET",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ETPrinting",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ETPrintingColorMark",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LengthDeviation",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Ovality",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PipeCap",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrintingContent",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Roughness",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Straightness",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SurfaceQuality",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ColorMark",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "ColorMarkRequirement",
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

            migrationBuilder.DropColumn(
                name: "LengthDeviation",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "OuterDiameterNegative",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "OuterDiameterPositive",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "Ovality",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "PipeCap",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "PrintingContent",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "Roughness",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "Straightness",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "SurfaceQuality",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "WallThicknessNegative",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "WallThicknessPositive",
                table: "ProductRequirement");

            migrationBuilder.DropColumn(
                name: "ColorMark",
                table: "FactoryInspectionRequirement");

            migrationBuilder.DropColumn(
                name: "ColorMarkRequirement",
                table: "FactoryInspectionRequirement");

            migrationBuilder.DropColumn(
                name: "ET",
                table: "FactoryInspectionRequirement");

            migrationBuilder.DropColumn(
                name: "ETPrinting",
                table: "FactoryInspectionRequirement");

            migrationBuilder.DropColumn(
                name: "ETPrintingColorMark",
                table: "FactoryInspectionRequirement");

            migrationBuilder.DropColumn(
                name: "LengthDeviation",
                table: "FactoryInspectionRequirement");

            migrationBuilder.DropColumn(
                name: "Ovality",
                table: "FactoryInspectionRequirement");

            migrationBuilder.DropColumn(
                name: "PipeCap",
                table: "FactoryInspectionRequirement");

            migrationBuilder.DropColumn(
                name: "PrintingContent",
                table: "FactoryInspectionRequirement");

            migrationBuilder.DropColumn(
                name: "Roughness",
                table: "FactoryInspectionRequirement");

            migrationBuilder.DropColumn(
                name: "Straightness",
                table: "FactoryInspectionRequirement");

            migrationBuilder.DropColumn(
                name: "SurfaceQuality",
                table: "FactoryInspectionRequirement");

            migrationBuilder.AddColumn<string>(
                name: "Dimension",
                table: "FactoryInspectionRequirement",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Dimension",
                table: "ProductRequirement",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "FinalOnly");
        }
    }
}
