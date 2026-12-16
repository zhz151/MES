using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddNdtReportInspectionRecordFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-12-16 无损检验报告对齐检验记录字段：删班次/判定/备注，新增 8 个存储列
            // ⚠️ 手工修正 EF 自动生成的 RenameColumn（Shift→ProductStatus / Judgment→FixedLength）
            //    语义完全不同（班次枚举值 / 判定文本），会静默串列 → 改为 Drop + Add 空列
            migrationBuilder.DropColumn(
                name: "Remark",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "Shift",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "Judgment",
                table: "NdtInspectionReport");

            migrationBuilder.AddColumn<string>(
                name: "ProductStatus",
                table: "NdtInspectionReport",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FixedLength",
                table: "NdtInspectionReport",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManufacturingSpec",
                table: "NdtInspectionReport",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsFixedLength",
                table: "NdtInspectionReport",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Quantity",
                table: "NdtInspectionReport",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QualifiedQuantity",
                table: "NdtInspectionReport",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefectTotalQuantity",
                table: "NdtInspectionReport",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DefectDescription",
                table: "NdtInspectionReport",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DefectDescription",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "DefectTotalQuantity",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "IsFixedLength",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "ManufacturingSpec",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "ProductStatus",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "FixedLength",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "QualifiedQuantity",
                table: "NdtInspectionReport");

            migrationBuilder.DropColumn(
                name: "Quantity",
                table: "NdtInspectionReport");

            migrationBuilder.AddColumn<string>(
                name: "Shift",
                table: "NdtInspectionReport",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Judgment",
                table: "NdtInspectionReport",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Remark",
                table: "NdtInspectionReport",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);
        }
    }
}
