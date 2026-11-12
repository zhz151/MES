using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class RevertFactoryInspectionExtraColumnsAndRenamePortColoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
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

            // ===== 存量数据订正（幂等） =====

            // 1) 撤销 20260816175222_FactoryInspectionRequirementPmiMandatory：
            //    工厂检验项要求「PMI检验」恢复默认「按需」
            migrationBuilder.Sql("""
                UPDATE [FactoryInspectionRequirement]
                SET [PmiInspection] = N'按需'
                WHERE [PmiInspection] = N'必检';
                """);

            // 2) 中文名统一：「端口着色」→「渗透」（枚举显示配置）
            migrationBuilder.Sql("""
                UPDATE [EnumDisplayDefinitions]
                SET [DisplayName] = N'渗透',
                    [UpdatedTime] = SYSDATETIMEOFFSET(),
                    [UpdatedBy] = N'System'
                WHERE [EnumKey] = N'InspectionItem'
                  AND [Value] = N'PortColoring'
                  AND [DisplayName] <> N'渗透';
                """);

            // 3) 中文名统一：「端口着色」→「渗透」（质量证明书打印列配置）
            migrationBuilder.Sql("""
                UPDATE [CertificatePrintColumnDefinitions]
                SET [Label] = N'渗透',
                    [UpdatedTime] = SYSDATETIMEOFFSET(),
                    [UpdatedBy] = N'System'
                WHERE [BlockKey] = N'Inspection'
                  AND [FieldKey] = N'PortDye'
                  AND [Label] <> N'渗透';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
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

            // ===== 存量数据回退 =====

            // 1) 恢复工厂检验项要求「PMI检验」= 必检（20260816175222 的原口径）
            migrationBuilder.Sql("""
                UPDATE [FactoryInspectionRequirement]
                SET [PmiInspection] = N'必检'
                WHERE [PmiInspection] = N'按需';
                """);

            // 2) 中文名回退：「渗透」→「端口着色」（枚举显示配置）
            migrationBuilder.Sql("""
                UPDATE [EnumDisplayDefinitions]
                SET [DisplayName] = N'端口着色',
                    [UpdatedTime] = SYSDATETIMEOFFSET(),
                    [UpdatedBy] = N'System'
                WHERE [EnumKey] = N'InspectionItem'
                  AND [Value] = N'PortColoring'
                  AND [DisplayName] = N'渗透';
                """);

            // 3) 中文名回退：「渗透」→「端口着色」（质量证明书打印列配置）
            migrationBuilder.Sql("""
                UPDATE [CertificatePrintColumnDefinitions]
                SET [Label] = N'端口着色',
                    [UpdatedTime] = SYSDATETIMEOFFSET(),
                    [UpdatedBy] = N'System'
                WHERE [BlockKey] = N'Inspection'
                  AND [FieldKey] = N'PortDye'
                  AND [Label] = N'渗透';
                """);
        }
    }
}
