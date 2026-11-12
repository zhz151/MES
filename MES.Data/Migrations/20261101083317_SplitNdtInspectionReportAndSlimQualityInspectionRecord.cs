using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class SplitNdtInspectionReportAndSlimQualityInspectionRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 2026-11-01：检验记录的读取口径改为「统一取实体快照」（TagNo/PlantGrade/SourceUnit），
            // 但存量 416 条成品检验记录这三列为空（原读取走 ProductionBatch 导航属性）——
            // 先按 ProductionBatchId 回填，再切换到快照口径。幂等：仅回填仍为空的列。
            migrationBuilder.Sql(@"
UPDATE r
   SET r.TagNo       = COALESCE(r.TagNo, b.TagNo),
       r.PlantGrade  = COALESCE(r.PlantGrade, b.PlantGrade),
       r.SourceUnit  = COALESCE(r.SourceUnit, b.SourceName)
  FROM QualityInspectionRecord r
 INNER JOIN ProductionBatch b ON b.Id = r.ProductionBatchId
 WHERE r.ProductionBatchId > 0
   AND (r.TagNo IS NULL OR r.PlantGrade IS NULL OR r.SourceUnit IS NULL);");

            migrationBuilder.DropColumn(
                name: "CalibrationFrequency",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "ConcessionRemark",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "Couplant",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DefectInProcessWarehouseQuantity",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DefectInProcessWarehouseWeight",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DefectReturnQuantity",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DefectReturnWeight",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DetectionFrequency",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DetectionPhase",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DetectionSensitivity",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "DetectionSpeed",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "EquipmentName",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "InspectionGrade",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "InspectionStandard",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "InstrumentModel",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "LengthAllowanceRange",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "NdtMethod",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "NonFixedLengthRange",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "ProbeType",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "QualificationLevel",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "QualifiedConcessionQuantity",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "Remark",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "StandardSampleDefect",
                table: "QualityInspectionRecord");

            migrationBuilder.DropColumn(
                name: "StandardSampleSize",
                table: "QualityInspectionRecord");

            migrationBuilder.CreateTable(
                name: "NdtInspectionReport",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductionBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    InspectionDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Inspector = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Shift = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    InspectionType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    SampleNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Grade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Specification = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Quantity = table.Column<int>(type: "int", nullable: true),
                    QualificationLevel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    InspectionStandard = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    InspectionGrade = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    InstrumentModel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    NdtMethod = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    StandardSampleSize = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    StandardSampleDefect = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ProbeType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Couplant = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CalibrationFrequency = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DetectionFrequency = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DetectionSensitivity = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DetectionPhase = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DetectionSpeed = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Judgment = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Remark = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NdtInspectionReport", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_NdtInspectionReport_InspectionDate",
                table: "NdtInspectionReport",
                column: "InspectionDate");

            migrationBuilder.CreateIndex(
                name: "IX_NdtInspectionReport_InspectionType",
                table: "NdtInspectionReport",
                column: "InspectionType");

            migrationBuilder.CreateIndex(
                name: "IX_NdtInspectionReport_ProductionBatchNo",
                table: "NdtInspectionReport",
                column: "ProductionBatchNo");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NdtInspectionReport");

            migrationBuilder.AddColumn<string>(
                name: "CalibrationFrequency",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConcessionRemark",
                table: "QualityInspectionRecord",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Couplant",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefectInProcessWarehouseQuantity",
                table: "QualityInspectionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefectInProcessWarehouseWeight",
                table: "QualityInspectionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefectReturnQuantity",
                table: "QualityInspectionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefectReturnWeight",
                table: "QualityInspectionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DetectionFrequency",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DetectionPhase",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DetectionSensitivity",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DetectionSpeed",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EquipmentName",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InspectionGrade",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InspectionStandard",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InstrumentModel",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LengthAllowanceRange",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NdtMethod",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NonFixedLengthRange",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProbeType",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "QualificationLevel",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QualifiedConcessionQuantity",
                table: "QualityInspectionRecord",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Remark",
                table: "QualityInspectionRecord",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StandardSampleDefect",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StandardSampleSize",
                table: "QualityInspectionRecord",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);
        }
    }
}
