using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropQualityProcessTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "QualityProcessTracking");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "QualityProcessTracking",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CustomerShortName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DefectInProcessWarehouseQuantity = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    DefectReturnQuantity = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    DefectReworkQuantity = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    DefectScrapQuantity = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    DefectWarehouseQuantity = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    DeliveryState = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    EddyCurrentDate = table.Column<DateTime>(type: "date", nullable: true),
                    EndoscopyDate = table.Column<DateTime>(type: "date", nullable: true),
                    FurnaceNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    HydroDate = table.Column<DateTime>(type: "date", nullable: true),
                    InboundDate = table.Column<DateTime>(type: "date", nullable: true),
                    InboundQuantity = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    InboundWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    InspectionCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    IsDeliveryStatus = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    LastRefreshTime = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LengthStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ManufacturingItem = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ManufacturingStatus = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    MaxInspectionDate = table.Column<DateTime>(type: "date", nullable: true),
                    PlantGrade = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PmiDate = table.Column<DateTime>(type: "date", nullable: true),
                    PortColoringDate = table.Column<DateTime>(type: "date", nullable: true),
                    ProcessGroupId = table.Column<int>(type: "int", nullable: false),
                    ProcessName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ProductionBatchId = table.Column<int>(type: "int", nullable: false),
                    ProductionBatchNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ProductionCutQuantity = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    ProductionType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ProductionWeight = table.Column<decimal>(type: "decimal(18,3)", nullable: true),
                    QualifiedQuantity = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    QualityStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "待检验"),
                    ReceiveDate = table.Column<DateTime>(type: "date", nullable: false),
                    SalesOrderNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Salesman = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Shift = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    SourceUnit = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Specification = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    TagNo = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    TotalQuantity = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    UltrasonicDate = table.Column<DateTime>(type: "date", nullable: true),
                    UnderwaterPneumaticDate = table.Column<DateTime>(type: "date", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UpdatedTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    VisualDate = table.Column<DateTime>(type: "date", nullable: true),
                    WorkOrderNo = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QualityProcessTracking", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_QPT_ProductionBatchId",
                table: "QualityProcessTracking",
                column: "ProductionBatchId");

            migrationBuilder.CreateIndex(
                name: "IX_QPT_ProductionBatchNo",
                table: "QualityProcessTracking",
                column: "ProductionBatchNo");

            migrationBuilder.CreateIndex(
                name: "IX_QPT_QualityStatus",
                table: "QualityProcessTracking",
                column: "QualityStatus");

            migrationBuilder.CreateIndex(
                name: "IX_QPT_ReceiveDate",
                table: "QualityProcessTracking",
                column: "ReceiveDate");

            migrationBuilder.CreateIndex(
                name: "IX_QPT_SalesOrderNo",
                table: "QualityProcessTracking",
                column: "SalesOrderNo");

            migrationBuilder.CreateIndex(
                name: "IX_QPT_WorkOrderNo",
                table: "QualityProcessTracking",
                column: "WorkOrderNo");

            migrationBuilder.CreateIndex(
                name: "UK_QPT_BatchProcessGroup",
                table: "QualityProcessTracking",
                columns: new[] { "ProductionBatchId", "ProcessGroupId" },
                unique: true);
        }
    }
}
